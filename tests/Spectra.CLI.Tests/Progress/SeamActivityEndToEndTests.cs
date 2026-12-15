using System.Text.Json;
using Spectra.CLI.Tests.TestFixtures;

namespace Spectra.CLI.Tests.Progress;

/// <summary>
/// Spec 105, end to end with fixture events (no model): the real seam commands and <c>progress-note</c> run in a temp
/// repository in the order the agents run them — parallel critics reporting, an ingest, a partial that only lacks document
/// detail (kept, never repaired), a partial with an invented claim (repaired, re-critic'd) — and .spectra-result.json /
/// .spectra-progress.html show the timings, the per-test status and the "Repairing" step of the generation page.
/// </summary>
[Collection(CriteriaCommandsCollection.Name)]
public sealed class SeamActivityEndToEndTests : IDisposable
{
    private const string DocDetailVerdict = """
        {"verdict":"partial","score":0.62,"findings":[
          {"element":"Precondition","claim":"A user with 31 GB stored","status":"unverified","reason":"The account setup is not documented"},
          {"element":"Expected Result","claim":"Message 'Quota exceeded' is shown","status":"unverified","reason":"The exact message text is not stated in the documentation"},
          {"element":"Step 1","claim":"Upload a file","status":"grounded","evidence":"Upload a file"}]}
        """;

    private const string InventedVerdict = """
        {"verdict":"partial","score":0.55,"findings":[
          {"element":"Expected Result","claim":"An email is sent to the owner","status":"unverified","reason":"The documentation does not mention any email"}]}
        """;

    private readonly BaselineTestWorkspace _ws = new(writeConfig: false);

    public SeamActivityEndToEndTests() => GenerationPlanWorkspace.SetUpAsync(_ws).GetAwaiter().GetResult();

    public void Dispose() => _ws.Dispose();

    private JsonElement Result() => BaselineTestWorkspace.Json(File.ReadAllText(_ws.PathOf(".spectra-result.json")));

    private string Page() => File.ReadAllText(_ws.PathOf(".spectra-progress.html"));

    private async Task<string> Run(params string[] args)
    {
        var (exit, output, error) = await _ws.RunAsync(args);
        Assert.True(exit == 0, $"'{string.Join(' ', args)}' exited {exit}\nstdout: {output}\nstderr: {error}");
        return output;
    }

    private Task Note(string step, string? test, string status, string? detail = null)
    {
        var args = new List<string> { "ai", "progress-note", "--step", step, "--status", status };
        if (test is not null) { args.AddRange(["--test", test]); }
        if (detail is not null) { args.AddRange(["--detail", detail]); }
        return Run([.. args]);
    }

    private void WriteVerdict(string id, string json)
    {
        Directory.CreateDirectory(_ws.PathOf(".spectra/verdicts"));
        File.WriteAllText(_ws.PathOf($".spectra/verdicts/critic-verdict-{id}.json"), json);
    }

    private static Dictionary<string, string> Statuses(JsonElement r) =>
        r.GetProperty("activity").GetProperty("tests").EnumerateArray()
            .ToDictionary(t => t.GetProperty("id").GetString()!, t => t.GetProperty("status").GetString()!);

    private async Task GenerateThreeTestsAsync()
    {
        await Run("ai", "init-seam-progress", "--no-open", "--suite", "storage");
        await _ws.PlanAsync(GenerationPlanWorkspace.AnalysisJson(
            ("Upload above quota is refused", "docs/storage.md#upload-quota"),
            ("Usage is shown in settings", "docs/storage.md#quota-settings"),
            ("Share links expire", "docs/sharing.md#links")));
        await Run("ai", "compile-prompt", "--suite", "storage", "--batch", "1");
        await Run("ai", "ingest-tests", "storage", "--from", _ws.GeneratedPayload(("TC-101", ["docs/sharing.md#links"], [])));
        await Run("ai", "compile-prompt", "--suite", "storage", "--batch", "2");
        await Run("ai", "ingest-tests", "storage", "--from", _ws.GeneratedPayload(
            ("TC-102", ["docs/storage.md#upload-quota"], []), ("TC-103", ["docs/storage.md#quota-settings"], [])));
    }

    [Fact]
    public async Task TheTimingsOfAFullRun_AreInTheResultFile_AndOnThePage()
    {
        await GenerateThreeTestsAsync();
        var r = Result();
        var steps = r.GetProperty("timings").EnumerateArray().Select(t => t.GetProperty("step").GetString()).ToArray();
        Assert.Equal(new[] { "analysis", "generate", "generate" }, steps.Select(s => s ?? "").ToArray());
        Assert.All(r.GetProperty("timings").EnumerateArray(), t => Assert.True(t.TryGetProperty("seconds", out _)));
        Assert.Equal(3, Statuses(r).Count(s => s.Value == "waiting"));

        // The critics of the batch run in parallel: three started at once, each reports its own end.
        foreach (var id in new[] { "TC-101", "TC-102", "TC-103" })
        {
            await Note("critic", id, "started");
        }

        r = Result();
        Assert.Equal(3, r.GetProperty("timings").EnumerateArray().Count(t => t.GetProperty("step").GetString() == "critic" && !t.TryGetProperty("ended_at", out _)));
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(Page(), "class=\"action\"").Count);
        Assert.All(new[] { "TC-101", "TC-102", "TC-103" }, id => Assert.Equal("verifying", Statuses(r)[id]));

        WriteVerdict("TC-101", """{"verdict":"grounded","score":0.95,"findings":[]}""");
        WriteVerdict("TC-102", DocDetailVerdict);
        WriteVerdict("TC-103", InventedVerdict);
        await Note("critic", "TC-101", "done", "grounded 0.95");
        await Note("critic", "TC-102", "done", "partial 0.62");
        await Note("critic", "TC-103", "done", "partial 0.55");

        var ingest = BaselineTestWorkspace.Json(await Run("ai", "ingest-verdict", "--suite", "storage", "--all", "--output-format", "json"));
        var byId = ingest.GetProperty("results").EnumerateArray().ToDictionary(v => v.GetProperty("id").GetString()!);
        Assert.False(byId["TC-101"].TryGetProperty("repair", out _));
        Assert.Equal("needs-doc-detail", byId["TC-102"].GetProperty("repair").GetString());
        Assert.Equal(2, byId["TC-102"].GetProperty("doc_detail_claims").GetInt32());
        Assert.Equal("repair", byId["TC-103"].GetProperty("repair").GetString());
        Assert.Equal(1, byId["TC-103"].GetProperty("invented_claims").GetInt32());

        r = Result();
        Assert.Equal(3, r.GetProperty("timings").EnumerateArray().Count(t => t.GetProperty("step").GetString() == "critic" && t.TryGetProperty("seconds", out _)));
        Assert.Equal(3, r.GetProperty("timing_totals").GetProperty("critic").GetProperty("count").GetInt32());
        var page = Page();
        Assert.Contains("id=\"step-timings\"", page);
        Assert.Contains("Critic TC-102", page);
        Assert.Contains("Generation (batch 2)", page);
        Assert.Contains("partial (needs-doc-detail)", page);
        Assert.Equal("partial", Statuses(r)["TC-103"]);
    }

    [Fact]
    public async Task APartialThatOnlyLacksDocumentDetail_IsKeptAsPartial_AndNeverRepaired()
    {
        await GenerateThreeTestsAsync();
        WriteVerdict("TC-102", DocDetailVerdict);
        WriteVerdict("TC-103", InventedVerdict);
        await Run("ai", "ingest-verdict", "--suite", "storage", "--all", "--output-format", "json");

        // audit: only the invented one needs a repair; the doc-detail one only needs its block
        var audit = BaselineTestWorkspace.Json(await Run("ai", "audit-grounding", "--suite", "storage", "--output-format", "json"));
        var entries = audit.GetProperty("tests").EnumerateArray().ToDictionary(e => e.GetProperty("id").GetString()!);
        Assert.Equal("ground", entries["TC-102"].GetProperty("action_needed").GetString());
        Assert.Equal("needs-doc-detail", entries["TC-102"].GetProperty("repair").GetString());
        Assert.Equal("repair", entries["TC-103"].GetProperty("action_needed").GetString());
        Assert.Equal(1, audit.GetProperty("summary").GetProperty("partial_pending_repair").GetInt32());

        var grounding = BaselineTestWorkspace.Json(await Run(
            "ai", "ingest-grounding", "--suite", "storage", "--all", "--ids", "TC-102,TC-103", "--output-format", "json"));
        Assert.Equal(1, grounding.GetProperty("written").GetInt32());
        Assert.Equal(1, grounding.GetProperty("skipped_partial_pre_repair").GetInt32());

        var file = File.ReadAllText(_ws.PathOf("test-cases/storage/TC-102.md"));
        Assert.Contains("verdict: partial", file);
        Assert.Contains("partial_reason: needs-doc-detail", file);
        Assert.Contains("flagged_for_review: true", file);
        Assert.DoesNotContain("partial_reason", File.ReadAllText(_ws.PathOf("test-cases/storage/TC-103.md")));

        // the run's page shows it as done, with its reason, and it was never in a repair
        var r = Result();
        Assert.Equal("done", Statuses(r)["TC-102"]);
        Assert.DoesNotContain(r.GetProperty("timings").EnumerateArray(),
            t => t.GetProperty("step").GetString() == "repair" && t.GetProperty("test").GetString() == "TC-102");
    }

    [Fact]
    public async Task ARepair_StaysOnTheGenerationPage_FromRepairingToCompleted()
    {
        await GenerateThreeTestsAsync();
        WriteVerdict("TC-103", InventedVerdict);
        await Run("ai", "ingest-verdict", "--suite", "storage", "--all", "--ids", "TC-103", "--output-format", "json");

        await Note("repair", "TC-103", "started", "An email is sent to the owner");
        await Run("ai", "compile-repair-prompt", "--suite", "storage", "--test", "TC-103");
        var r = Result();
        Assert.Equal("generate", r.GetProperty("command").GetString());
        Assert.Equal("repairing", r.GetProperty("status").GetString());
        Assert.Equal("repairing", Statuses(r)["TC-103"]);
        Assert.Contains("An email is sent to the owner", Page());

        _ws.StageRepair("storage", "TC-103", _ws.Load("storage", "TC-103") with { ExpectedResult = "It works, no email" });
        var update = BaselineTestWorkspace.Json(await Run(
            "ai", "ingest-update", "storage", "--all", "--keep-baseline", "--output-format", "json", "--verbosity", "quiet"));
        Assert.Equal(1, update.GetProperty("written").GetInt32());
        Assert.Equal(4, update.GetProperty("critic_parallelism").GetInt32());

        r = Result();
        Assert.Equal("generate", r.GetProperty("command").GetString()); // not a new "Test Update" command
        Assert.Equal("repairing", r.GetProperty("status").GetString());
        Assert.False(r.TryGetProperty("testsUpdated", out _));
        var repair = Assert.Single(r.GetProperty("timings").EnumerateArray(), t => t.GetProperty("step").GetString() == "repair");
        Assert.Equal("done", repair.GetProperty("status").GetString());
        Assert.Contains("Repairing", Page());
        Assert.DoesNotContain("Test Update", Page());

        await Note("critic", "TC-103", "started"); // the re-critic of the repair
        await Run("ai", "compile-critic-prompt", "--suite", "storage", "--test", "TC-103");
        WriteVerdict("TC-103", """{"verdict":"grounded","score":0.9,"findings":[]}""");
        await Note("critic", "TC-103", "done", "grounded 0.9");
        await Run("ai", "ingest-verdict", "--suite", "storage", "--all", "--ids", "TC-103", "--output-format", "json");
        await Run("ai", "ingest-grounding", "--suite", "storage", "--all", "--repaired", "--repair-attempts", "1", "--ids", "TC-103");

        r = Result();
        Assert.Single(r.GetProperty("timings").EnumerateArray(), t => t.GetProperty("step").GetString() == "recritic");
        Assert.Equal("repaired to grounded", r.GetProperty("activity").GetProperty("tests").EnumerateArray()
            .Single(t => t.GetProperty("id").GetString() == "TC-103").GetProperty("detail").GetString());

        await Run("ai", "finish-seam-progress");
        r = Result();
        Assert.Equal("completed", r.GetProperty("status").GetString());
        Assert.True(r.GetProperty("run_summary").TryGetProperty("step_timings", out _));
        Assert.Contains("The run has finished.", Page());
    }

    [Fact]
    public async Task TheDeclinedRepair_IsWrittenAsPartial_WithItsReason()
    {
        await GenerateThreeTestsAsync();
        WriteVerdict("TC-103", InventedVerdict);
        await Run("ai", "ingest-verdict", "--suite", "storage", "--all", "--ids", "TC-103", "--output-format", "json");

        var grounding = BaselineTestWorkspace.Json(await Run(
            "ai", "ingest-grounding", "--suite", "storage", "--all", "--skip-repair", "--ids", "TC-103", "--output-format", "json"));

        Assert.Equal(1, grounding.GetProperty("written").GetInt32());
        Assert.Contains("partial_reason: repair-declined", File.ReadAllText(_ws.PathOf("test-cases/storage/TC-103.md")));
    }

    [Theory]
    [InlineData("off", "repair-off", "ground")]
    [InlineData("ask", null, "repair")]
    public async Task TheRepairSetting_ChangesTheRoute(string mode, string? reason, string action)
    {
        await GenerateThreeTestsAsync();
        var path = _ws.PathOf("spectra.config.json");
        var config = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        config["generation"]!.AsObject()["repair"] = mode;
        File.WriteAllText(path, config.ToJsonString());
        WriteVerdict("TC-103", InventedVerdict);

        var ingest = BaselineTestWorkspace.Json(await Run("ai", "ingest-verdict", "--suite", "storage", "--all", "--ids", "TC-103", "--output-format", "json"));
        var audit = BaselineTestWorkspace.Json(await Run("ai", "audit-grounding", "--suite", "storage", "--ids", "TC-103", "--output-format", "json"));

        Assert.Equal(reason ?? "ask", ingest.GetProperty("results")[0].GetProperty("repair").GetString());
        Assert.Equal(action, audit.GetProperty("tests")[0].GetProperty("action_needed").GetString());
    }

    [Fact]
    public async Task ProgressNote_RejectsAnUnknownStep_AndNeverFailsWithoutARun()
    {
        var (badExit, _, _) = await _ws.RunAsync("ai", "progress-note", "--step", "dancing", "--status", "started");
        Assert.NotEqual(0, badExit);

        var output = await Run("ai", "progress-note", "--step", "critic", "--test", "TC-1", "--status", "started", "--output-format", "json");

        Assert.False(BaselineTestWorkspace.Json(output).GetProperty("recorded").GetBoolean());
        Assert.False(File.Exists(_ws.PathOf(".spectra-progress.html")));
    }

    [Fact]
    public async Task ProgressNote_KeepsTheDetailShort_AndWritesNothingElse()
    {
        await Run("ai", "init-seam-progress", "--no-open", "--suite", "storage");
        var before = _ws.TestFiles();

        await Note("critic", "TC-1", "started", new string('x', 500));

        var detail = Result().GetProperty("activity").GetProperty("events").EnumerateArray().Last().GetProperty("detail").GetString()!;
        Assert.Equal(ProgressNoteLength, detail.Length);
        Assert.Equal(before, _ws.TestFiles());
    }

    private const int ProgressNoteLength = 200;
}

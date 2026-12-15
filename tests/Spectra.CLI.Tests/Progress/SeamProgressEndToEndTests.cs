using System.Text.Json;
using Spectra.CLI.Tests.TestFixtures;

namespace Spectra.CLI.Tests.Progress;

/// <summary>
/// End to end, no model: the seam commands run in a temp repository with fixture JSON, in the order the skill runs them
/// (init-seam-progress → ingest-analysis → compile-prompt → ingest-tests → ingest-verdict → ingest-grounding →
/// record-drop → finish-seam-progress). After each step .spectra-result.json holds what the rich page shows, and the run
/// ends with a completed page. Set SPECTRA_SEAM_PAGE_DUMP to a directory to keep each step's page (used for screenshots).
/// </summary>
[Collection(CriteriaCommandsCollection.Name)]
public sealed class SeamProgressEndToEndTests : IDisposable
{
    private readonly BaselineTestWorkspace _ws = new(writeConfig: false);

    public SeamProgressEndToEndTests() => GenerationPlanWorkspace.SetUpAsync(_ws).GetAwaiter().GetResult();

    public void Dispose() => _ws.Dispose();

    private JsonElement Result() => BaselineTestWorkspace.Json(File.ReadAllText(_ws.PathOf(".spectra-result.json")));

    private string Page() => File.ReadAllText(_ws.PathOf(".spectra-progress.html"));

    private void Dump(string name)
    {
        var dir = Environment.GetEnvironmentVariable("SPECTRA_SEAM_PAGE_DUMP");
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
            File.Copy(_ws.PathOf(".spectra-progress.html"), Path.Combine(dir, name + ".html"), overwrite: true);
        }
    }

    private async Task Run(params string[] args)
    {
        var (exit, output, error) = await _ws.RunAsync(args);
        Assert.True(exit == 0, $"'{string.Join(' ', args)}' exited {exit}\nstdout: {output}\nstderr: {error}");
    }

    private void WriteVerdict(string id, string verdict, double score)
    {
        var dir = _ws.PathOf(".spectra/verdicts");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, $"critic-verdict-{id}.json"),
            "{\"verdict\":\"" + verdict + "\",\"score\":" + score.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"summary\":\"Test " + id + " findings\"}");
    }

    [Fact]
    public async Task AFullSeamRun_FeedsTheRichPage_AndEndsCompleted()
    {
        // Step 0: the old skills' call, with the new flags.
        await Run("ai", "init-seam-progress", "--no-open", "--suite", "storage");
        Assert.Equal("analyzing", Result().GetProperty("status").GetString());
        Assert.Equal("generate", Result().GetProperty("command").GetString());
        Assert.False(File.Exists(_ws.PathOf(".spectra/seam-progress.html")));
        Dump("00-started");

        // Steps 1-3: analysis -> waiting for approval.
        await _ws.PlanAsync(GenerationPlanWorkspace.AnalysisJson(
            ("Upload above quota is refused", "docs/storage.md#upload-quota"),
            ("Usage is shown in settings", "docs/storage.md#quota-settings"),
            ("Share links expire", "docs/sharing.md#links")));
        var r = Result();
        Assert.Equal("analyzed", r.GetProperty("status").GetString());
        Assert.Equal(3, r.GetProperty("analysis").GetProperty("total_behaviors").GetInt32());
        Assert.Equal(3, r.GetProperty("analysis").GetProperty("recommended").GetInt32());
        Assert.Equal(3, r.GetProperty("analysis").GetProperty("breakdown").GetProperty("happy_path").GetInt32());
        Assert.Equal(3, r.GetProperty("analysis").GetProperty("technique_breakdown").GetProperty("EP").GetInt32());
        Assert.True(r.GetProperty("seam").GetProperty("awaiting_approval").GetBoolean());
        Assert.Contains("Waiting for Your Approval", Page());
        Assert.DoesNotContain("fetch(", Page());
        Dump("01-analyzed-waiting");

        // Steps 5-7: batch 1 of 2.
        var totalBatches = r.GetProperty("seam").GetProperty("total_batches").GetInt32();
        Assert.Equal(2, totalBatches);
        await Run("ai", "compile-prompt", "--suite", "storage", "--batch", "1");
        r = Result();
        Assert.Equal("generating", r.GetProperty("status").GetString());
        Assert.Equal(1, r.GetProperty("progress").GetProperty("currentBatch").GetInt32());
        Assert.Equal(2, r.GetProperty("progress").GetProperty("totalBatches").GetInt32());
        Assert.False(r.GetProperty("seam").GetProperty("awaiting_approval").GetBoolean());

        var batch1 = _ws.GeneratedPayload(("TC-101", ["docs/sharing.md#links"], []));
        await Run("ai", "ingest-tests", "storage", "--from", batch1);
        Assert.Equal(1, Result().GetProperty("generation").GetProperty("tests_generated").GetInt32());

        // Batch 2 of 2.
        await Run("ai", "compile-prompt", "--suite", "storage", "--batch", "2");
        Assert.Equal(2, Result().GetProperty("progress").GetProperty("currentBatch").GetInt32());
        Dump("02-generating-batch-2-of-2");
        var batch2 = _ws.GeneratedPayload(("TC-102", ["docs/storage.md#upload-quota"], []), ("TC-103", ["docs/storage.md#quota-settings"], []));
        await Run("ai", "ingest-tests", "storage", "--from", batch2);
        r = Result();
        Assert.Equal(3, r.GetProperty("generation").GetProperty("tests_generated").GetInt32());
        Assert.Equal(3, r.GetProperty("files_created").GetArrayLength());

        // Step 8: the critic's verdicts.
        WriteVerdict("TC-101", "grounded", 0.95);
        WriteVerdict("TC-102", "partial", 0.6);
        WriteVerdict("TC-103", "hallucinated", 0.1);
        await Run("ai", "ingest-verdict", "--suite", "storage", "--all", "--output-format", "json");
        r = Result();
        Assert.Equal("verifying", r.GetProperty("status").GetString());
        Assert.Equal(3, r.GetProperty("progress").GetProperty("testsVerified").GetInt32());
        Assert.Equal(["grounded", "partial", "hallucinated"],
            r.GetProperty("verification").EnumerateArray().Select(v => v.GetProperty("verdict").GetString()!).ToArray());
        Assert.Equal("Test TC-101", r.GetProperty("verification")[0].GetProperty("title").GetString());
        Dump("03-verifying");

        // Grounding for the grounded test, then a repair of the partial one, then the drop.
        await Run("ai", "ingest-grounding", "--suite", "storage", "--all", "--ids", "TC-101");
        WriteVerdict("TC-102", "grounded", 0.9);
        await Run("ai", "ingest-grounding", "--suite", "storage", "--all", "--repaired", "--repair-attempts", "1", "--ids", "TC-102");
        await Run("ai", "record-drop", "--suite", "storage", "--test", "TC-103", "--reason", "hallucinated",
            "--from", ".spectra/verdicts/critic-verdict-TC-103.json");
        await Run("delete", "TC-103", "--force", "--no-interaction", "--output-format", "json", "--verbosity", "quiet");
        Assert.Equal("delete", Result().GetProperty("command").GetString()); // the delete command wrote its own result file
        await Run("ai", "ingest-verdict", "--suite", "storage", "--all", "--ids", "TC-101", "--output-format", "json");
        r = Result();
        Assert.Equal("generate", r.GetProperty("command").GetString()); // the next seam step restored the run
        var list = r.GetProperty("verification").EnumerateArray().ToList();
        Assert.True(list[1].GetProperty("repaired").GetBoolean());
        Assert.Equal("grounded", list[1].GetProperty("verdict").GetString());
        Assert.True(list[2].GetProperty("dropped").GetBoolean());
        Assert.Equal(1, r.GetProperty("generation").GetProperty("tests_rejected_by_critic").GetInt32());

        // Step 9: the final report completes the run.
        await Run("ai", "finish-seam-progress");
        r = Result();
        Assert.Equal("completed", r.GetProperty("status").GetString());
        var summary = r.GetProperty("run_summary");
        Assert.Equal(3, summary.GetProperty("behaviors_identified").GetInt32());
        Assert.Equal(3, summary.GetProperty("tests_generated").GetInt32());
        Assert.Equal(2, summary.GetProperty("verdicts").GetProperty("grounded").GetInt32());
        Assert.Equal(2, r.GetProperty("generation").GetProperty("tests_written").GetInt32());
        Assert.False(r.TryGetProperty("token_usage", out _));
        var page = Page();
        Assert.Contains("Complete", page);
        Assert.Contains("Live updates stopped", page);
        Assert.Contains("repaired", page);
        Assert.DoesNotContain("Tokens In", page);
        Dump("04-completed");
    }

    [Fact]
    public async Task SeamCommandsRunOnTheirOwn_LeaveNoProgressFiles()
    {
        await _ws.PlanAsync(GenerationPlanWorkspace.AnalysisJson(("Share links expire", "docs/sharing.md#links")));

        Assert.False(File.Exists(_ws.PathOf(".spectra-result.json")));
        Assert.False(File.Exists(_ws.PathOf(".spectra-progress.html")));
        Assert.False(File.Exists(_ws.PathOf(".spectra/seam-run.json")));
    }

    [Fact]
    public async Task AnOlderCriteriaSkill_WhoseStep0StartedAGenerateRun_StillFeedsTheCriteriaPage()
    {
        await Run("ai", "init-seam-progress", "--no-open"); // the old skill's Step 0: no --flow
        Assert.Equal("generate", Result().GetProperty("command").GetString());

        await Run("ai", "compile-extraction-prompt", "--doc", "docs/sharing.md");

        Assert.Equal("extract-criteria", Result().GetProperty("command").GetString());
        Assert.Equal("extracting", Result().GetProperty("status").GetString());
    }

    [Fact]
    public async Task InitSeamProgress_IsAnAlias_ThatWritesTheRichPage_AndRemovesTheStaleFetchPage()
    {
        File.WriteAllText(_ws.PathOf(".spectra/seam-progress.html"), "<html>old fetch page</html>");

        var (exit, output, _) = await _ws.RunAsync("ai", "init-seam-progress", "--no-open", "--output-format", "json");

        Assert.Equal(0, exit);
        Assert.Contains(".spectra-progress.html", output);
        Assert.True(File.Exists(_ws.PathOf(".spectra-progress.html")));
        Assert.False(File.Exists(_ws.PathOf(".spectra/seam-progress.html")));
        Assert.Equal("analyzing", Result().GetProperty("status").GetString());
    }

    [Fact]
    public async Task InitSeamProgress_StartsTheCriteriaAndUpdateFlows()
    {
        await Run("ai", "init-seam-progress", "--no-open", "--flow", "extract-criteria");
        Assert.Equal("extract-criteria", Result().GetProperty("command").GetString());
        Assert.Equal("scanning-docs", Result().GetProperty("status").GetString());

        await Run("ai", "init-seam-progress", "--no-open", "--flow", "update", "--suite", "storage");
        Assert.Equal("update", Result().GetProperty("command").GetString());
        Assert.Equal("storage", Result().GetProperty("suite").GetString());

        var (exit, _, error) = await _ws.RunAsync("ai", "init-seam-progress", "--no-open", "--flow", "bogus");
        Assert.NotEqual(0, exit);
        Assert.Contains("Unknown --flow", error);
    }

    [Fact]
    public async Task FinishSeamProgress_WithRealTokens_ShowsThem_AndWithoutARun_ChangesNothing()
    {
        var (exit, output, _) = await _ws.RunAsync("ai", "finish-seam-progress", "--output-format", "json");
        Assert.Equal(0, exit);
        Assert.Contains("no_active_run", output);
        Assert.False(File.Exists(_ws.PathOf(".spectra-result.json")));

        await Run("ai", "init-seam-progress", "--no-open");
        await Run("ai", "finish-seam-progress", "--tokens-in", "90000", "--tokens-out", "6000", "--ai-calls", "14");

        Assert.Equal(96_000, Result().GetProperty("token_usage").GetProperty("total").GetProperty("total_tokens").GetInt32());
        Assert.Contains("AI Calls", Page());
    }

    [Fact]
    public async Task ACriteriaRun_CountsTheDocumentsAndCriteria()
    {
        await Run("ai", "init-seam-progress", "--no-open", "--flow", "extract-criteria");
        await Run("ai", "compile-extraction-prompt", "--doc", "docs/sharing.md");
        Assert.Equal("extracting", Result().GetProperty("status").GetString());

        var extracted = _ws.PathOf(".spectra/criteria-fixture.json");
        File.WriteAllText(extracted, """[{"text":"A shared link MUST be revocable by its owner","rfc2119":"MUST","source_section":"Links"}]""");
        await Run("ai", "ingest-criteria", "--doc", "docs/sharing.md", "--from", extracted);
        await Run("ai", "finish-seam-progress");

        var r = Result();
        Assert.Equal("completed", r.GetProperty("status").GetString());
        Assert.Equal(1, r.GetProperty("documentsProcessed").GetInt32());
        Assert.True(r.GetProperty("criteriaNew").GetInt32() >= 1);
        Assert.Contains("New Criteria", Page());
    }
}

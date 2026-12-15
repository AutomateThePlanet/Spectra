using System.Text.Json;
using Spectra.CLI.Progress;

namespace Spectra.CLI.Tests.Progress;

/// <summary>
/// The seam steps feed .spectra-result.json (and the rich page) with the fields the removed in-process generation wrote:
/// analysis, progress, generation, verification, run_summary, token_usage. No model, no CLI — the tracker directly.
/// </summary>
public sealed class SeamRunTrackerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"spectra-seam-run-{Guid.NewGuid():N}");
    private readonly SeamRunTracker _tracker;

    public SeamRunTrackerTests()
    {
        Directory.CreateDirectory(_root);
        _tracker = new SeamRunTracker(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private JsonElement Result()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(_tracker.ResultPath));
        return doc.RootElement.Clone();
    }

    private static readonly Dictionary<string, int> Categories = new() { ["happy_path"] = 5, ["negative"] = 3, ["boundary"] = 2 };
    private static readonly Dictionary<string, int> Techniques = new() { ["BVA"] = 2, ["EP"] = 5, ["EG"] = 3 };

    private void Analyze(string suite = "checkout") =>
        _tracker.Analyzed(suite, totalBehaviors: 12, alreadyCovered: 2, recommended: 10, Categories, Techniques, plannedTotal: 10, totalBatches: 3);

    [Fact]
    public void Start_ResetsTheResultFile_ForTheGenerateCommand_AndWritesThePage()
    {
        File.WriteAllText(_tracker.ResultPath, """{"command":"validate","status":"completed","stale":true}""");

        _tracker.Start(SeamRunTracker.FlowGenerate, "checkout");

        var r = Result();
        Assert.Equal("generate", r.GetProperty("command").GetString());
        Assert.Equal("analyzing", r.GetProperty("status").GetString());
        Assert.Equal("checkout", r.GetProperty("suite").GetString());
        Assert.False(r.TryGetProperty("stale", out _));
        Assert.Equal(0, r.GetProperty("generation").GetProperty("tests_generated").GetInt32());
        Assert.True(File.Exists(_tracker.PagePath));
        Assert.Contains("SPECTRA", File.ReadAllText(_tracker.PagePath));
    }

    [Fact]
    public void Analyzed_WritesTheAnalysisBlock_AndWaitsForApproval()
    {
        _tracker.Start(SeamRunTracker.FlowGenerate, "checkout");

        Analyze();

        var r = Result();
        Assert.Equal("analyzed", r.GetProperty("status").GetString());
        Assert.Contains("Waiting for your approval", r.GetProperty("message").GetString());
        var a = r.GetProperty("analysis");
        Assert.Equal(12, a.GetProperty("total_behaviors").GetInt32());
        Assert.Equal(2, a.GetProperty("already_covered").GetInt32());
        Assert.Equal(10, a.GetProperty("recommended").GetInt32());
        Assert.Equal(5, a.GetProperty("breakdown").GetProperty("happy_path").GetInt32());
        Assert.Equal(5, a.GetProperty("technique_breakdown").GetProperty("EP").GetInt32());
        Assert.True(r.GetProperty("seam").GetProperty("awaiting_approval").GetBoolean());
        Assert.False(r.TryGetProperty("progress", out _));

        var html = File.ReadAllText(_tracker.PagePath);
        Assert.Contains("Waiting for Your Approval", html);
        Assert.DoesNotContain("class=\"spinner\"", html);
        Assert.Contains("status-badge waiting", html);
    }

    [Fact]
    public void BatchStarted_WritesBatchNofM_AndClearsTheApprovalWait()
    {
        _tracker.Start(SeamRunTracker.FlowGenerate, "checkout");
        Analyze();

        _tracker.BatchStarted("checkout", batchIndex: 2, totalBatches: 3, plannedTotal: 10, count: 4);

        var r = Result();
        Assert.Equal("generating", r.GetProperty("status").GetString());
        Assert.Equal(10, r.GetProperty("generation").GetProperty("tests_requested").GetInt32());
        var p = r.GetProperty("progress");
        Assert.Equal("Generating", p.GetProperty("phase").GetString());
        Assert.Equal(10, p.GetProperty("testsTarget").GetInt32());
        Assert.Equal(2, p.GetProperty("currentBatch").GetInt32());
        Assert.Equal(3, p.GetProperty("totalBatches").GetInt32());
        Assert.False(r.GetProperty("seam").GetProperty("awaiting_approval").GetBoolean());
        Assert.Contains("Batch 2 of 3", File.ReadAllText(_tracker.PagePath));
    }

    [Fact]
    public void TestsIngested_CountsTheTestsWritten_AndListsTheFiles()
    {
        _tracker.Start(SeamRunTracker.FlowGenerate, "checkout");
        _tracker.BatchStarted("checkout", 1, 2, 6, 3);

        _tracker.TestsIngested("checkout", [new("TC-1", "Pay", "test-cases/checkout/TC-1.md"), new("TC-2", "Refund", "test-cases\\checkout\\TC-2.md")]);
        _tracker.TestsIngested("checkout", [new("TC-1", "Pay", "test-cases/checkout/TC-1.md")]);

        var r = Result();
        var gen = r.GetProperty("generation");
        Assert.Equal(3, gen.GetProperty("tests_generated").GetInt32());
        Assert.Equal(3, gen.GetProperty("tests_written").GetInt32());
        Assert.Equal(2, gen.GetProperty("batches_completed").GetInt32());
        Assert.Equal(["test-cases/checkout/TC-1.md", "test-cases/checkout/TC-2.md"],
            r.GetProperty("files_created").EnumerateArray().Select(f => f.GetString()!).ToArray());
        Assert.Equal(3, r.GetProperty("progress").GetProperty("testsGenerated").GetInt32());
    }

    [Fact]
    public void Verdicts_FeedTheVerificationBar_AndThePerTestList()
    {
        _tracker.Start(SeamRunTracker.FlowGenerate, "checkout");
        _tracker.BatchStarted("checkout", 1, 1, 3, 3);
        _tracker.TestsIngested("checkout", [new("TC-1", "Pay", "a.md"), new("TC-2", "Refund", "b.md"), new("TC-3", "Void", "c.md")]);

        _tracker.Verdicts([new("TC-1", "Pay", "grounded", 0.95), new("TC-2", "Refund", "partial", 0.6), new("TC-3", "Void", "hallucinated", 0.1)]);

        var r = Result();
        Assert.Equal("verifying", r.GetProperty("status").GetString());
        var p = r.GetProperty("progress");
        Assert.Equal("Verifying", p.GetProperty("phase").GetString());
        Assert.Equal(3, p.GetProperty("testsVerified").GetInt32());
        Assert.Equal("TC-3", p.GetProperty("lastTestId").GetString());
        Assert.Equal("hallucinated", p.GetProperty("lastVerdict").GetString());
        var list = r.GetProperty("verification").EnumerateArray().ToList();
        Assert.Equal(["TC-1", "TC-2", "TC-3"], list.Select(v => v.GetProperty("id").GetString()));
        Assert.Equal(["grounded", "partial", "hallucinated"], list.Select(v => v.GetProperty("verdict").GetString()));
        var g = r.GetProperty("generation").GetProperty("grounding");
        Assert.Equal((1, 1, 1), (g.GetProperty("grounded").GetInt32(), g.GetProperty("partial").GetInt32(), g.GetProperty("hallucinated").GetInt32()));
    }

    [Fact]
    public void Grounding_MarksRepairedTests_AndDropMarksDroppedOnes()
    {
        _tracker.Start(SeamRunTracker.FlowGenerate, "checkout");
        _tracker.BatchStarted("checkout", 1, 1, 2, 2);
        _tracker.TestsIngested("checkout", [new("TC-1", "Pay", "a.md"), new("TC-2", "Void", "b.md")]);
        _tracker.Verdicts([new("TC-1", "Pay", "partial", 0.6), new("TC-2", "Void", "hallucinated", 0.1)]);

        _tracker.GroundingWritten([new("TC-1", "Pay", "grounded", 0.9)], repaired: true);
        _tracker.Dropped("TC-2", "Void", "hallucinated");

        var r = Result();
        var list = r.GetProperty("verification").EnumerateArray().ToList();
        Assert.Equal("grounded", list[0].GetProperty("verdict").GetString());
        Assert.True(list[0].GetProperty("repaired").GetBoolean());
        Assert.True(list[1].GetProperty("dropped").GetBoolean());
        Assert.Equal(1, r.GetProperty("generation").GetProperty("tests_rejected_by_critic").GetInt32());
        Assert.Equal(1, r.GetProperty("generation").GetProperty("tests_written").GetInt32());
        Assert.Equal("TC-2", Assert.Single(r.GetProperty("rejected_tests").EnumerateArray()).GetProperty("id").GetString());

        var html = File.ReadAllText(_tracker.PagePath);
        Assert.Contains("repaired", html);
        Assert.Contains("dropped", html);
    }

    [Fact]
    public void Finish_CompletesTheRun_WithARunSummary_AndNoTokenCards()
    {
        _tracker.Start(SeamRunTracker.FlowGenerate, "checkout");
        Analyze();
        _tracker.BatchStarted("checkout", 1, 1, 2, 2);
        _tracker.TestsIngested("checkout", [new("TC-1", "Pay", "a.md"), new("TC-2", "Void", "b.md")]);
        _tracker.Verdicts([new("TC-1", "Pay", "grounded", 0.9), new("TC-2", "Void", "hallucinated", 0.1)]);
        _tracker.Dropped("TC-2", "Void", "hallucinated");

        Assert.True(_tracker.Finish(failed: false, message: null, tokens: null));

        var r = Result();
        Assert.Equal("completed", r.GetProperty("status").GetString());
        Assert.False(r.TryGetProperty("progress", out _));
        var s = r.GetProperty("run_summary");
        Assert.Equal(12, s.GetProperty("behaviors_identified").GetInt32());
        Assert.Equal(2, s.GetProperty("tests_generated").GetInt32());
        Assert.Equal(1, s.GetProperty("verdicts").GetProperty("grounded").GetInt32());
        Assert.Equal(1, s.GetProperty("verdicts").GetProperty("hallucinated").GetInt32());
        Assert.True(s.GetProperty("duration_seconds").GetDouble() >= 0);
        Assert.False(r.TryGetProperty("token_usage", out _)); // never invented
        Assert.DoesNotContain("Tokens In", File.ReadAllText(_tracker.PagePath));
        Assert.DoesNotContain("AI Calls", File.ReadAllText(_tracker.PagePath));
    }

    [Fact]
    public void Finish_WithRealTokens_WritesTokenUsage_AndShowsTheCards()
    {
        _tracker.Start(SeamRunTracker.FlowGenerate, "checkout");

        _tracker.Finish(failed: false, message: null, new SeamTokens(Calls: 0, TokensIn: 120_000, TokensOut: 8_000, ElapsedSeconds: 0));

        var total = Result().GetProperty("token_usage").GetProperty("total");
        Assert.Equal(128_000, total.GetProperty("total_tokens").GetInt32());
        var html = File.ReadAllText(_tracker.PagePath);
        Assert.Contains("Tokens In", html);
        Assert.DoesNotContain("AI Calls", html); // no call count was passed
    }

    [Fact]
    public void Finish_Failed_MarksTheRunFailed()
    {
        _tracker.Start(SeamRunTracker.FlowGenerate, "checkout");

        _tracker.Finish(failed: true, message: "PLAN_STALE", tokens: null);

        var r = Result();
        Assert.Equal("failed", r.GetProperty("status").GetString());
        Assert.Equal("PLAN_STALE", r.GetProperty("error").GetString());
    }

    [Fact]
    public void WithoutARun_TheSteps_DoNotTouchAForeignResultFile()
    {
        const string foreign = """{"command":"validate","status":"completed"}""";
        File.WriteAllText(_tracker.ResultPath, foreign);

        _tracker.Verdicts([new("TC-1", "Pay", "grounded", 0.9)]);
        _tracker.GroundingWritten([new("TC-1", "Pay", "grounded", 0.9)], repaired: false);
        _tracker.Dropped("TC-1", "Pay", "hallucinated");
        Assert.False(_tracker.Finish(false, null, null));

        Assert.Equal(foreign, File.ReadAllText(_tracker.ResultPath));
        Assert.False(File.Exists(_tracker.PagePath));
    }

    [Fact]
    public void AnotherCommandOverwritingTheResultFile_DoesNotLoseTheRun()
    {
        _tracker.Start(SeamRunTracker.FlowGenerate, "checkout");
        Analyze();
        _tracker.BatchStarted("checkout", 1, 3, 10, 4);
        _tracker.Verdicts([new("TC-1", "Pay", "hallucinated", 0.1)]);

        // spectra delete, run by the skill between the drop and the next step, writes its own result file.
        File.WriteAllText(_tracker.ResultPath, """{"command":"delete","status":"completed"}""");

        _tracker.Dropped("TC-1", "Pay", "hallucinated");
        _tracker.Finish(false, null, null);

        var r = Result();
        Assert.Equal("generate", r.GetProperty("command").GetString());
        Assert.Equal("completed", r.GetProperty("status").GetString());
        Assert.Equal(12, r.GetProperty("analysis").GetProperty("total_behaviors").GetInt32());
        Assert.True(r.GetProperty("verification")[0].GetProperty("dropped").GetBoolean());
    }

    [Fact]
    public void AFinishedRun_IsNotReopened_ByLateSteps()
    {
        _tracker.Start(SeamRunTracker.FlowGenerate, "checkout");
        _tracker.Finish(false, null, null);
        var before = File.ReadAllText(_tracker.ResultPath);

        _tracker.Verdicts([new("TC-9", "Late", "grounded", 0.9)]);

        Assert.Equal(before, File.ReadAllText(_tracker.ResultPath));
    }

    [Fact]
    public void StepsWithoutARun_CreateNoFiles()
    {
        // A seam command run on its own (no init-seam-progress) leaves no page or result file behind.
        _tracker.Analyzed("checkout", 1, 0, 1, Categories, Techniques, 1, 1);
        _tracker.BatchStarted("checkout", 1, 1, 1, 1);
        _tracker.TestsIngested("checkout", [new("TC-1", "Pay", "a.md")]);
        _tracker.CriteriaPrompted("docs/a.md");
        _tracker.CriteriaIngested("docs/a.md", 1, 0, 1);
        _tracker.UpdateTriaged("checkout", "triaged");
        _tracker.UpdatePrompted("checkout", "group G1");
        _tracker.UpdateIngested("checkout", 1, 0);

        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    [Fact]
    public void ALiveRunOfAnotherFlowOrSuite_IsRestartedAsTheStepsOwn()
    {
        _tracker.Start(SeamRunTracker.FlowGenerate, null); // what an older criteria skill's Step 0 starts
        _tracker.CriteriaPrompted("docs/a.md");
        Assert.Equal("extract-criteria", Result().GetProperty("command").GetString());
        Assert.Equal("extracting", Result().GetProperty("status").GetString());

        _tracker.Start(SeamRunTracker.FlowGenerate, "checkout");
        _tracker.Verdicts([new("TC-1", "Pay", "grounded", 0.9)]);
        _tracker.Analyzed("checkout", 1, 0, 1, Categories, Techniques, 1, 1); // same suite: kept
        Assert.Single(Result().GetProperty("verification").EnumerateArray());

        _tracker.Analyzed("other-suite", 1, 0, 1, Categories, Techniques, 1, 1); // another suite: a new run
        Assert.Equal("other-suite", Result().GetProperty("suite").GetString());
        Assert.False(Result().TryGetProperty("verification", out _));
    }

    [Fact]
    public void CriteriaRun_FeedsTheExtractionSummaryCards()
    {
        _tracker.Start(SeamRunTracker.FlowCriteria, null);

        _tracker.CriteriaPrompted("docs/a.md");
        _tracker.CriteriaIngested("docs/a.md", added: 4, modified: 1, totalForDoc: 5);
        _tracker.CriteriaIngested("docs/b.md", added: 2, modified: 0, totalForDoc: 2);
        _tracker.Finish(false, null, null);

        var r = Result();
        Assert.Equal("extract-criteria", r.GetProperty("command").GetString());
        Assert.Equal(2, r.GetProperty("documentsProcessed").GetInt32());
        Assert.Equal(6, r.GetProperty("criteriaNew").GetInt32());
        Assert.Equal(1, r.GetProperty("criteriaUpdated").GetInt32());
        Assert.Equal(7, r.GetProperty("totalCriteria").GetInt32());
        Assert.Contains("New Criteria", File.ReadAllText(_tracker.PagePath));
    }

    [Fact]
    public void UpdateRun_FeedsTheUpdateSummaryCards()
    {
        _tracker.Start(SeamRunTracker.FlowUpdate, "checkout");

        _tracker.UpdateTriaged("checkout", "triaged");
        _tracker.UpdatePrompted("checkout", "group G1");
        _tracker.UpdateIngested("checkout", written: 3, unchanged: 1);
        _tracker.UpdateIngested("checkout", written: 1, unchanged: 0);

        var r = Result();
        Assert.Equal("update", r.GetProperty("command").GetString());
        Assert.Equal(4, r.GetProperty("testsUpdated").GetInt32());
        Assert.Equal(1, r.GetProperty("testsUnchanged").GetInt32());
        Assert.Equal("updating", r.GetProperty("status").GetString());
    }
}

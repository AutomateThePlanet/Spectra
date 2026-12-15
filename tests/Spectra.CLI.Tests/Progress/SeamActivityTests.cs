using System.Text.Json;
using Spectra.CLI.Progress;

namespace Spectra.CLI.Tests.Progress;

/// <summary>
/// Spec 105: the per-step timings, the live-activity feed and the "Repairing" step of the generation page. No model, no CLI
/// process — the tracker with a controlled clock. The page shows only what was recorded.
/// </summary>
public sealed class SeamActivityTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"spectra-seam-activity-{Guid.NewGuid():N}");
    private DateTimeOffset _now = new(2026, 12, 15, 10, 0, 0, TimeSpan.Zero);
    private readonly SeamRunTracker _tracker;

    public SeamActivityTests()
    {
        Directory.CreateDirectory(_root);
        _tracker = new SeamRunTracker(_root) { Clock = () => _now };
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private void Advance(double seconds) => _now = _now.AddSeconds(seconds);

    private JsonElement Result()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(_tracker.ResultPath));
        return doc.RootElement.Clone();
    }

    private string Page() => File.ReadAllText(_tracker.PagePath);

    private static JsonElement[] Timings(JsonElement r, string step) =>
        r.GetProperty("timings").EnumerateArray().Where(t => t.GetProperty("step").GetString() == step).ToArray();

    private void StartGenerateRun(bool analysisDone = true)
    {
        _tracker.Start(SeamRunTracker.FlowGenerate, "storage");
        if (analysisDone)
        {
            _tracker.Note("analysis", null, "done", null);
        }
    }

    // ---- timings ----------------------------------------------------------------------------------------------

    [Fact]
    public void TheAnalysisIsTimed_FromTheRunStartToItsIngest()
    {
        StartGenerateRun(analysisDone: false);
        Advance(42);

        _tracker.Analyzed("storage", 3, 0, 3, null, null, plannedTotal: 3, totalBatches: 1);

        var analysis = Assert.Single(Timings(Result(), "analysis"));
        Assert.Equal(42.0, analysis.GetProperty("seconds").GetDouble());
        Assert.Equal("done", analysis.GetProperty("status").GetString());
    }

    [Fact]
    public void EachBatch_EachCritic_EachRepair_AndEachRecritic_IsATimedEntry()
    {
        StartGenerateRun(analysisDone: false);
        _tracker.Analyzed("storage", 3, 0, 3, null, null, 3, 1);
        _tracker.BatchStarted("storage", 1, 1, 3, 3);
        Advance(30);
        _tracker.TestsIngested("storage", [new SeamWrittenTest("TC-1", "One", "a.md"), new SeamWrittenTest("TC-2", "Two", "b.md")]);

        // critics start together (parallel), end at different times
        _tracker.Note("critic", "TC-1", "started", null);
        _tracker.Note("critic", "TC-2", "started", null);
        Advance(20);
        _tracker.Note("critic", "TC-1", "done", "grounded 0.95");
        Advance(15);
        _tracker.Note("critic", "TC-2", "done", "partial 0.6");

        // repair, then the re-critic of the repaired test
        _tracker.Note("repair", "TC-2", "started", "the exact message is invented");
        Advance(25);
        _tracker.Note("repair", "TC-2", "done", null);
        _tracker.Note("critic", "TC-2", "started", null); // after a repair the same note is the re-critic
        Advance(18);
        _tracker.Note("critic", "TC-2", "done", "grounded 0.9");

        var r = Result();
        Assert.Equal(30.0, Assert.Single(Timings(r, "generate")).GetProperty("seconds").GetDouble());
        Assert.Equal(1, Assert.Single(Timings(r, "generate")).GetProperty("batch").GetInt32());
        var critics = Timings(r, "critic");
        Assert.Equal([20.0, 35.0], critics.Select(c => c.GetProperty("seconds").GetDouble()).ToArray());
        Assert.Equal(25.0, Assert.Single(Timings(r, "repair")).GetProperty("seconds").GetDouble());
        var recritic = Assert.Single(Timings(r, "recritic"));
        Assert.Equal("TC-2", recritic.GetProperty("test").GetString());
        Assert.Equal(18.0, recritic.GetProperty("seconds").GetDouble());

        var totals = r.GetProperty("timing_totals");
        Assert.Equal(2, totals.GetProperty("critic").GetProperty("count").GetInt32());
        Assert.Equal(55.0, totals.GetProperty("critic").GetProperty("total_seconds").GetDouble());
        Assert.Equal(35.0, totals.GetProperty("critic").GetProperty("max_seconds").GetDouble()); // the parallel wall time
    }

    [Fact]
    public void AStepReportedStartedTwice_IsOneTiming_TheAgentsNoteThenTheCliCommand()
    {
        StartGenerateRun();
        _tracker.Note("critic", "TC-1", "started", null);
        Advance(3);
        _tracker.CriticStarted("TC-1"); // compile-critic-prompt, a few seconds later

        Assert.Single(Timings(Result(), "critic"));
        Assert.Single(Result().GetProperty("activity").GetProperty("events").EnumerateArray(),
            e => e.GetProperty("step").GetString() == "critic");
    }

    [Fact]
    public void ADoneWithoutAStart_HasNoSeconds_AndIsNeverGuessed()
    {
        StartGenerateRun();

        _tracker.Note("critic", "TC-9", "done", "grounded 0.9");

        var entry = Assert.Single(Timings(Result(), "critic"));
        Assert.False(entry.TryGetProperty("seconds", out _));
        Assert.Contains("not measured", Page());
    }

    [Fact]
    public void ASecondDone_AfterTheCliClosedTheStep_KeepsTheMeasuredTime()
    {
        StartGenerateRun();
        _tracker.Note("repair", "TC-2", "started", "claim");
        Advance(12);
        _tracker.RepairIngested("storage", ["TC-2"], [], []); // the CLI's ingest closes it
        _tracker.Note("repair", "TC-2", "done", null);        // the repairer's own end note

        var entry = Assert.Single(Timings(Result(), "repair"));
        Assert.Equal(12.0, entry.GetProperty("seconds").GetDouble());
    }

    // ---- the live feed ------------------------------------------------------------------------------------------

    [Fact]
    public void ParallelCritics_AreAllListedAsRunning_WithStartedAgo()
    {
        StartGenerateRun();
        _tracker.Note("critic", "TC-1", "started", null);
        Advance(5);
        _tracker.Note("critic", "TC-2", "started", null);
        Advance(40);

        // Any later write re-renders with the new clock; the page lists both critics as running.
        _tracker.Note("critic", "TC-3", "started", null);
        var page = Page();

        Assert.Contains("Critic TC-1", page);
        Assert.Contains("Critic TC-2", page);
        Assert.Contains("Critic TC-3", page);
        Assert.Contains("started 45 s ago", page);   // TC-1
        Assert.Contains("started 40 s ago", page);   // TC-2
        Assert.Contains("started 0 s ago", page);    // TC-3
        Assert.Contains("last activity 0 s ago", page);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(page, "class=\"action\"").Count);
    }

    [Fact]
    public void ThePerTestList_ShowsWaiting_Verifying_Verdict_WithItsReason_Repairing_AndDone()
    {
        StartGenerateRun();
        _tracker.TestsIngested("storage",
        [
            new SeamWrittenTest("TC-1", "One", "a.md"), new SeamWrittenTest("TC-2", "Two", "b.md"),
            new SeamWrittenTest("TC-3", "Three", "c.md"), new SeamWrittenTest("TC-4", "Four", "d.md")
        ]);
        Assert.Equal(4, StatusesOf(Result()).Count(s => s.Value == "waiting"));

        _tracker.Note("critic", "TC-1", "started", null);
        _tracker.Verdicts(
        [
            new SeamVerdict("TC-2", "Two", "partial", 0.6, "needs-doc-detail"),
            new SeamVerdict("TC-3", "Three", "partial", 0.55)
        ]);
        _tracker.Note("repair", "TC-3", "started", "an invented email");
        _tracker.GroundingWritten([new SeamVerdict("TC-2", "Two", "partial", 0.6)], repaired: false);

        var statuses = StatusesOf(Result());
        Assert.Equal("verifying", statuses["TC-1"]);
        Assert.Equal("done", statuses["TC-2"]);
        Assert.Equal("repairing", statuses["TC-3"]);
        Assert.Equal("waiting", statuses["TC-4"]);

        var page = Page();
        Assert.Contains("data-test=\"TC-1\"", page);
        Assert.Contains("an invented email", page);
        Assert.Contains("test-badge waiting", page);
        Assert.Contains("test-badge repairing", page);
    }

    [Fact]
    public void APartial_ShowsItsReason_OnThePage()
    {
        StartGenerateRun();
        _tracker.TestsIngested("storage", [new SeamWrittenTest("TC-2", "Two", "b.md")]);

        _tracker.Verdicts([new SeamVerdict("TC-2", "Two", "partial", 0.6, "needs-doc-detail")]);

        Assert.Contains("partial (needs-doc-detail)", Page());
    }

    [Fact]
    public void TheLastTenEvents_AreShown_NewestFirst_WithTimestamps()
    {
        StartGenerateRun();
        for (var i = 1; i <= 14; i++)
        {
            Advance(1);
            _tracker.Note("critic", $"TC-{i}", "started", null);
        }

        var page = Page();
        var events = page[page.IndexOf("id=\"recent-events\"", StringComparison.Ordinal)..];
        events = events[..events.IndexOf("</section>", StringComparison.Ordinal)];

        Assert.Equal(10, System.Text.RegularExpressions.Regex.Matches(events, "class=\"event\"").Count);
        Assert.True(events.IndexOf("TC-14", StringComparison.Ordinal) < events.IndexOf("TC-5", StringComparison.Ordinal));
        Assert.DoesNotContain("TC-4<", events);
        Assert.Contains(_now.ToLocalTime().ToString("HH:mm:ss"), events);
    }

    [Fact]
    public void TheEventLog_IsCapped_InTheStateFile()
    {
        StartGenerateRun();
        for (var i = 0; i < 130; i++)
        {
            _tracker.Note("critic", "TC-1", i % 2 == 0 ? "started" : "done", "grounded 0.9");
        }

        Assert.Equal(100, Result().GetProperty("activity").GetProperty("events").GetArrayLength());
    }

    // ---- the stall warning --------------------------------------------------------------------------------------

    [Fact]
    public void NoActivityFor3Minutes_ShowsTheWarning_InTheRenderedPage()
    {
        StartGenerateRun();
        _tracker.Note("critic", "TC-1", "started", null);

        // The page, rendered 3 minutes after the last recorded activity.
        var page = RenderAt(_now.AddSeconds(180));

        Assert.Contains("No progress for 3 min – check the Claude Code session", page);
        Assert.DoesNotContain("data-live=\"true\" hidden", page);
        Assert.Matches("id=\"stall-warning\"[^>]*data-live=\"true\"(?![^>]*hidden)", page);
    }

    [Fact]
    public void RecentActivity_KeepsTheWarningHidden()
    {
        StartGenerateRun();
        _tracker.Note("critic", "TC-1", "started", null);

        var page = RenderAt(_now.AddSeconds(179));

        Assert.Matches("id=\"stall-warning\"[^>]*hidden", page);
    }

    [Fact]
    public void WaitingForApproval_NeverWarns_AndTheScriptKeepsItCurrent()
    {
        StartGenerateRun(analysisDone: false);
        _tracker.Analyzed("storage", 3, 0, 3, null, null, 3, 1);
        _tracker.Note("analysis", null, "done", "3 behaviours");

        var page = RenderAt(_now.AddMinutes(30));

        Assert.Matches("id=\"stall-warning\"[^>]*data-live=\"false\"[^>]*hidden", page);
        Assert.Contains("Waiting for your approval in the Claude Code session.", page);
        Assert.Contains("document.querySelectorAll('[data-since]')", page);
        Assert.Contains("data-threshold=\"180\"", page);
    }

    [Fact]
    public void ACompletedRun_ShowsNoLiveParts_ButKeepsTheTimings()
    {
        StartGenerateRun();
        _tracker.Note("critic", "TC-1", "started", null);
        Advance(20);
        _tracker.Note("critic", "TC-1", "done", "grounded 0.95");
        Advance(5);
        _tracker.Finish(failed: false, message: null, tokens: null);

        var page = Page();

        Assert.Matches("id=\"stall-warning\"[^>]*data-live=\"false\"", page);
        Assert.Contains("The run has finished.", page);
        Assert.Contains("Critic TC-1", page);
        Assert.Contains("20 s", page);
        Assert.Contains("Run so far (wall clock)", page);
        Assert.True(Result().GetProperty("run_summary").TryGetProperty("step_timings", out var timings));
        Assert.Equal(1, timings.GetProperty("critic").GetProperty("count").GetInt32());
    }

    [Fact]
    public void ARunWithoutActivity_RendersNoActivitySections()
    {
        var other = new SeamRunTracker(Path.Combine(_root, "other")) { Clock = () => _now };
        other.Start(SeamRunTracker.FlowCriteria, null);

        var page = File.ReadAllText(other.PagePath);

        Assert.DoesNotContain("id=\"live-activity\"", page);
        Assert.DoesNotContain("id=\"step-timings\"", page);
    }

    [Fact]
    public void NothingIsInvented_TheStepListHoldsOnlyWhatWasRecorded()
    {
        StartGenerateRun();
        _tracker.Note("critic", "TC-1", "started", null);

        var timings = Result().GetProperty("timings").EnumerateArray().Select(t => t.GetProperty("step").GetString() ?? "").ToArray();

        Assert.Equal(new[] { "analysis", "critic" }, timings); // no repair, no generation: nobody reported them
        Assert.DoesNotContain("Repair", Page().Split("id=\"step-timings\"")[1]);
    }

    [Fact]
    public void WithoutALiveRun_ANoteChangesNothing()
    {
        var recorded = _tracker.Note("critic", "TC-1", "started", null);

        Assert.False(recorded);
        Assert.False(File.Exists(_tracker.ResultPath));
        Assert.False(File.Exists(_tracker.StatePath));
    }

    // ---- the Repairing step --------------------------------------------------------------------------------------

    [Fact]
    public void ARepair_StaysOnTheGenerationPage_AsTheRepairingStep()
    {
        StartGenerateRun();
        _tracker.TestsIngested("storage", [new SeamWrittenTest("TC-2", "Two", "b.md")]);
        _tracker.Verdicts([new SeamVerdict("TC-2", "Two", "partial", 0.6)]);

        _tracker.RepairStarted("storage", ["TC-2"]);

        var r = Result();
        Assert.Equal("generate", r.GetProperty("command").GetString());
        Assert.Equal("repairing", r.GetProperty("status").GetString());
        var page = Page();
        Assert.Contains("Test Generation", page);
        Assert.DoesNotContain("Test Update", page);
        Assert.DoesNotContain("Classifying", page);
        Assert.Matches("class=\"step active\"><div class=\"step-dot\"></div>Repairing", page);
        Assert.True(page.IndexOf(">Verifying<", StringComparison.Ordinal) < page.IndexOf(">Repairing<", StringComparison.Ordinal));
        Assert.True(page.IndexOf(">Repairing<", StringComparison.Ordinal) < page.IndexOf(">Completed<", StringComparison.Ordinal));
    }

    [Fact]
    public void TheRepairIngest_AndTheReCritic_StayOnRepairing_UntilCompleted()
    {
        StartGenerateRun();
        _tracker.TestsIngested("storage", [new SeamWrittenTest("TC-2", "Two", "b.md")]);
        _tracker.Verdicts([new SeamVerdict("TC-2", "Two", "partial", 0.6)]);
        _tracker.RepairStarted("storage", ["TC-2"]);

        _tracker.RepairIngested("storage", ["TC-2"], [], []);
        Assert.Equal("repairing", Result().GetProperty("status").GetString());
        Assert.Equal("generate", Result().GetProperty("command").GetString());

        _tracker.CriticStarted("TC-2"); // compile-critic-prompt of the re-critic
        Assert.Single(Timings(Result(), "recritic"));
        _tracker.Verdicts([new SeamVerdict("TC-2", "Two", "grounded", 0.9)]);
        Assert.Equal("repairing", Result().GetProperty("status").GetString());
        _tracker.GroundingWritten([new SeamVerdict("TC-2", "Two", "grounded", 0.9)], repaired: true);
        Assert.Equal("repairing", Result().GetProperty("status").GetString());
        Assert.Equal("repaired to grounded", StatusesOfDetail(Result())["TC-2"]);

        _tracker.Finish(false, null, null);
        Assert.Equal("completed", Result().GetProperty("status").GetString());
    }

    [Fact]
    public void ARepairIngest_OnAnUpdateRun_IsStillAnUpdateIngest()
    {
        _tracker.Start(SeamRunTracker.FlowUpdate, "storage");

        _tracker.RepairIngested("storage", ["TC-2"], [], []);

        Assert.Equal("update", Result().GetProperty("command").GetString());
        Assert.Equal(1, Result().GetProperty("testsUpdated").GetInt32());
    }

    [Fact]
    public void TheGenerateStepper_HasRepairingBetweenVerifyingAndCompleted()
    {
        Assert.Equal(["analyzing", "analyzed", "generating", "verifying", "repairing", "completed"], ProgressPhases.Generate);
    }

    // ---- concurrency ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task CriticsReportingAtTheSameTime_LoseNothing()
    {
        StartGenerateRun();
        var ids = Enumerable.Range(1, 12).Select(i => $"TC-{i}").ToArray();

        // each critic is its own process in real life: its own tracker over the same folder
        await Task.WhenAll(ids.Select(id => Task.Run(() =>
        {
            var tracker = new SeamRunTracker(_root);
            tracker.Note("critic", id, "started", null);
            tracker.Note("critic", id, "done", "grounded 0.9");
        })));

        var r = Result();
        Assert.Equal(12, Timings(r, "critic").Length);
        Assert.All(Timings(r, "critic"), t => Assert.Equal("done", t.GetProperty("status").GetString()));
        Assert.Equal(24, r.GetProperty("activity").GetProperty("events").EnumerateArray().Count(e => e.GetProperty("step").GetString() == "critic"));
        Assert.Equal(12, StatusesOf(r).Count(s => s.Value == "grounded"));
    }

    private string RenderAt(DateTimeOffset now)
    {
        var path = Path.Combine(_root, "page-at.html");
        ProgressPageWriter.WriteProgressPage(path, File.ReadAllText(_tracker.ResultPath), isTerminal: false, "Test Generation", now);
        return File.ReadAllText(path);
    }

    private static Dictionary<string, string> StatusesOf(JsonElement r) =>
        r.GetProperty("activity").GetProperty("tests").EnumerateArray()
            .ToDictionary(t => t.GetProperty("id").GetString()!, t => t.GetProperty("status").GetString()!);

    private static Dictionary<string, string?> StatusesOfDetail(JsonElement r) =>
        r.GetProperty("activity").GetProperty("tests").EnumerateArray()
            .ToDictionary(t => t.GetProperty("id").GetString()!, t => t.TryGetProperty("detail", out var d) ? d.GetString() : null);
}

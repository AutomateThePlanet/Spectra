using System.Text.RegularExpressions;
using Spectra.CLI.Progress;

namespace Spectra.CLI.Tests.Progress;

/// <summary>
/// Golden test for the page states of a seam run: analyzed / waiting for approval, generating batch 2 of 3, verifying,
/// completed. The golden is the page's visible text (tags, styles and scripts stripped, the clock line dropped), so a
/// change to what the user reads shows up as a diff. Record with SPECTRA_GOLDEN_RECORD=1.
/// </summary>
public sealed class SeamProgressPageStatesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"spectra-seam-page-{Guid.NewGuid():N}");
    private readonly SeamRunTracker _tracker;

    public SeamProgressPageStatesTests()
    {
        Directory.CreateDirectory(_root);
        _tracker = new SeamRunTracker(_root) { Clock = () => new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.Zero) };
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Spectra.sln")) && !Directory.Exists(Path.Combine(dir.FullName, ".git")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }

    private string VisibleText()
    {
        var html = File.ReadAllText(_tracker.PagePath);
        html = Regex.Replace(html, "<(script|style)[^>]*>.*?</\\1>", "", RegexOptions.Singleline);
        var text = Regex.Replace(html, "<[^>]+>", "\n");
        text = System.Net.WebUtility.HtmlDecode(text);
        var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("Last updated", StringComparison.Ordinal));
        return string.Join("\n", lines) + "\n";
    }

    private void Check(string state)
    {
        var path = Path.Combine(RepoRoot(), "tests", "Spectra.CLI.Tests", "Golden", "progress", state + ".txt");
        var actual = VisibleText();
        if (Environment.GetEnvironmentVariable("SPECTRA_GOLDEN_RECORD") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, actual);
        }

        Assert.True(File.Exists(path), $"golden {path} is missing; record it with SPECTRA_GOLDEN_RECORD=1");
        Assert.Equal(File.ReadAllText(path).Replace("\r\n", "\n"), actual);
    }

    private void Analyzed() => _tracker.Analyzed("checkout", 12, 2, 10,
        new Dictionary<string, int> { ["happy_path"] = 5, ["negative"] = 3, ["boundary"] = 2 },
        new Dictionary<string, int> { ["BVA"] = 2, ["EP"] = 5, ["EG"] = 3 }, plannedTotal: 10, totalBatches: 3);

    [Fact]
    public void Analyzed_WaitingForApproval()
    {
        _tracker.Start(SeamRunTracker.FlowGenerate, "checkout");
        Analyzed();
        Check("01-analyzed-waiting");
    }

    [Fact]
    public void Generating_Batch2Of3()
    {
        _tracker.Start(SeamRunTracker.FlowGenerate, "checkout");
        Analyzed();
        _tracker.BatchStarted("checkout", 1, 3, 10, 4);
        _tracker.TestsIngested("checkout", [new("TC-1", "Pay by card", "a.md"), new("TC-2", "Pay by voucher", "b.md"), new("TC-3", "Refund", "c.md"), new("TC-4", "Void", "d.md")]);
        _tracker.BatchStarted("checkout", 2, 3, 10, 3);
        Check("02-generating-batch-2-of-3");
    }

    [Fact]
    public void Verifying()
    {
        _tracker.Start(SeamRunTracker.FlowGenerate, "checkout");
        Analyzed();
        _tracker.BatchStarted("checkout", 1, 3, 10, 4);
        _tracker.TestsIngested("checkout", [new("TC-1", "Pay by card", "a.md"), new("TC-2", "Pay by voucher", "b.md"), new("TC-3", "Refund", "c.md"), new("TC-4", "Void", "d.md")]);
        _tracker.Verdicts([new("TC-1", "Pay by card", "grounded", 0.95), new("TC-2", "Pay by voucher", "partial", 0.6)]);
        Check("03-verifying");
    }

    [Fact]
    public void Completed()
    {
        _tracker.Start(SeamRunTracker.FlowGenerate, "checkout");
        Analyzed();
        _tracker.BatchStarted("checkout", 1, 1, 3, 3);
        _tracker.TestsIngested("checkout", [new("TC-1", "Pay by card", "test-cases/checkout/TC-1.md"), new("TC-2", "Pay by voucher", "test-cases/checkout/TC-2.md"), new("TC-3", "Void", "test-cases/checkout/TC-3.md")]);
        _tracker.Verdicts([new("TC-1", "Pay by card", "grounded", 0.95), new("TC-2", "Pay by voucher", "partial", 0.6), new("TC-3", "Void", "hallucinated", 0.1)]);
        _tracker.GroundingWritten([new("TC-2", "Pay by voucher", "grounded", 0.9)], repaired: true);
        _tracker.Dropped("TC-3", "Void", "hallucinated");
        _tracker.Finish(failed: false, message: null, tokens: null);
        Check("04-completed");
    }

    [Fact]
    public void TheGeneratePage_NeverUsesFetch_AndEmbedsItsData()
    {
        _tracker.Start(SeamRunTracker.FlowGenerate, "checkout");
        Analyzed();

        var html = File.ReadAllText(_tracker.PagePath);

        Assert.DoesNotContain("fetch(", html);
        Assert.DoesNotContain("progress.json", html);
        Assert.Contains("Category Breakdown", html);
        Assert.Contains("Technique Breakdown", html);
    }

    [Fact]
    public void AVerifyingGenerateRun_ShowsTheGenerateStepper_NotTheUpdateOne()
    {
        _tracker.Start(SeamRunTracker.FlowGenerate, "checkout");
        _tracker.Verdicts([new("TC-1", "Pay", "grounded", 0.9)]);

        var text = VisibleText();

        Assert.Contains("Generating", text);
        Assert.DoesNotContain("Classifying", text);
    }
}

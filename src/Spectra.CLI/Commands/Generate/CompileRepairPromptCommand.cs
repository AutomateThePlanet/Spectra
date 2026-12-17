using System.CommandLine;
using System.Text.Json;
using Spectra.CLI.Infrastructure;
using Spectra.CLI.Options;
using Spectra.CLI.Source;
using Spectra.CLI.Verification;
using Spectra.Core.Config;
using Spectra.Core.Index;
using Spectra.Core.Models;
using Spectra.Core.Models.Config;
using Spectra.Core.Models.Grounding;
using Spectra.Core.Parsing;
using Spectra.Core.Source;

namespace Spectra.CLI.Commands.Generate;

/// <summary>
/// Spec 071 FR4: <c>spectra ai compile-repair-prompt</c>. Deterministic, model-free repair-prompt
/// compiler for partial tests. Reads the test artifact and its per-test verdict JSON, emits a
/// plain-text repair prompt to stdout. Refuses (exit 4) for a grounded verdict; Spec 090 (FR-A6) accepts
/// hallucinated as well as partial verdicts.
/// Mirrors compile-critic-prompt in structure; never calls a model.
/// </summary>
public sealed class CompileRepairPromptCommand : Command
{
    private const int ExitSuccess = 0;
    private const int ExitError = 1;
    private const int ExitRefused = 4;
    private const int ExitVerdictEmpty = 5;
    private const int ExitVerdictParseFailed = 6;

    public CompileRepairPromptCommand()
        : base("compile-repair-prompt", "Compile a targeted repair prompt for a partial test (Spec 071, no model call)")
    {
        var suiteOption = new Option<string>(["--suite", "-s"], "Suite name to resolve the test from") { IsRequired = true };
        var testOption = new Option<string>(["--test", "-t"], "Test ID to compile repair prompt for") { IsRequired = true };
        var fromOption = new Option<string?>("--from", "Verdict JSON file path (default: .spectra/verdicts/critic-verdict-{id}.json)");
        // Spec 103 FR-015: the reviewer objection reaches the rewrite alongside the critic findings.
        var feedbackOption = new Option<string?>("--feedback", "Reviewer feedback text to include in the repair prompt (Spec 103)");
        var feedbackFromReviewFlag = new Option<bool>("--feedback-from-review", "Use the note already recorded on the test grounding block as the reviewer feedback (Spec 103)");

        AddOption(suiteOption);
        AddOption(testOption);
        AddOption(fromOption);
        AddOption(feedbackOption);
        AddOption(feedbackFromReviewFlag);

        this.SetHandler(async (context) =>
        {
            var suite = context.ParseResult.GetValueForOption(suiteOption)!;
            var testId = context.ParseResult.GetValueForOption(testOption)!;
            var from = context.ParseResult.GetValueForOption(fromOption);
            var feedback = context.ParseResult.GetValueForOption(feedbackOption);
            var feedbackFromReview = context.ParseResult.GetValueForOption(feedbackFromReviewFlag);
            context.ExitCode = await RunAsync(suite, testId, from, feedback, feedbackFromReview, context.GetCancellationToken());
            if (context.ExitCode == 0 && !string.IsNullOrWhiteSpace(suite) && !string.IsNullOrWhiteSpace(testId))
            {
                // The progress page: the "Repairing" step of the generation run.
                Spectra.CLI.Progress.SeamRunTracker.ForCurrentDirectory().RepairStarted(suite, [testId]);
            }
        });
    }

    private static async Task<int> RunAsync(string suite, string testId, string? from, string? feedback, bool feedbackFromReview, CancellationToken ct)
    {
        var currentDir = Directory.GetCurrentDirectory();

        // Spec 080 A5: read command — defaults when there is no config, exit 1 on a malformed or invalid one.
        var loaded = await ConfigLoader.LoadForReadAsync(currentDir, ConfigSections.Source | ConfigSections.Tests, ct);
        if (!loaded.IsSuccess)
        {
            Console.Error.WriteLine(loaded.Error);
            return ExitError;
        }
        var config = loaded.Config!;
        foreach (var warning in loaded.Warnings)
        {
            Console.Error.WriteLine($"Warning: {warning}");
        }
        var testsDir = config.Tests.Dir;
        var suitePath = Path.Combine(currentDir, testsDir, suite);
        var indexPath = IndexWriter.GetIndexPath(suitePath);

        var index = await new IndexWriter().ReadAsync(indexPath, ct);
        if (index is null)
        {
            Console.Error.WriteLine($"Suite index not found: {indexPath}");
            return ExitError;
        }

        var entry = index.Tests.FirstOrDefault(t => string.Equals(t.Id, testId, StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            Console.Error.WriteLine($"Test id '{testId}' not found in suite '{suite}'.");
            return ExitError;
        }

        var testFilePath = Path.Combine(suitePath, entry.File);
        if (!File.Exists(testFilePath))
        {
            Console.Error.WriteLine($"Test file not found: {testFilePath}");
            return ExitError;
        }

        var fileContent = await File.ReadAllTextAsync(testFilePath, ct);
        var relativePath = Path.GetRelativePath(currentDir, testFilePath);
        var parsed = new TestCaseParser(captureLayout: false).Parse(fileContent, relativePath);
        if (!parsed.IsSuccess || parsed.Value is null)
        {
            Console.Error.WriteLine($"Could not parse test file: {testFilePath}");
            return ExitError;
        }
        var test = parsed.Value;

        // Resolve verdict file
        var verdictPath = from ?? Path.Combine(currentDir, ".spectra", "verdicts", $"critic-verdict-{testId}.json");
        if (!File.Exists(verdictPath))
        {
            Console.Error.WriteLine($"Verdict file not found: {verdictPath}. Run the critic for this test first.");
            return ExitVerdictEmpty;
        }

        // Spec 097 (FR-010): a stale verdict never drives the test's repair attempt — the same check and message as the
        // ingest. The record-time rule applies to the verdict file the record describes (the default path); a custom
        // --from gets the fingerprint rule only.
        if (VerdictFreshness.Check(currentDir, testId, test, from is null ? verdictPath : null) is { IsStale: true } stale)
        {
            Console.Error.WriteLine($"{VerdictFreshness.ErrorVerdictStale}: {stale.Message(testId)}");
            return ExitRefused;
        }

        var verdictJson = await File.ReadAllTextAsync(verdictPath, ct);
        if (string.IsNullOrWhiteSpace(verdictJson))
        {
            Console.Error.WriteLine($"Verdict file is empty: {verdictPath}");
            return ExitVerdictEmpty;
        }

        var classification = VerdictIngestor.Classify(verdictJson);
        if (!classification.IsSuccess)
        {
            Console.Error.WriteLine($"Could not parse verdict file: {string.Join("; ", classification.Errors)}");
            return ExitVerdictParseFailed;
        }

        var verResult = classification.Result!;

        // Spec 103 (FR-015): --feedback-from-review reads the note the reviewer just recorded, so the skill does not
        // have to carry the text through the chain by hand.
        var reviewerFeedback = !string.IsNullOrWhiteSpace(feedback)
            ? feedback
            : feedbackFromReview ? test.Grounding?.Note : null;

        // Spec 090 (FR-A6): partial and hallucinated verdicts can be repaired (the update flow repairs a hallucinated
        // edit once instead of dropping a test that existed before); a grounded verdict has nothing to repair — unless
        // a reviewer says otherwise (Spec 103: `feedback --fix` on a test the critic got wrong).
        if (verResult.Verdict is not (VerificationVerdict.Partial or VerificationVerdict.Hallucinated)
            && string.IsNullOrWhiteSpace(reviewerFeedback))
        {
            Console.Error.WriteLine(
                $"Refusing to compile repair prompt: verdict is '{verResult.Verdict.ToString().ToLowerInvariant()}' (repair is for partial or hallucinated verdicts only).");
            return ExitRefused;
        }

        var nonGrounded = verResult.Findings
            .Where(f => f.Status != FindingStatus.Grounded)
            .ToList();

        // Load source docs from test's source_refs
        IReadOnlyList<SourceDocument> sourceDocs;
        try
        {
            var roots = DocRootSet.Create(currentDir, config.Source).WriteWarnings();
            sourceDocs = await SourceRefDocumentLoader.LoadAsync(test.SourceRefs, currentDir, roots.FullPaths, failOnMissing: true, ct,
                note => Console.Error.WriteLine($"Warning: {note}"));
        }
        catch (FileNotFoundException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return ExitError;
        }

        var (prompt, refusalReason) = RepairPromptCompiler.Compile(test, nonGrounded, sourceDocs, reviewerFeedback);
        if (prompt is null)
        {
            Console.Error.WriteLine($"Refused to compile repair prompt: {refusalReason}");
            return ExitRefused;
        }

        Console.Out.Write(prompt);
        if (!prompt.EndsWith('\n')) Console.Out.WriteLine();
        return ExitSuccess;
    }
}

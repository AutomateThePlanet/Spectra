using System.CommandLine;
using Spectra.CLI.Infrastructure;
using Spectra.CLI.Options;
using Spectra.CLI.Output;
using Spectra.CLI.Progress;

namespace Spectra.CLI.Commands.Ai;

/// <summary>
/// <c>spectra ai progress-note</c>: the agents report that a step started, finished or failed, so a long step never looks
/// stuck. It only appends to the live run's state (<c>.spectra/seam-run.json</c>, under the run's lock) and re-renders
/// <c>.spectra-progress.html</c> — no other side effect, no config, no test or index access — so critics running in
/// parallel can each call it. Without a live run it changes nothing and still succeeds (an older skill never started one).
/// </summary>
public sealed class ProgressNoteCommand : Command
{
    /// <summary>The longest <c>--detail</c> kept; the page shows a short text.</summary>
    public const int MaxDetailLength = 200;

    public ProgressNoteCommand() : base("progress-note",
        "Record that a step started, finished or failed on the live progress page (no other effect)")
    {
        var stepOption = new Option<string>("--step", "analysis | generate | critic | repair | recritic") { IsRequired = true };
        stepOption.FromAmong([.. SeamRunTracker.Steps]);
        var testOption = new Option<string?>("--test", "The test the step works on (omit for analysis or a whole batch)");
        var statusOption = new Option<string>("--status", "started | done | failed") { IsRequired = true };
        statusOption.FromAmong([.. SeamRunTracker.NoteStatuses]);
        var detailOption = new Option<string?>("--detail",
            "Short text: the verdict and score on done; the claim being fixed for a repair; the reason on failed");
        AddOption(stepOption);
        AddOption(testOption);
        AddOption(statusOption);
        AddOption(detailOption);

        this.SetHandler(context =>
        {
            var json = context.ParseResult.GetValueForOption(GlobalOptions.OutputFormatOption) == OutputFormat.Json;
            var step = context.ParseResult.GetValueForOption(stepOption)!;
            var test = context.ParseResult.GetValueForOption(testOption);
            var status = context.ParseResult.GetValueForOption(statusOption)!;
            var detail = context.ParseResult.GetValueForOption(detailOption);
            if (detail is { Length: > MaxDetailLength })
            {
                detail = detail[..(MaxDetailLength - 1)] + "…";
            }

            var recorded = SeamRunTracker.ForCurrentDirectory().Note(step, test, status, detail);
            if (json)
            {
                Console.Out.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
                {
                    command = "progress-note",
                    recorded,
                    step,
                    test,
                    status
                }));
            }
            else
            {
                Console.WriteLine(recorded
                    ? $"Noted: {step}{(string.IsNullOrEmpty(test) ? "" : " " + test)} {status}"
                    : "No active seam run (nothing recorded).");
            }

            context.ExitCode = ExitCodes.Success;
        });
    }
}

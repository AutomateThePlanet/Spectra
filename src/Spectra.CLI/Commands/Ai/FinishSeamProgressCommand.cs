using System.CommandLine;
using Spectra.CLI.Infrastructure;
using Spectra.CLI.Options;
using Spectra.CLI.Output;
using Spectra.CLI.Progress;

namespace Spectra.CLI.Commands.Ai;

/// <summary>
/// The final report step of a seam run: completes the rich progress page (<c>.spectra-progress.html</c>) with the run summary.
/// The CLI cannot see the agent's tokens, so token cards appear only when the caller passes real figures
/// (<c>--tokens-in</c> / <c>--tokens-out</c>); nothing is estimated.
/// </summary>
public sealed class FinishSeamProgressCommand : Command
{
    public FinishSeamProgressCommand() : base("finish-seam-progress",
        "Complete the rich progress page for the current seam run (run summary; token usage only when passed)")
    {
        var failedOption = new Option<bool>("--failed", "Mark the run failed instead of completed");
        var messageOption = new Option<string?>("--message", "Final message shown on the page (default: a summary)");
        var tokensInOption = new Option<int?>("--tokens-in", "Real input tokens the agent used (omit when unknown)");
        var tokensOutOption = new Option<int?>("--tokens-out", "Real output tokens the agent used (omit when unknown)");
        var callsOption = new Option<int?>("--ai-calls", "Real number of model calls (optional)");
        var secondsOption = new Option<double?>("--ai-seconds", "Real model time in seconds (optional)");
        AddOption(failedOption);
        AddOption(messageOption);
        AddOption(tokensInOption);
        AddOption(tokensOutOption);
        AddOption(callsOption);
        AddOption(secondsOption);

        this.SetHandler(context =>
        {
            var json = context.ParseResult.GetValueForOption(GlobalOptions.OutputFormatOption) == OutputFormat.Json;
            var failed = context.ParseResult.GetValueForOption(failedOption);
            var message = context.ParseResult.GetValueForOption(messageOption);
            var tokensIn = context.ParseResult.GetValueForOption(tokensInOption);
            var tokensOut = context.ParseResult.GetValueForOption(tokensOutOption);
            var calls = context.ParseResult.GetValueForOption(callsOption);
            var seconds = context.ParseResult.GetValueForOption(secondsOption);

            SeamTokens? tokens = tokensIn is null && tokensOut is null
                ? null
                : new SeamTokens(calls ?? 0, tokensIn ?? 0, tokensOut ?? 0, seconds ?? 0);

            var finished = SeamRunTracker.ForCurrentDirectory().Finish(failed, message, tokens);
            if (json)
            {
                Console.Out.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
                {
                    command = "finish-seam-progress",
                    status = finished ? (failed ? "failed" : "completed") : "no_active_run",
                    path = SeamRunTracker.PageFileName
                }));
            }
            else
            {
                Console.WriteLine(finished
                    ? $"Progress page completed: {SeamRunTracker.PageFileName}"
                    : "No active seam run to complete (nothing changed).");
            }

            // No active run is not an error: an older skill never started one.
            context.ExitCode = ExitCodes.Success;
        });
    }
}

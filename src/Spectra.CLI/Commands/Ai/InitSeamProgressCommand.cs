using System.CommandLine;
using System.Diagnostics;
using Spectra.CLI.Infrastructure;
using Spectra.CLI.Options;
using Spectra.CLI.Output;
using Spectra.CLI.Progress;
using Spectra.CLI.Results;

namespace Spectra.CLI.Commands.Ai;

/// <summary>
/// Starts the rich progress page (<c>.spectra-progress.html</c>) for a seam run and opens it in the OS default browser
/// (suppress with <c>--no-open</c> for CI/headless runs). Called by the seam skills (spectra-generate, spectra-criteria,
/// spectra-update) at Step 0. It resets <c>.spectra-result.json</c> for the flow; the seam commands then feed the page
/// as they run, and <c>spectra ai finish-seam-progress</c> completes it. The page's data is inline, so it renders on file://.
///
/// Kept as <c>init-seam-progress</c> so skills installed before the rich page came back keep working: with no flags it
/// starts a generate run, exactly what their Step 0 asks for. The old fetch-based <c>.spectra/seam-progress.html</c> is gone.
/// </summary>
public sealed class InitSeamProgressCommand : Command
{
    public InitSeamProgressCommand() : base("init-seam-progress",
        "Start the rich progress page (.spectra-progress.html) for a seam run and open it")
    {
        var noOpenOption = new Option<bool>("--no-open",
            description: "Skip auto-opening the page in the browser (use in CI/headless)");
        var flowOption = new Option<string>("--flow", () => SeamRunTracker.FlowGenerate,
            "Which seam run: generate, extract-criteria or update");
        var suiteOption = new Option<string?>(["--suite", "-s"], "Suite the run targets (shown on the page)");
        this.AddOption(noOpenOption);
        this.AddOption(flowOption);
        this.AddOption(suiteOption);

        this.SetHandler(context =>
        {
            var outputFormat = context.ParseResult.GetValueForOption(GlobalOptions.OutputFormatOption);
            var noOpen = context.ParseResult.GetValueForOption(noOpenOption);
            var flow = context.ParseResult.GetValueForOption(flowOption) ?? SeamRunTracker.FlowGenerate;
            var suite = context.ParseResult.GetValueForOption(suiteOption);

            if (flow == "criteria")
            {
                flow = SeamRunTracker.FlowCriteria;
            }

            if (!SeamRunTracker.IsKnownFlow(flow))
            {
                Console.Error.WriteLine($"Unknown --flow '{flow}'. Use generate, extract-criteria or update.");
                context.ExitCode = ExitCodes.Error;
                return;
            }

            try
            {
                var tracker = SeamRunTracker.ForCurrentDirectory();
                tracker.Start(flow, suite);
                if (!File.Exists(tracker.PagePath))
                {
                    Console.Error.WriteLine($"Error writing the progress page: {tracker.PagePath} was not created.");
                    context.ExitCode = ExitCodes.Error;
                    return;
                }

                // The old fetch-based page is retired; remove a stale copy so nobody opens it by habit.
                TryDelete(Path.Combine(Directory.GetCurrentDirectory(), ".spectra", "seam-progress.html"));

                var opened = false;
                if (!noOpen)
                {
                    try
                    {
                        // UseShellExecute=true delegates to the OS default browser on all platforms.
                        Process.Start(new ProcessStartInfo(tracker.PagePath) { UseShellExecute = true });
                        opened = true;
                    }
                    catch
                    {
                        // Non-fatal: the page was written; the user can open it manually.
                    }
                }

                var result = new OpenResult
                {
                    Command = "init-seam-progress",
                    Status = "completed",
                    Path = Path.GetRelativePath(Directory.GetCurrentDirectory(), tracker.PagePath),
                    Opened = opened
                };

                if (outputFormat == OutputFormat.Json)
                    JsonResultWriter.Write(result);
                else
                    Console.WriteLine(opened
                        ? $"Started and opened: {result.Path}"
                        : $"Started: {result.Path}");

                context.ExitCode = ExitCodes.Success;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Error writing the progress page: {ex.Message}");
                context.ExitCode = ExitCodes.Error;
            }
        });
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best effort.
        }
    }
}

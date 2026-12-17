using System.CommandLine;
using Spectra.CLI.Infrastructure;
using Spectra.CLI.Options;

namespace Spectra.CLI.Commands.Config;

/// <summary>
/// Command to view or modify configuration.
/// </summary>
public sealed class ConfigCommand : Command
{
    public ConfigCommand() : base("config", "View or modify spectra configuration")
    {
        var keyArgument = new Argument<string?>(
            "key",
            () => null,
            "Configuration key (e.g., 'source.local_dir', 'tests.dir')");

        var valueArgument = new Argument<string?>(
            "value",
            () => null,
            "New value to set (if omitted, shows current value)");

        var rawOption = new Option<bool>(
            ["--raw", "-r"],
            "Show raw JSON output");

        AddArgument(keyArgument);
        AddArgument(valueArgument);
        AddOption(rawOption);

        this.SetHandler(async (context) =>
        {
            var key = context.ParseResult.GetValueForArgument(keyArgument);
            var value = context.ParseResult.GetValueForArgument(valueArgument);
            var showRaw = context.ParseResult.GetValueForOption(rawOption);
            var verbosity = context.ParseResult.GetValueForOption(GlobalOptions.VerbosityOption);

            var outputFormat = context.ParseResult.GetValueForOption(GlobalOptions.OutputFormatOption);

            var handler = new ConfigHandler(verbosity, outputFormat);
            context.ExitCode = await handler.ExecuteAsync(
                key,
                value,
                showRaw,
                context.GetCancellationToken());
        });

        // Automation directory subcommands
        var addAutoDirCmd = new Command("add-automation-dir", "Add an automation code directory for coverage analysis");
        var addPathArg = new Argument<string>("path", "Directory path to add");
        addAutoDirCmd.AddArgument(addPathArg);
        addAutoDirCmd.SetHandler(async (context) =>
        {
            var path = context.ParseResult.GetValueForArgument(addPathArg);
            var handler = new ConfigHandler();
            context.ExitCode = await handler.AddAutomationDirAsync(path, context.GetCancellationToken());
        });
        AddCommand(addAutoDirCmd);

        var removeAutoDirCmd = new Command("remove-automation-dir", "Remove an automation code directory");
        var removePathArg = new Argument<string>("path", "Directory path to remove");
        removeAutoDirCmd.AddArgument(removePathArg);
        removeAutoDirCmd.SetHandler(async (context) =>
        {
            var path = context.ParseResult.GetValueForArgument(removePathArg);
            var handler = new ConfigHandler();
            context.ExitCode = await handler.RemoveAutomationDirAsync(path, context.GetCancellationToken());
        });
        AddCommand(removeAutoDirCmd);

        var listAutoDirsCmd = new Command("list-automation-dirs", "List configured automation code directories");
        listAutoDirsCmd.SetHandler(async (context) =>
        {
            var handler = new ConfigHandler();
            context.ExitCode = await handler.ListAutomationDirsAsync(context.GetCancellationToken());
        });
        AddCommand(listAutoDirsCmd);

        // Spec 106: documentation folder subcommands (source.local_dirs).
        var addDocDirCmd = new Command("add-doc-dir", "Add a documentation folder (source.local_dirs)");
        var addDocPathArg = new Argument<string>("path", "Repo-relative folder to add");
        addDocDirCmd.AddArgument(addDocPathArg);
        addDocDirCmd.SetHandler(async (context) =>
        {
            var path = context.ParseResult.GetValueForArgument(addDocPathArg);
            var handler = new ConfigHandler();
            context.ExitCode = await handler.AddDocDirAsync(path, context.GetCancellationToken());
        });
        AddCommand(addDocDirCmd);

        var removeDocDirCmd = new Command("remove-doc-dir", "Remove a documentation folder (source.local_dirs)");
        var removeDocPathArg = new Argument<string>("path", "Folder to remove");
        removeDocDirCmd.AddArgument(removeDocPathArg);
        removeDocDirCmd.SetHandler(async (context) =>
        {
            var path = context.ParseResult.GetValueForArgument(removeDocPathArg);
            var handler = new ConfigHandler();
            context.ExitCode = await handler.RemoveDocDirAsync(path, context.GetCancellationToken());
        });
        AddCommand(removeDocDirCmd);

        var listDocDirsCmd = new Command("list-doc-dirs", "List the documentation folders and whether each exists");
        listDocDirsCmd.SetHandler(async (context) =>
        {
            var outputFormat = context.ParseResult.GetValueForOption(GlobalOptions.OutputFormatOption);
            var handler = new ConfigHandler(outputFormat: outputFormat);
            context.ExitCode = await handler.ListDocDirsAsync(context.GetCancellationToken());
        });
        AddCommand(listDocDirsCmd);
    }
}

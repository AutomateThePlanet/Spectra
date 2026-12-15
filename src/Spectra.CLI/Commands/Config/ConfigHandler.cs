using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Spectra.CLI.Infrastructure;
using Spectra.Core.Models.Config;

namespace Spectra.CLI.Commands.Config;

/// <summary>
/// Handles the config command execution.
/// </summary>
public sealed class ConfigHandler
{
    private readonly VerbosityLevel _verbosity;
    private readonly OutputFormat _outputFormat;

    public ConfigHandler(VerbosityLevel verbosity = VerbosityLevel.Normal, OutputFormat outputFormat = OutputFormat.Human)
    {
        _verbosity = verbosity;
        _outputFormat = outputFormat;
    }

    /// <summary>
    /// Executes the config command.
    /// </summary>
    public async Task<int> ExecuteAsync(
        string? key,
        string? value,
        bool showAll,
        CancellationToken ct = default)
    {
        try
        {
            var basePath = Directory.GetCurrentDirectory();
            var configPath = Path.Combine(basePath, "spectra.config.json");

            if (!File.Exists(configPath))
            {
                Console.Error.WriteLine("No spectra.config.json found. Run 'spectra init' first.");
                return ExitCodes.Error;
            }

            var configJson = await File.ReadAllTextAsync(configPath, ct);
            var jsonOptions = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                WriteIndented = true
            };

            // If value is provided, this is a set operation
            if (key is not null && value is not null)
            {
                return await SetConfigValueAsync(configPath, configJson, key, value, jsonOptions, ct);
            }

            // If key is provided without value, show that key
            if (key is not null)
            {
                return ShowConfigValue(configJson, key, jsonOptions);
            }

            // Show all config
            return ShowAllConfig(configJson, showAll, jsonOptions);
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("\nOperation cancelled.");
            return ExitCodes.Cancelled;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return ExitCodes.Error;
        }
    }

    private async Task<int> SetConfigValueAsync(
        string configPath,
        string configJson,
        string key,
        string value,
        JsonSerializerOptions options,
        CancellationToken ct)
    {
        try
        {
            var root = JsonNode.Parse(configJson, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true })?.AsObject()
                ?? new JsonObject();

            var keys = key.Split('.');
            if (!TryConvertValue(keys, value, root, out var typed, out var error))
            {
                Console.Error.WriteLine($"Cannot set {key}: {error}");
                return ExitCodes.Error;
            }

            var current = root;
            for (var i = 0; i < keys.Length - 1; i++)
            {
                if (current[keys[i]] is not JsonObject next)
                {
                    next = new JsonObject();
                    current[keys[i]] = next;
                }
                current = next;
            }
            current[keys[^1]] = typed;

            // The whole file must still load as a SPECTRA config; never leave it invalid.
            try
            {
                JsonSerializer.Deserialize<SpectraConfig>(root.ToJsonString(), options);
            }
            catch (JsonException ex)
            {
                Console.Error.WriteLine($"Cannot set {key} = {value}: the config would no longer be valid ({ex.Message}).");
                return ExitCodes.Error;
            }

            await File.WriteAllTextAsync(configPath, root.ToJsonString(options), ct);

            Console.WriteLine($"Set {key} = {value}");
            return ExitCodes.Success;
        }
        catch (JsonException ex)
        {
            Console.Error.WriteLine($"Invalid JSON: {ex.Message}");
            return ExitCodes.Error;
        }
    }

    /// <summary>
    /// Converts the command-line text to the JSON type the config model expects for <paramref name="keys"/>
    /// (numbers and booleans are written as numbers and booleans, never as strings).
    /// </summary>
    internal static bool TryConvertValue(string[] keys, string value, JsonObject root, out JsonNode? typed, out string error)
    {
        typed = null;
        error = "";

        var type = typeof(SpectraConfig);
        foreach (var k in keys)
        {
            var property = type.GetProperties().FirstOrDefault(p =>
                string.Equals(p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? p.Name, k, StringComparison.OrdinalIgnoreCase));
            if (property is null)
            {
                error = $"unknown config key '{k}'. Run 'spectra config --all' to see the keys in use.";
                return false;
            }
            type = property.PropertyType;
        }

        var target = Nullable.GetUnderlyingType(type) ?? type;
        var shown = string.Join('.', keys);

        if (target == typeof(string))
        {
            typed = JsonValue.Create(value);
            return true;
        }

        if (target == typeof(bool))
        {
            if (bool.TryParse(value, out var b))
            {
                typed = JsonValue.Create(b);
                return true;
            }
            error = $"{shown} is true or false, got '{value}'.";
            return false;
        }

        if (target == typeof(int) || target == typeof(long))
        {
            if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
                && (target == typeof(long) || n is >= int.MinValue and <= int.MaxValue))
            {
                typed = JsonValue.Create(n);
                return true;
            }
            error = $"{shown} is a whole number, got '{value}'.";
            return false;
        }

        if (target == typeof(double) || target == typeof(float) || target == typeof(decimal))
        {
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d))
            {
                typed = JsonValue.Create(d);
                return true;
            }
            error = $"{shown} is a number, got '{value}'.";
            return false;
        }

        if (target.IsEnum)
        {
            var name = Enum.GetNames(target).FirstOrDefault(e => string.Equals(e, value, StringComparison.OrdinalIgnoreCase));
            if (name is not null)
            {
                typed = JsonValue.Create(value);
                return true;
            }
            error = $"{shown} is one of {string.Join(", ", Enum.GetNames(target))}, got '{value}'.";
            return false;
        }

        if (target != typeof(string) && target.IsGenericType
            && target.GetGenericArguments() is [var item] && item == typeof(string)
            && typeof(System.Collections.IEnumerable).IsAssignableFrom(target))
        {
            var array = new JsonArray();
            foreach (var part in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                array.Add(part);
            }
            typed = array;
            return true;
        }

        error = $"{shown} is a section, not a single value; set one of its keys (for example {shown}.<key>).";
        return false;
    }

    private int ShowConfigValue(string configJson, string key, JsonSerializerOptions options)
    {
        try
        {
            using var doc = JsonDocument.Parse(configJson);
            var element = doc.RootElement;

            // Navigate nested keys
            var keys = key.Split('.');
            foreach (var k in keys)
            {
                if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(k, out var prop))
                {
                    Console.Error.WriteLine($"Key not found: {key}");
                    return ExitCodes.Error;
                }
                element = prop;
            }

            var value = element.ValueKind switch
            {
                JsonValueKind.String => element.GetString(),
                JsonValueKind.Number => element.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Null => "null",
                _ => element.GetRawText()
            };

            Console.WriteLine($"{key} = {value}");
            return ExitCodes.Success;
        }
        catch (JsonException ex)
        {
            Console.Error.WriteLine($"Error parsing config: {ex.Message}");
            return ExitCodes.Error;
        }
    }

    private int ShowAllConfig(string configJson, bool showRaw, JsonSerializerOptions options)
    {
        if (showRaw)
        {
            Console.WriteLine(configJson);
            return ExitCodes.Success;
        }

        try
        {
            var config = JsonSerializer.Deserialize<SpectraConfig>(configJson, options);
            if (config is null)
            {
                Console.Error.WriteLine("Invalid config file.");
                return ExitCodes.Error;
            }

            Console.WriteLine("SPECTRA Configuration");
            Console.WriteLine(new string('-', 40));

            Console.WriteLine();
            Console.WriteLine("Source:");
            Console.WriteLine($"  Mode:      {config.Source?.Mode ?? "local"}");
            Console.WriteLine($"  Directory: {config.Source?.LocalDir ?? "docs/"}");
            Console.WriteLine($"  Patterns:  {string.Join(", ", config.Source?.IncludePatterns ?? ["**/*.md"])}");

            Console.WriteLine();
            Console.WriteLine("Tests:");
            Console.WriteLine($"  Directory: {config.Tests?.Dir ?? "test-cases/"}");
            Console.WriteLine($"  ID Prefix: {config.Tests?.IdPrefix ?? "TC"}");
            Console.WriteLine($"  ID Start:  {config.Tests?.IdStart ?? 100}");

            // Spec 069: no AI provider/critic section — inference is the user's Claude Code session.
            Console.WriteLine();
            Console.WriteLine("Generation:");
            Console.WriteLine($"  Default count:   {config.Generation?.DefaultCount ?? 15}");
            Console.WriteLine($"  Require review:  {config.Generation?.RequireReview ?? true}");
            Console.WriteLine($"  Dup threshold:   {config.Generation?.DuplicateThreshold ?? 0.6}");
            Console.WriteLine($"  Cov threshold:   {config.Generation?.CoverageThresholdChoice().Value ?? 0.6}");

            Console.WriteLine();
            Console.WriteLine("Validation:");
            Console.WriteLine($"  Required fields: {string.Join(", ", config.Validation?.RequiredFields ?? ["id", "priority"])}");
            Console.WriteLine($"  ID pattern:      {config.Validation?.IdPattern ?? @"^TC-\d{3,}$"}");
            Console.WriteLine($"  Max steps:       {config.Validation?.MaxSteps ?? 20}");

            return ExitCodes.Success;
        }
        catch (JsonException ex)
        {
            Console.Error.WriteLine($"Error parsing config: {ex.Message}");
            return ExitCodes.Error;
        }
    }

    /// <summary>
    /// Adds an automation directory to coverage.automation_dirs.
    /// </summary>
    public async Task<int> AddAutomationDirAsync(string path, CancellationToken ct = default)
    {
        var configPath = Path.Combine(Directory.GetCurrentDirectory(), "spectra.config.json");
        if (!File.Exists(configPath))
        {
            Console.Error.WriteLine("No spectra.config.json found. Run 'spectra init' first.");
            return ExitCodes.Error;
        }

        var json = await File.ReadAllTextAsync(configPath, ct);
        var root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true });
        if (root is null)
        {
            Console.Error.WriteLine("Invalid spectra.config.json");
            return ExitCodes.Error;
        }

        // Ensure coverage.automation_dirs exists
        root["coverage"] ??= new JsonObject();
        var coverage = root["coverage"]!.AsObject();
        coverage["automation_dirs"] ??= new JsonArray("tests", "test", "spec", "specs", "e2e");
        var dirs = coverage["automation_dirs"]!.AsArray();

        // Check for duplicate
        var existing = dirs.Select(d => d?.GetValue<string>()).Where(d => d is not null).ToList();
        if (existing.Contains(path))
        {
            Console.WriteLine($"'{path}' is already configured as an automation directory");
            return ExitCodes.Success;
        }

        dirs.Add(path);

        var options = new JsonSerializerOptions { WriteIndented = true };
        await File.WriteAllTextAsync(configPath, root.ToJsonString(options), ct);

        Console.WriteLine($"Added '{path}' to automation directories");
        return ExitCodes.Success;
    }

    /// <summary>
    /// Removes an automation directory from coverage.automation_dirs.
    /// </summary>
    public async Task<int> RemoveAutomationDirAsync(string path, CancellationToken ct = default)
    {
        var configPath = Path.Combine(Directory.GetCurrentDirectory(), "spectra.config.json");
        if (!File.Exists(configPath))
        {
            Console.Error.WriteLine("No spectra.config.json found. Run 'spectra init' first.");
            return ExitCodes.Error;
        }

        var json = await File.ReadAllTextAsync(configPath, ct);
        var root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true });
        if (root is null)
        {
            Console.Error.WriteLine("Invalid spectra.config.json");
            return ExitCodes.Error;
        }

        var dirs = root["coverage"]?["automation_dirs"]?.AsArray();
        if (dirs is null)
        {
            Console.WriteLine($"Warning: '{path}' was not found in automation directories");
            return ExitCodes.Success;
        }

        var index = -1;
        for (var i = 0; i < dirs.Count; i++)
        {
            if (dirs[i]?.GetValue<string>() == path)
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            Console.WriteLine($"Warning: '{path}' was not found in automation directories");
            return ExitCodes.Success;
        }

        dirs.RemoveAt(index);

        var options = new JsonSerializerOptions { WriteIndented = true };
        await File.WriteAllTextAsync(configPath, root.ToJsonString(options), ct);

        Console.WriteLine($"Removed '{path}' from automation directories");
        return ExitCodes.Success;
    }

    /// <summary>
    /// Lists all configured automation directories with existence status.
    /// </summary>
    public async Task<int> ListAutomationDirsAsync(CancellationToken ct = default)
    {
        var basePath = Directory.GetCurrentDirectory();
        var configPath = Path.Combine(basePath, "spectra.config.json");
        if (!File.Exists(configPath))
        {
            Console.Error.WriteLine("No spectra.config.json found. Run 'spectra init' first.");
            return ExitCodes.Error;
        }

        var json = await File.ReadAllTextAsync(configPath, ct);
        var config = JsonSerializer.Deserialize<SpectraConfig>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        var dirs = config?.Coverage.AutomationDirs ?? [];

        if (dirs.Count == 0)
        {
            Console.WriteLine("No automation directories configured.");
            return ExitCodes.Success;
        }

        Console.WriteLine("Automation directories:");
        foreach (var dir in dirs)
        {
            var fullPath = Path.IsPathRooted(dir)
                ? dir
                : Path.GetFullPath(Path.Combine(basePath, dir));
            var exists = Directory.Exists(fullPath);
            var status = exists ? "[exists] " : "[missing]";
            Console.WriteLine($"  {status} {dir}");
        }

        return ExitCodes.Success;
    }
}

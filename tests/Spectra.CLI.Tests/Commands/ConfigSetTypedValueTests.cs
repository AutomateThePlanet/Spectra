using System.Text.Json;
using System.Text.Json.Nodes;
using Spectra.CLI.Commands.Config;

namespace Spectra.CLI.Tests.Commands;

[Collection("WorkingDirectory")]
public class ConfigSetTypedValueTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"spectra-config-set-{Guid.NewGuid():N}");
    private readonly string _originalDir = Directory.GetCurrentDirectory();

    public ConfigSetTypedValueTests()
    {
        Directory.CreateDirectory(_tempDir);
        Directory.SetCurrentDirectory(_tempDir);
        File.WriteAllText("spectra.config.json", """
            {
              "source": { "local_dir": "docs/" },
              "tests": { "dir": "test-cases/" },
              "ai": { "providers": [] },
              "generation": { "default_count": 15 }
            }
            """);
    }

    public void Dispose()
    {
        Directory.SetCurrentDirectory(_originalDir);
        Directory.Delete(_tempDir, recursive: true);
    }

    private static JsonNode Config() => JsonNode.Parse(File.ReadAllText("spectra.config.json"))!;

    private static async Task<int> Set(string key, string value)
    {
        var originalErr = Console.Error;
        Console.SetError(TextWriter.Null);
        try
        {
            return await new ConfigHandler().ExecuteAsync(key, value, showAll: false);
        }
        finally
        {
            Console.SetError(originalErr);
        }
    }

    [Fact]
    public async Task Integer_IsWrittenAsANumber()
    {
        Assert.Equal(0, await Set("generation.batch_size", "2"));

        var node = Config()["generation"]!["batch_size"]!;
        Assert.Equal(JsonValueKind.Number, node.GetValueKind());
        Assert.Equal(2, node.GetValue<int>());
    }

    [Fact]
    public async Task Boolean_IsWrittenAsABoolean()
    {
        Assert.Equal(0, await Set("generation.require_review", "false"));

        Assert.Equal(JsonValueKind.False, Config()["generation"]!["require_review"]!.GetValueKind());
    }

    [Fact]
    public async Task Decimal_IsWrittenAsANumber_InvariantCulture()
    {
        Assert.Equal(0, await Set("generation.duplicate_threshold", "0.75"));

        Assert.Equal(0.75, Config()["generation"]!["duplicate_threshold"]!.GetValue<double>());
    }

    [Fact]
    public async Task String_StaysAString_AndOtherKeysAreKept()
    {
        Assert.Equal(0, await Set("tests.dir", "cases/"));

        var config = Config();
        Assert.Equal("cases/", config["tests"]!["dir"]!.GetValue<string>());
        Assert.Equal(15, config["generation"]!["default_count"]!.GetValue<int>());
    }

    [Fact]
    public async Task ConfigStaysLoadable_AfterANumericSet()
    {
        Assert.Equal(0, await Set("generation.batch_size", "2"));

        var loaded = JsonSerializer.Deserialize<Spectra.Core.Models.Config.SpectraConfig>(
            File.ReadAllText("spectra.config.json"), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.Equal(2, loaded!.Generation.BatchSize);
    }

    [Theory]
    [InlineData("generation.batch_size", "two")]
    [InlineData("generation.batch_size", "2.5")]
    [InlineData("generation.require_review", "maybe")]
    [InlineData("generation.duplicate_threshold", "high")]
    [InlineData("generation", "x")]
    [InlineData("generation.no_such_key", "1")]
    public async Task ValueThatDoesNotFit_IsRefused_AndTheFileIsUntouched(string key, string value)
    {
        var before = File.ReadAllText("spectra.config.json");

        Assert.NotEqual(0, await Set(key, value));

        Assert.Equal(before, File.ReadAllText("spectra.config.json"));
    }
}

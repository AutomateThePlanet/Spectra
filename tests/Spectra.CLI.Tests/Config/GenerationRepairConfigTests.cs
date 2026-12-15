using System.Text.Json.Nodes;
using Spectra.CLI.Tests.TestFixtures;
using static Spectra.CLI.Tests.TestFixtures.GenerationPlanWorkspace;

namespace Spectra.CLI.Tests.Config;

/// <summary>
/// Spec 105 (083 rule): <c>generation.critic_parallelism</c> (default 4, 1–16) and <c>generation.repair</c>
/// (auto | ask | off, default auto) are optional, checked against the real init template, <c>CONFIG_INVALID</c> otherwise.
/// </summary>
[Collection(CriteriaCommandsCollection.Name)]
public sealed class GenerationRepairConfigTests : IDisposable
{
    private readonly BaselineTestWorkspace _ws = new(writeConfig: false);

    public GenerationRepairConfigTests() => SetUpAsync(_ws, criteria: false).GetAwaiter().GetResult();

    public void Dispose() => _ws.Dispose();

    private static string OneBehaviour => AnalysisJson(("Quota refused", "docs/storage.md#upload-quota"));

    private void EditGeneration(Action<JsonObject> edit)
    {
        var path = _ws.PathOf("spectra.config.json");
        var config = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        edit(config["generation"]!.AsObject());
        File.WriteAllText(path, config.ToJsonString());
    }

    private async Task<string> CriticParallelismFromIngestAsync()
    {
        var payload = _ws.GeneratedPayload(("TC-901", ["docs/storage.md#upload-quota"], []));
        var (exit, output, error) = await _ws.RunAsync("ai", "ingest-tests", "storage", "--from", payload, "--output-format", "json");
        Assert.True(exit == 0, error);
        return BaselineTestWorkspace.Json(output.Trim().Split('\n').Last()).GetProperty("critic_parallelism").GetInt32().ToString();
    }

    [Fact]
    public async Task TheRealInitTemplate_GivesTheDefaults_WithoutAWarning()
    {
        var (exit, _, error) = await _ws.IngestAnalysisAsync(OneBehaviour);

        Assert.True(exit == 0, error);
        Assert.DoesNotContain("Warning:", error);
        Assert.Equal("4", await CriticParallelismFromIngestAsync());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(16)]
    public async Task CriticParallelism_RangeEnds_AreAccepted_AndReachTheGenerator(int value)
    {
        EditGeneration(g => g["critic_parallelism"] = value);

        var (exit, _, error) = await _ws.IngestAnalysisAsync(OneBehaviour);

        Assert.True(exit == 0, error);
        Assert.Equal(value.ToString(), await CriticParallelismFromIngestAsync());
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("17", true)]
    [InlineData("\"many\"", false)]
    public async Task CriticParallelism_OutsideTheRange_IsConfigInvalid(string value, bool namesTheRange)
    {
        EditGeneration(g => g["critic_parallelism"] = JsonNode.Parse(value));

        var (exit, _, error) = await _ws.IngestAnalysisAsync(OneBehaviour);

        Assert.Equal(1, exit);
        var failure = BaselineTestWorkspace.Json(error.Trim().Split('\n').Last());
        Assert.Equal("CONFIG_INVALID", failure.GetProperty("error_code").GetString());
        if (namesTheRange)
        {
            Assert.Contains("generation.critic_parallelism must be an integer from 1 to 16", failure.GetProperty("errors")[0].GetString());
        }
    }

    [Theory]
    [InlineData("auto")]
    [InlineData("ask")]
    [InlineData("off")]
    [InlineData("OFF")]
    public async Task Repair_KnownModes_AreAccepted(string mode)
    {
        EditGeneration(g => g["repair"] = mode);

        var (exit, _, error) = await _ws.IngestAnalysisAsync(OneBehaviour);

        Assert.True(exit == 0, error);
    }

    [Theory]
    [InlineData("\"sometimes\"")]
    [InlineData("\"\"")]
    public async Task Repair_UnknownMode_IsConfigInvalid(string value)
    {
        EditGeneration(g => g["repair"] = JsonNode.Parse(value));

        var (exit, _, error) = await _ws.IngestAnalysisAsync(OneBehaviour);

        Assert.Equal(1, exit);
        var failure = BaselineTestWorkspace.Json(error.Trim().Split('\n').Last());
        Assert.Equal("CONFIG_INVALID", failure.GetProperty("error_code").GetString());
        Assert.Contains("generation.repair must be one of: auto, ask, off", failure.GetProperty("errors")[0].GetString());
    }
}

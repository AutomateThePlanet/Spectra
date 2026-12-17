using System.Text.Json;
using System.Text.Json.Nodes;
using Spectra.CLI.Tests.Commands;
using Spectra.Core.Config;
using Spectra.Core.Source;

namespace Spectra.CLI.Tests.Commands.Config;

/// <summary>
/// Spec 106 (FR-003, FR-004): <c>source.local_dirs</c> checked against the embedded init template (the 083 rule): the
/// template loads with no warning and no <c>local_dirs</c>; a non-empty list wins over <c>local_dir</c>, with a warning
/// only when the file writes a <c>local_dir</c> that isn't one of the listed folders.
/// </summary>
public sealed class LocalDirsConfigRuleTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"spectra-106-config-{Guid.NewGuid():N}");

    public LocalDirsConfigRuleTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private async Task<ConfigLoadResult> LoadAsync(Action<JsonObject>? changeSource)
    {
        var root = JsonNode.Parse(ConfigRuleMatrixTests.InitTemplate(), documentOptions: new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        })!.AsObject();
        changeSource?.Invoke(root["source"]!.AsObject());
        await File.WriteAllTextAsync(Path.Combine(_root, "spectra.config.json"), root.ToJsonString());
        return await ConfigLoader.LoadForReadAsync(_root);
    }

    private static JsonArray List(params string[] entries) => new(entries.Select(e => (JsonNode)JsonValue.Create(e)!).ToArray());

    [Fact]
    public async Task InitTemplate_HasNoLocalDirs_AndLoadsWithoutWarnings()
    {
        Assert.DoesNotContain("local_dirs", ConfigRuleMatrixTests.InitTemplate(), StringComparison.Ordinal);
        var result = await LoadAsync(null);
        Assert.True(result.IsSuccess);
        Assert.Empty(result.Warnings);
        Assert.Null(result.Config!.Source.LocalDirs);
        Assert.False(DocRootSet.Create(_root, result.Config.Source).UsesList);
    }

    [Fact]
    public async Task ListWithoutTheTemplatesLocalDir_Warns_AndTheListWins()
    {
        var result = await LoadAsync(s => s["local_dirs"] = List("product/specs/", "guides"));
        var warning = Assert.Single(result.Warnings);
        Assert.Equal("source.local_dir ('docs/') is ignored because source.local_dirs is set", warning);
        var roots = DocRootSet.Create(_root, result.Config!.Source);
        Assert.Equal(["product/specs/", "guides/"], roots.Roots.Select(r => r.RelativePrefix));
    }

    [Theory]
    [InlineData("docs/")]
    [InlineData("docs")]
    [InlineData("./docs")]
    [InlineData("docs\\")]
    public async Task ListIncludingLocalDir_InAnySpelling_DoesNotWarn(string spelling)
    {
        var result = await LoadAsync(s => s["local_dirs"] = List("product/specs/", spelling));
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task EmptyList_IsAbsent_NoWarning()
    {
        var result = await LoadAsync(s => s["local_dirs"] = new JsonArray());
        Assert.Empty(result.Warnings);
        Assert.False(DocRootSet.Create(_root, result.Config!.Source).UsesList);
    }

    [Fact]
    public async Task ListWithoutAnyLocalDirKey_DoesNotWarn()
    {
        var result = await LoadAsync(s =>
        {
            s.Remove("local_dir");
            s["local_dirs"] = List("product/specs/");
        });
        Assert.Empty(result.Warnings);
    }
}

using System.Text.Json.Nodes;
using Spectra.CLI.Tests.TestFixtures;
using Spectra.Core.Config;

namespace Spectra.CLI.Tests.Commands;

/// <summary>
/// Spec 106 (US3, FR-020, FR-021): <c>spectra config add-doc-dir</c> / <c>remove-doc-dir</c> / <c>list-doc-dirs</c>
/// and the <c>spectra config</c> "Directory" lines, on a workspace written from the init template.
/// </summary>
[Collection(CriteriaCommandsCollection.Name)]
public sealed class ConfigDocDirTests : IDisposable
{
    private readonly BaselineTestWorkspace _ws = new(writeConfig: false);

    public ConfigDocDirTests()
    {
        File.WriteAllText(_ws.PathOf("spectra.config.json"), ConfigRuleMatrixTests.InitTemplate());
        Directory.CreateDirectory(_ws.PathOf("docs"));
        Directory.CreateDirectory(_ws.PathOf("product/specs"));
    }

    public void Dispose() => _ws.Dispose();

    private JsonObject Source() =>
        JsonNode.Parse(File.ReadAllText(_ws.PathOf("spectra.config.json")), documentOptions: new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip })!
            ["source"]!.AsObject();

    private string[] LocalDirs() =>
        (Source()["local_dirs"] as JsonArray)?.Select(n => n!.GetValue<string>()).ToArray() ?? [];

    [Fact]
    public async Task FirstAdd_WritesLocalDirThenTheNewFolder_AndChangesNothingElse()
    {
        var before = Source().DeepClone().AsObject();

        var (exit, output, _) = await _ws.RunAsync("config", "add-doc-dir", "product/specs/");

        Assert.Equal(0, exit);
        Assert.Contains("Added 'product/specs/' to documentation folders", output, StringComparison.Ordinal);
        Assert.Equal(["docs/", "product/specs/"], LocalDirs());
        var after = Source();
        after.Remove("local_dirs");
        Assert.True(JsonNode.DeepEquals(before, after), "only source.local_dirs may change");
    }

    [Fact]
    public async Task SecondAdd_Appends()
    {
        await _ws.RunAsync("config", "add-doc-dir", "product/specs/");
        Directory.CreateDirectory(_ws.PathOf("team"));

        var (exit, _, _) = await _ws.RunAsync("config", "add-doc-dir", "team");

        Assert.Equal(0, exit);
        Assert.Equal(["docs/", "product/specs/", "team"], LocalDirs());
    }

    [Theory]
    [InlineData("docs")]
    [InlineData("./docs/")]
    [InlineData("docs\\")]
    public async Task Duplicate_AfterNormalisation_IsNotWritten(string spelling)
    {
        var (exit, output, _) = await _ws.RunAsync("config", "add-doc-dir", spelling);

        Assert.Equal(0, exit);
        Assert.Contains($"'{spelling}' is already a documentation folder", output, StringComparison.Ordinal);
        Assert.Empty(LocalDirs());
    }

    [Fact]
    public async Task MissingFolder_IsAdded_WithAWarning()
    {
        var (exit, output, _) = await _ws.RunAsync("config", "add-doc-dir", "later/");

        Assert.Equal(0, exit);
        Assert.Contains("Warning: 'later/' does not exist yet", output, StringComparison.Ordinal);
        Assert.Equal(["docs/", "later/"], LocalDirs());
    }

    [Fact]
    public async Task RemoveOneOfTwo_KeepsLocalDir()
    {
        await _ws.RunAsync("config", "add-doc-dir", "product/specs/");

        var (exit, output, _) = await _ws.RunAsync("config", "remove-doc-dir", "product/specs");

        Assert.Equal(0, exit);
        Assert.Contains("Removed 'product/specs' from documentation folders", output, StringComparison.Ordinal);
        Assert.Equal(["docs/"], LocalDirs());
        Assert.Equal("docs/", Source()["local_dir"]!.GetValue<string>());
    }

    [Fact]
    public async Task RemovingTheFolderLocalDirNames_MovesLocalDirToTheNewFirstEntry_WithNoIgnoredWarning()
    {
        await _ws.RunAsync("config", "add-doc-dir", "product/specs/");

        var (exit, _, _) = await _ws.RunAsync("config", "remove-doc-dir", "./docs");

        Assert.Equal(0, exit);
        Assert.Equal(["product/specs/"], LocalDirs());
        Assert.Equal("product/specs/", Source()["local_dir"]!.GetValue<string>());
        var loaded = await ConfigLoader.LoadForReadAsync(_ws.Root);
        Assert.DoesNotContain(loaded.Warnings, w => w.Contains("is ignored", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RemovingTheLastFolder_IsRefused()
    {
        var (exit, _, error) = await _ws.RunAsync("config", "remove-doc-dir", "docs/");

        Assert.Equal(1, exit);
        Assert.Contains("cannot remove the last documentation folder", error, StringComparison.Ordinal);
        Assert.Empty(LocalDirs());
    }

    [Fact]
    public async Task RemovingAnUnknownFolder_Warns()
    {
        var (exit, output, _) = await _ws.RunAsync("config", "remove-doc-dir", "nope/");

        Assert.Equal(0, exit);
        Assert.Contains("Warning: 'nope/' is not a documentation folder", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_HumanAndJson()
    {
        var (_, single, _) = await _ws.RunAsync("config", "list-doc-dirs", "--output-format", "json");
        var singleJson = BaselineTestWorkspace.Json(single);
        Assert.Equal("local_dir", singleJson.GetProperty("source").GetString());
        Assert.Equal("docs/", singleJson.GetProperty("doc_dirs")[0].GetProperty("path").GetString());

        await _ws.RunAsync("config", "add-doc-dir", "missing/");
        var (exit, json, _) = await _ws.RunAsync("config", "list-doc-dirs", "--output-format", "json");
        Assert.Equal(0, exit);
        var doc = BaselineTestWorkspace.Json(json);
        Assert.Equal("local_dirs", doc.GetProperty("source").GetString());
        Assert.Equal(
            [("docs/", true), ("missing/", false)],
            doc.GetProperty("doc_dirs").EnumerateArray().Select(e => (e.GetProperty("path").GetString(), e.GetProperty("exists").GetBoolean())));

        var (_, human, _) = await _ws.RunAsync("config", "list-doc-dirs");
        Assert.Contains("✓ docs/", human, StringComparison.Ordinal);
        Assert.Contains("✗ missing/", human, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ShowAll_OneDirectoryLinePerFolder_OnlyWithTheList()
    {
        var (_, before, _) = await _ws.RunAsync("config");
        Assert.Contains("  Directory: docs/" + Environment.NewLine + "  Patterns:", before, StringComparison.Ordinal);

        await _ws.RunAsync("config", "add-doc-dir", "missing/");
        var (_, after, _) = await _ws.RunAsync("config");
        Assert.Contains("  Directory: docs/" + Environment.NewLine + "  Directory: missing/ (missing)", after, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoConfig_ExitsOne()
    {
        File.Delete(_ws.PathOf("spectra.config.json"));
        foreach (var args in new[] { new[] { "config", "add-doc-dir", "x" }, ["config", "remove-doc-dir", "x"], ["config", "list-doc-dirs"] })
        {
            var (exit, _, error) = await _ws.RunAsync(args);
            Assert.Equal(1, exit);
            Assert.Contains("No spectra.config.json found", error, StringComparison.Ordinal);
        }
    }
}

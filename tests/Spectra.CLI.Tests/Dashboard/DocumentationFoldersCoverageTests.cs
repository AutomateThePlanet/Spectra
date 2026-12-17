using System.Text.Json;
using System.Text.Json.Nodes;
using Spectra.CLI.Dashboard;
using Spectra.Core.Models.Config;

namespace Spectra.CLI.Tests.Dashboard;

/// <summary>
/// Spec 106 (FR-023a): the dashboard's documentation coverage reads the configured documentation folders, not a
/// hard-coded <c>docs/</c>.
/// </summary>
public sealed class DocumentationFoldersCoverageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"spectra-106-dashboard-{Guid.NewGuid():N}");

    public DocumentationFoldersCoverageTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string relative, string text = "# Doc\n")
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void Config(Action<JsonObject> source)
    {
        var root = JsonNode.Parse(JsonSerializer.Serialize(SpectraConfig.Default))!.AsObject();
        source(root["source"]!.AsObject());
        File.WriteAllText(Path.Combine(_root, "spectra.config.json"), root.ToJsonString());
    }

    private async Task<List<string>> DocsAsync()
    {
        var data = await new DataCollector(_root).CollectAsync();
        return data.CoverageSummary!.Documentation.Details!.Select(d => d.Doc).ToList();
    }

    [Fact]
    public async Task SingleFolderOtherThanDocs_IsRead()
    {
        Config(s => s["local_dir"] = "documentation/");
        Write("documentation/a.md");
        Write("docs/not-docs.md");

        Assert.Equal(["documentation/a.md"], await DocsAsync());
    }

    [Fact]
    public async Task TwoFolders_AreBothRead_NestedFilesOnce()
    {
        Config(s => s["local_dirs"] = new JsonArray("docs/", "product/", "product/specs/"));
        Write("docs/a.md");
        Write("product/specs/b.md");
        Write("docs/_index/_manifest.md");

        Assert.Equal(["docs/a.md", "product/specs/b.md"], await DocsAsync());
    }

    [Fact]
    public async Task DefaultWorkspace_ReadsDocs_AsBefore()
    {
        Config(_ => { });
        Write("docs/a.md");
        Write("docs/sub/b.md");
        Write("docs/CHANGELOG.md");

        Assert.Equal(["docs/a.md", "docs/sub/b.md"], await DocsAsync());
    }
}

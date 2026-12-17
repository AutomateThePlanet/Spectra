using System.Text.Json;
using System.Text.Json.Nodes;
using Spectra.CLI.Tests.TestFixtures;
using Spectra.Core.Index;

namespace Spectra.CLI.Tests.Commands.Docs;

/// <summary>
/// Spec 106 (US4, FR-019): missing, duplicate and nested documentation folders are reported once per run and never
/// fail a command; a single-folder workspace prints nothing new. Human mode prints the same list through the progress
/// reporter, whose console is bound at process start and can't be captured in-process (checked by hand).
/// </summary>
[Collection(CriteriaCommandsCollection.Name)]
public sealed class MultiRootReportingTests : IDisposable
{
    private const string Missing = "documentation folder 'nope/' does not exist; skipped";
    private readonly BaselineTestWorkspace _ws = new();

    public void Dispose() => _ws.Dispose();

    private void EditSource(Action<JsonObject> edit)
    {
        var path = _ws.PathOf("spectra.config.json");
        var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        edit(root["source"]!.AsObject());
        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private void SetRoots(params string[] roots) =>
        EditSource(s => s["local_dirs"] = new JsonArray(roots.Select(r => (JsonNode)JsonValue.Create(r)!).ToArray()));

    [Fact]
    public async Task MissingDuplicateAndNested_OneMessageEach_NestedDocsOnce_Exit0()
    {
        _ws.WriteDoc("product/specs/auth/login.md", "# Login\n\nText.\n");
        _ws.WriteDoc("product/guide.md", "# Guide\n\nText.\n");
        SetRoots("product/", "nope/", "product/specs/", "./product");

        var (exit, stdout, stderr) = await _ws.RunAsync("docs", "index", "--output-format", "json");

        Assert.True(exit == 0, stderr);
        var json = BaselineTestWorkspace.Json(stdout); // stdout is one JSON document
        var warnings = json.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()).ToList();
        Assert.Equal(1, warnings.Count(w => w == Missing));
        Assert.Equal(1, warnings.Count(w => w == "documentation folder './product' is listed more than once"));
        Assert.Equal(2, json.GetProperty("documents_indexed").GetInt32());
    }

    [Fact]
    public async Task NoListedFolderExists_IndexesNothing_LikeAMissingLocalDir()
    {
        SetRoots("nope/", "gone/");
        var (listedExit, listedOut, _) = await _ws.RunAsync("docs", "index", "--output-format", "json");

        Assert.Equal(0, listedExit);
        Assert.Equal(0, BaselineTestWorkspace.Json(listedOut).GetProperty("documents_indexed").GetInt32());
        var manifest = await new DocIndexManifestReader().ReadAsync(_ws.PathOf("docs/_index/_manifest.yaml"));
        Assert.Empty(manifest!.Groups);
    }

    [Fact]
    public async Task SingleRoot_WithAMissingLocalDir_PrintsNoNewWarning()
    {
        EditSource(s => s["local_dir"] = "nope/");

        var (exit, stdout, stderr) = await _ws.RunAsync("docs", "index", "--output-format", "json");

        Assert.Equal(0, exit);
        Assert.False(BaselineTestWorkspace.Json(stdout).TryGetProperty("warnings", out _));
        Assert.DoesNotContain("does not exist", stderr, StringComparison.Ordinal);
    }
}

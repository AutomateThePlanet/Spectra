using System.Text.Json;
using System.Text.Json.Nodes;
using Spectra.CLI.Tests.TestFixtures;
using Spectra.Core.Index;
using Spectra.Core.Models.Index;

namespace Spectra.CLI.Tests.Commands.Docs;

/// <summary>
/// Spec 106 (US1, FR-009, SC-003): suite IDs stay stable across adding, reordering and removing documentation roots,
/// <c>--force</c> rebuilds and pinning, driven through the real <c>spectra docs index</c>.
/// </summary>
[Collection(CriteriaCommandsCollection.Name)]
public sealed class DocsIndexMultiRootTests : IDisposable
{
    private const string ClashNote =
        "suite 'auth' also found in product/specs/; its documents are in suite specs-auth (auth stays with docs/)";

    private const string KeptNote =
        "suite specs-auth keeps its name; 'auth' no longer has documents. Pin with group_overrides to rename it";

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

    private async Task<(DocIndexManifest Manifest, string[] Warnings)> IndexAsync(params string[] extra)
    {
        var json = await _ws.RunJsonAsync(["docs", "index", .. extra]);
        var warnings = json.TryGetProperty("warnings", out var w)
            ? w.EnumerateArray().Select(e => e.GetString()!).ToArray()
            : [];
        var manifest = await new DocIndexManifestReader().ReadAsync(_ws.PathOf("docs/_index/_manifest.yaml"));
        return (manifest!, warnings);
    }

    private static DocSuiteEntry? Group(DocIndexManifest m, string id) => m.Groups.SingleOrDefault(g => g.Id == id);

    private string[] GroupDocs(string id) =>
        File.ReadAllLines(_ws.PathOf($"docs/_index/groups/{id}.index.md"))
            .Where(l => l.StartsWith("### ", StringComparison.Ordinal))
            .Select(l => l[4..].Trim())
            .ToArray();

    [Fact]
    public async Task SuiteIds_StayStable_AcrossAddForceReorderRemoveAndPin()
    {
        _ws.WriteDoc("docs/auth/login.md", "# Login\n\n## Sign in\n\nUsers sign in with email.\n");
        var (m0, w0) = await IndexAsync();
        Assert.Equal("docs/auth/login.md", Assert.Single(GroupDocs("auth")));
        Assert.Null(Group(m0, "auth")!.PrefixOf);
        Assert.Empty(w0);

        // Add a second root with its own auth/: auth stays, the new root gets specs-auth (marked), one note.
        _ws.WriteDoc("product/specs/auth/tokens.md", "# Tokens\n\n## Expiry\n\nTokens MUST expire.\n");
        SetRoots("docs/", "product/specs/");
        var (m1, w1) = await IndexAsync();
        Assert.Equal(["docs/auth/login.md"], GroupDocs("auth"));
        Assert.Equal(["product/specs/auth/tokens.md"], GroupDocs("specs-auth"));
        Assert.Equal("auth", Group(m1, "specs-auth")!.PrefixOf);
        Assert.Null(Group(m1, "auth")!.PrefixOf);
        Assert.Equal([ClashNote], w1);
        Assert.Contains("prefix_of: auth", File.ReadAllText(_ws.PathOf("docs/_index/_manifest.yaml")), StringComparison.Ordinal);

        // No change: same IDs, no notes.
        var (m2, w2) = await IndexAsync();
        Assert.Equal(m1.Groups.Select(g => g.Id), m2.Groups.Select(g => g.Id));
        Assert.Empty(w2);

        // --force: same IDs, no notes.
        var (m3, w3) = await IndexAsync("--force");
        Assert.Equal(m1.Groups.Select(g => g.Id), m3.Groups.Select(g => g.Id));
        Assert.Equal("auth", Group(m3, "specs-auth")!.PrefixOf);
        Assert.Empty(w3);

        // Reorder: same IDs, no notes.
        SetRoots("product/specs/", "docs/");
        var (m4, w4) = await IndexAsync();
        Assert.Equal(["docs/auth/login.md"], GroupDocs("auth"));
        Assert.Equal(["product/specs/auth/tokens.md"], GroupDocs("specs-auth"));
        Assert.Empty(w4);

        // Remove docs/ (as remove-doc-dir would): specs-auth keeps its name, auth leaves the manifest, one note.
        SetRoots("product/specs/");
        EditSource(s => s["local_dir"] = "product/specs/");
        var (m5, w5) = await IndexAsync();
        Assert.Null(Group(m5, "auth"));
        Assert.Equal("auth", Group(m5, "specs-auth")!.PrefixOf);
        Assert.Equal([KeptNote], w5);
        var (_, w5b) = await IndexAsync();
        Assert.Empty(w5b);

        // Pin the documents back to auth: specs-auth leaves the manifest.
        EditSource(s => s["group_overrides"] = new JsonObject { ["product/specs/auth/tokens.md"] = "auth" });
        var (m6, _) = await IndexAsync();
        Assert.Null(Group(m6, "specs-auth"));
        Assert.Equal(["product/specs/auth/tokens.md"], GroupDocs("auth"));
        Assert.Null(Group(m6, "auth")!.PrefixOf);
    }

    [Fact]
    public async Task NestedSuite_OwnershipStaysWithItsRoot()
    {
        // The manifest path of this suite is docs/auth/login; ownership comes from the documents, not the path.
        _ws.WriteDoc("docs/auth/login/x.md", "# X\n\nText.\n");
        await IndexAsync();

        _ws.WriteDoc("product/specs/auth/y.md", "# Y\n\nText.\n");
        SetRoots("product/specs/", "docs/");
        var (m, _) = await IndexAsync();

        Assert.Equal(["docs/auth/login/x.md"], GroupDocs("auth"));
        Assert.Equal(["product/specs/auth/y.md"], GroupDocs("specs-auth"));
        Assert.Equal("auth", Group(m, "specs-auth")!.PrefixOf);
    }

    /// <summary>US1 independent test: a suite that exists only in the second root works for analysis.</summary>
    [Fact]
    public async Task SecondRootSuite_IndexesOnce_AndCompilesAnAnalysisPrompt()
    {
        _ws.WriteDoc("docs/auth/login.md", "# Login\n\n## Sign in\n\nUsers sign in with email.\n");
        _ws.WriteDoc("product/specs/billing/invoices.md", "# Invoices\n\n## Totals\n\nAn invoice MUST show the total.\n");
        SetRoots("docs/", "product/specs/");

        var (m, _) = await IndexAsync();
        Assert.Equal(2, m.TotalDocuments);
        Assert.Equal(["auth", "billing"], m.Groups.Select(g => g.Id).Order(StringComparer.Ordinal));

        var (exit, output, err) = await _ws.RunAsync("ai", "compile-analysis-prompt", "--suite", "billing");
        Assert.True(exit == 0, $"{output}\n{err}");
        Assert.Contains("product/specs/billing/invoices.md", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingRoot_WarnsEveryRun_AndIndexesTheRest()
    {
        _ws.WriteDoc("docs/auth/login.md", "# Login\n\nText.\n");
        SetRoots("docs/", "nope/");

        var (m, w) = await IndexAsync();

        Assert.Equal(1, m.TotalDocuments);
        Assert.Equal(["documentation folder 'nope/' does not exist; skipped"], w);
        Assert.Equal(w, (await IndexAsync()).Warnings);
    }
}

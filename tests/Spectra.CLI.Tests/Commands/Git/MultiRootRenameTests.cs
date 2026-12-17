using System.Text.Json;
using System.Text.Json.Nodes;
using Spectra.CLI.Tests.TestFixtures;
using static Spectra.CLI.Tests.TestFixtures.GitWorkspace;

namespace Spectra.CLI.Tests.Commands.Git;

/// <summary>
/// Spec 106 (FR-017): relinking a renamed document across several documentation roots. A bare ref is rewritten relative
/// to the root that now contains the document; a repo-relative ref stays repo-relative.
/// </summary>
[Collection(CriteriaCommandsCollection.Name)]
public sealed class MultiRootRenameTests : IDisposable
{
    private readonly BaselineTestWorkspace _ws = new();

    public MultiRootRenameTests()
    {
        var path = _ws.PathOf("spectra.config.json");
        var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        root["source"]!["local_dirs"] = new JsonArray("docs/", "product/specs/");
        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        if (GitAvailability.IsAvailable) _ws.InitGit();
    }

    public void Dispose() => _ws.Dispose();

    private async Task BaselinedAsync(string sourceRef)
    {
        _ws.WriteTest("storage", "TC-101", [sourceRef]);
        await _ws.InitBaselineAsync();
        _ws.Commit("baseline");
    }

    private Task<JsonElement> RelinkAsync() => _ws.RunJsonAsync("ai", "relink-sources", "--suite", "storage", "--dry-run");

    [GitFact]
    public async Task BareRef_RenamedInsideTheSecondRoot_StaysRelativeToIt()
    {
        _ws.WriteDoc("product/specs/a.md", StorageDoc());
        _ws.Commit("one");
        await BaselinedAsync("a.md#Quotas");
        _ws.Move("product/specs/a.md", "product/specs/guides/a.md");
        _ws.Commit("move");

        Assert.Equal("guides/a.md#Quotas", RelinkedTo(await RelinkAsync(), "TC-101"));
    }

    [GitFact]
    public async Task BareRef_MovedFromTheFirstRootToTheSecond_IsRelativeToTheSecond()
    {
        _ws.WriteDoc("docs/a.md", StorageDoc());
        _ws.Commit("one");
        await BaselinedAsync("a.md#Quotas");
        _ws.Move("docs/a.md", "product/specs/billing/a.md");
        _ws.Commit("move across roots");

        Assert.Equal("billing/a.md#Quotas", RelinkedTo(await RelinkAsync(), "TC-101"));
    }

    [GitFact]
    public async Task RepoRelativeRef_MovedAcrossRoots_StaysRepoRelative()
    {
        _ws.WriteDoc("docs/a.md", StorageDoc());
        _ws.Commit("one");
        await BaselinedAsync("docs/a.md#Quotas");
        _ws.Move("docs/a.md", "product/specs/billing/a.md");
        _ws.Commit("move across roots");

        Assert.Equal("product/specs/billing/a.md#Quotas", RelinkedTo(await RelinkAsync(), "TC-101"));
    }
}

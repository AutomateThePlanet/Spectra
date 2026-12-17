using System.Text.Json;
using System.Text.Json.Nodes;
using Spectra.CLI.Tests.TestFixtures;
using static Spectra.CLI.Tests.TestFixtures.GitWorkspace;

namespace Spectra.CLI.Tests.Commands.Git;

/// <summary>
/// Spec 106 (US2 independent test): a test citing a second-root document gets its section in the critic prompt, is
/// baselined, shows up in <c>update-triage</c> after the section is edited, and is relinked after a git rename.
/// </summary>
[Collection(CriteriaCommandsCollection.Name)]
public sealed class MultiRootUpdateLoopTests : IDisposable
{
    private const string Invoices = "product/specs/billing/invoices.md";
    private readonly BaselineTestWorkspace _ws = new();

    public MultiRootUpdateLoopTests()
    {
        var path = _ws.PathOf("spectra.config.json");
        var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        root["source"]!["local_dirs"] = new JsonArray("docs/", "product/specs/");
        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    public void Dispose() => _ws.Dispose();

    private static string InvoicesDoc(string days) =>
        "# Invoices\n\n## Totals\n\nAn invoice MUST show the total.\n\n"
        + $"## Refunds\n\nA refund MUST be issued within {days} days.\n";

    private async Task CitedAndBaselinedAsync()
    {
        _ws.WriteDoc(Invoices, InvoicesDoc("14"));
        _ws.WriteTest("billing", "TC-101", [Invoices + "#refunds"]);

        var (exit, prompt, err) = await _ws.RunAsync("ai", "compile-critic-prompt", "--suite", "billing", "--test", "TC-101");
        Assert.True(exit == 0, err);
        Assert.Contains("A refund MUST be issued within 14 days.", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("An invoice MUST show the total.", prompt, StringComparison.Ordinal);

        await _ws.InitBaselineAsync("billing");
    }

    [Fact]
    public async Task EditedSecondRootSection_IsTriaged()
    {
        await CitedAndBaselinedAsync();
        _ws.WriteDoc(Invoices, InvoicesDoc("30"));

        var triage = await _ws.TriageAsync("billing");

        var group = Group(triage, "TC-101");
        Assert.Equal("LOAD", group.GetProperty("bucket").GetString());
        Assert.Equal(Invoices + "#refunds", group.GetProperty("refs")[0].GetProperty("ref").GetString());
    }

    [GitFact]
    public async Task RenamedSecondRootDocument_IsRelinked()
    {
        _ws.InitGit();
        await CitedAndBaselinedAsync();
        _ws.Commit("baseline");
        _ws.Move(Invoices, "product/specs/billing/invoicing.md");
        _ws.Commit("rename");

        var relink = await _ws.RunJsonAsync("ai", "relink-sources", "--suite", "billing", "--dry-run");

        Assert.Equal("product/specs/billing/invoicing.md#refunds", RelinkedTo(relink, "TC-101"));
    }
}

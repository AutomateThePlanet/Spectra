using System.Text.Json;
using System.Text.Json.Nodes;
using Spectra.CLI.Tests.TestFixtures;

namespace Spectra.CLI.Tests.Commands.Docs;

/// <summary>
/// Spec 106 (FR-012): a document in the second documentation root goes through the whole criteria flow — change
/// detection, extraction prompt, ingest into the one <c>docs/criteria/</c> store, move, retire and migration.
/// </summary>
[Collection(CriteriaCommandsCollection.Name)]
public sealed class MultiRootCriteriaTests : IDisposable
{
    private const string Invoices = "product/specs/billing/invoices.md";
    private readonly CriteriaTestWorkspace _ws = new();

    public MultiRootCriteriaTests()
    {
        var path = _ws.PathOf("spectra.config.json");
        var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        root["source"]!["local_dirs"] = new JsonArray("docs/", "product/specs/");
        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        _ws.WriteDoc(Invoices, "# Invoices\n\n## Totals\n\nAn invoice MUST show the total.\n");
    }

    public void Dispose() => _ws.Dispose();

    [Fact]
    public async Task DocsChanged_ListsASecondRootDocument()
    {
        var (exit, output, err) = await _ws.RunAsync("docs", "changed", "--output-format", "json");

        Assert.True(exit == 0, err);
        var entry = CriteriaTestWorkspace.Json(output).GetProperty("changed").EnumerateArray()
            .Single(e => e.GetProperty("path").GetString() == Invoices);
        Assert.Equal("new", entry.GetProperty("status").GetString());
    }

    [Fact]
    public async Task ExtractionAndIngest_WriteIntoTheOneCriteriaStore()
    {
        var (promptExit, prompt, promptErr) = await _ws.RunAsync("ai", "compile-extraction-prompt", "--doc", Invoices);
        Assert.True(promptExit == 0, promptErr);
        Assert.Contains("An invoice MUST show the total", prompt, StringComparison.Ordinal);

        var (exit, output, err) = await _ws.IngestAsync(Invoices, new { text = "An invoice MUST show the total", rfc2119 = "MUST" });

        Assert.True(exit == 0, err);
        Assert.Equal(1, CriteriaTestWorkspace.Json(output).GetProperty("persisted").GetInt32());
        Assert.True(File.Exists(_ws.PathOf("docs/criteria/product/specs/billing/invoices.criteria.yaml")));
        var source = (await _ws.ReadIndexAsync()).Sources.Single();
        Assert.Equal(Invoices, source.SourceDoc);
    }

    [Fact]
    public async Task ApplyMove_FromTheFirstRootIntoTheSecond_KeepsIds()
    {
        _ws.WriteDoc("docs/refunds.md", "# Refunds\n\nRefunds MUST be issued within 5 days.\n");
        var (ingestExit, _, ingestErr) = await _ws.IngestAsync("docs/refunds.md",
            new { text = "Refunds MUST be issued within 5 days", rfc2119 = "MUST" });
        Assert.True(ingestExit == 0, ingestErr);
        var before = await _ws.ReadCriteriaAsync("docs/refunds.criteria.yaml");
        Directory.CreateDirectory(_ws.PathOf("product/specs/billing"));
        File.Move(_ws.PathOf("docs/refunds.md"), _ws.PathOf("product/specs/billing/refunds.md"));

        var (exit, _, err) = await _ws.RunAsync(
            "docs", "apply-move", "--from", "docs/refunds.md", "--to", "product/specs/billing/refunds.md", "--output-format", "json");

        Assert.True(exit == 0, err);
        var after = await _ws.ReadCriteriaAsync("product/specs/billing/refunds.criteria.yaml");
        Assert.Equal(before.Select(c => (c.Id, c.Text)), after.Select(c => (c.Id, c.Text)));
        Assert.All(after, c => Assert.Equal("product/specs/billing/refunds.md", c.SourceDoc));
    }

    [Fact]
    public async Task Retire_WorksForASecondRootDocument()
    {
        await _ws.IngestAsync(Invoices, new { text = "An invoice MUST show the total", rfc2119 = "MUST" });
        File.Delete(_ws.PathOf(Invoices));

        var (exit, _, err) = await _ws.RunAsync("docs", "retire", "--doc", Invoices, "--output-format", "json");

        Assert.True(exit == 0, err);
        Assert.False(File.Exists(_ws.PathOf("docs/criteria/product/specs/billing/invoices.criteria.yaml")));
        Assert.Empty((await _ws.ReadIndexAsync()).Sources);
    }

    [Fact]
    public async Task MigrateCriteria_MovesALegacyEntryForASecondRootDocument()
    {
        _ws.WriteCriteriaFile("invoices.criteria.yaml", """
            criteria:
            - id: AC-INVOICES-001
              text: An invoice MUST show the total
              source_doc: product/specs/billing/invoices.md
            """);
        _ws.WriteIndexYaml("""
            version: 1
            total_criteria: 1
            sources:
            - file: invoices.criteria.yaml
              source_doc: product/specs/billing/invoices.md
              source_type: document
              doc_hash: aaa
              criteria_count: 1
            """);

        var (exit, _, err) = await _ws.RunAsync("docs", "migrate-criteria", "--output-format", "json");

        Assert.True(exit == 0, err);
        var moved = await _ws.ReadCriteriaAsync("product/specs/billing/invoices.criteria.yaml");
        Assert.Equal("AC-INVOICES-001", Assert.Single(moved).Id);
    }
}

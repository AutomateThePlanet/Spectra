using Spectra.CLI.Source;
using Spectra.Core.Index;
using Spectra.Core.Models.Config;

namespace Spectra.CLI.Tests.Source;

/// <summary>Spec 106 (FR-005, FR-006, SC-005): discovery over several documentation roots.</summary>
public sealed class SourceDiscoveryMultiRootTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"spectra-106-discovery-{Guid.NewGuid():N}");

    public SourceDiscoveryMultiRootTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string relative, string text = "# Doc\n\nText.\n")
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private List<string> Discover(SourceConfig config, IReadOnlyList<string>? outputDirs = null) =>
        new SourceDiscovery(config, outputDirs).DiscoverWithRelativePaths(_root).Select(f => f.RelativePath).ToList();

    [Fact]
    public void TwoRoots_DiscoverTheUnion_InRootOrder()
    {
        Write("docs/auth/a.md");
        Write("product/specs/billing/b.md");
        Write("elsewhere/c.md");

        var found = Discover(new SourceConfig { LocalDirs = ["product/specs/", "docs/"] });

        Assert.Equal(["product/specs/billing/b.md", "docs/auth/a.md"], found);
    }

    [Fact]
    public void NestedRoots_YieldEachFileOnce()
    {
        Write("product/specs/auth/a.md");
        Write("product/specs/b.md");
        Write("product/guides/c.md");

        var found = Discover(new SourceConfig { LocalDirs = ["product/", "product/specs/"] });

        Assert.Equal(3, found.Count);
        Assert.Equal(found.Count, found.Distinct().Count());
    }

    [Fact]
    public void Patterns_ApplyToRepoRelativePaths_InEveryRoot()
    {
        Write("docs/CHANGELOG.md");
        Write("docs/a.md");
        Write("product/specs/CHANGELOG.md");
        Write("product/specs/b.md");
        Write("product/specs/c.txt");

        var found = Discover(new SourceConfig { LocalDirs = ["docs/", "product/specs/"] });

        Assert.Equal(["docs/a.md", "product/specs/b.md"], found);
    }

    [Fact]
    public void MissingRoot_IsSkipped()
    {
        Write("docs/a.md");

        var found = Discover(new SourceConfig { LocalDirs = ["nope/", "docs/"] });

        Assert.Equal(["docs/a.md"], found);
    }

    [Fact]
    public void RepoRoot_SkipsSpectraOutputFolders()
    {
        Write("README.md");
        Write("guides/a.md");
        Write("test-cases/auth/TC-001.md");
        Write("docs/criteria/notes.md");
        Write("docs/_index/groups/auth.index.md");
        Write(".spectra/prompts/x.md");
        Write(".execution/report.md");

        var found = Discover(new SourceConfig { LocalDirs = ["."] });

        Assert.Equal(["README.md", "guides/a.md"], found);
    }

    [Fact]
    public void RepoRoot_SkipsTheConfiguredTestsFolder()
    {
        Write("guides/a.md");
        Write("qa/tests/TC-001.md");

        var found = Discover(new SourceConfig { LocalDirs = ["."] }, ["qa/tests/", "docs/criteria/"]);

        Assert.Equal(["guides/a.md"], found);
    }

    [Fact]
    public void SingleDefaultRoot_ReturnsTodaysList_InTodaysOrder()
    {
        Write("docs/z.md");
        Write("docs/a.md");
        Write("docs/sub/b.md");
        Write("docs/.hidden/c.md");
        Write("other/d.md");

        var found = Discover(new SourceConfig());

        // Files of a folder first, then its subfolders; hidden folders skipped; nothing outside docs/.
        var expected = Directory.EnumerateFiles(Path.Combine(_root, "docs"))
            .Select(f => Path.GetRelativePath(_root, f).Replace('\\', '/'))
            .Append("docs/sub/b.md")
            .ToList();
        Assert.Equal(expected, found);
    }

    [Fact]
    public async Task NestedRoots_IndexEachDocumentOnce()
    {
        const int n = 6;
        for (var i = 0; i < n; i++)
        {
            Write(i % 2 == 0 ? $"product/specs/auth/doc{i}.md" : $"product/guides/doc{i}.md", $"# Doc {i}\n\n## Part\n\nText {i}.\n");
        }

        var config = new SourceConfig { LocalDirs = ["product/", "product/specs/"], DocIndexDir = "docs/_index" };
        var result = await new DocumentIndexService().EnsureNewLayoutAsync(_root, config, new CoverageConfig());

        Assert.Equal(n, result.Manifest.TotalDocuments);
        Assert.Equal(n, result.Manifest.Groups.Sum(g => g.DocumentCount));
        var checksums = await new ChecksumStoreReader().ReadAsync(result.ChecksumsPath);
        Assert.Equal(n, checksums!.Checksums.Count);
    }
}

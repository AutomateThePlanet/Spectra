using Spectra.Core.Models.Config;
using Spectra.Core.Source;

namespace Spectra.Core.Tests.Source;

/// <summary>Spec 106 (FR-001–FR-005): resolving the documentation roots from <c>local_dirs</c> / <c>local_dir</c>.</summary>
public sealed class DocRootSetTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "spectra-roots-" + Guid.NewGuid().ToString("N"));

    public DocRootSetTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "docs"));
        Directory.CreateDirectory(Path.Combine(_root, "product", "specs"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private DocRootSet Create(string? localDir = null, params string[]? localDirs) =>
        DocRootSet.Create(_root, new SourceConfig
        {
            LocalDir = localDir ?? "docs/",
            LocalDirs = localDirs,
        });

    [Fact]
    public void NoList_UsesLocalDir()
    {
        var set = Create("docs/", null);
        Assert.False(set.UsesList);
        var root = Assert.Single(set.Roots);
        Assert.Equal("docs/", root.RelativePrefix);
        Assert.Equal("docs", root.Leaf);
        Assert.True(root.Exists);
        Assert.Same(root, set.Primary);
    }

    [Fact]
    public void EmptyList_IsTreatedAsAbsent()
    {
        var set = Create("product/specs/", []);
        Assert.False(set.UsesList);
        Assert.Equal("product/specs/", Assert.Single(set.Roots).RelativePrefix);
    }

    [Fact]
    public void NullConfigOrBlankLocalDir_DefaultsToDocs()
    {
        Assert.Equal("docs/", Assert.Single(DocRootSet.Create(_root, null).Roots).RelativePrefix);
        Assert.Equal("docs/", Assert.Single(Create("  ", null).Roots).RelativePrefix);
    }

    [Fact]
    public void NonEmptyList_WinsOverLocalDir_InOrder()
    {
        var set = Create("ignored/", "product/specs/", "docs");
        Assert.True(set.UsesList);
        Assert.Equal(["product/specs/", "docs/"], set.Roots.Select(r => r.RelativePrefix));
        Assert.Equal([0, 1], set.Roots.Select(r => r.Order));
        Assert.Equal("specs", set.Primary.Leaf);
    }

    [Theory]
    [InlineData("docs")]
    [InlineData("docs/")]
    [InlineData("./docs")]
    [InlineData("docs\\")]
    public void SpellingVariants_NameOneRoot(string variant)
    {
        var set = Create(null, "docs/", variant);
        Assert.Single(set.Roots);
        Assert.Equal("documentation folder '" + variant + "' is listed more than once", Assert.Single(set.Notes));
    }

    [Fact]
    public void CaseVariants_FollowThePathRule()
    {
        var set = Create(null, "docs/", "DOCS/");
        Assert.Equal(OperatingSystem.IsLinux() ? 2 : 1, set.Roots.Count);
    }

    [Theory]
    [InlineData(".")]
    [InlineData("./")]
    [InlineData("")]
    public void RepoRoot_HasEmptyPrefixAndNoLeaf(string entry)
    {
        var root = Assert.Single(Create(null, entry).Roots);
        Assert.Equal(string.Empty, root.RelativePrefix);
        Assert.Null(root.Leaf);
    }

    [Fact]
    public void NestedRoots_ContainingRootIsTheMostSpecific()
    {
        var set = Create(null, "product/", "product/specs/", "docs/");
        Assert.Equal("product/specs/", set.ContainingRootOfRelative("product/specs/auth/login.md")!.RelativePrefix);
        Assert.Equal("product/", set.ContainingRootOfRelative("product/other/x.md")!.RelativePrefix);
        Assert.Equal("docs/", set.ContainingRootOfRelative("docs/a.md")!.RelativePrefix);
        Assert.Null(set.ContainingRootOfRelative("elsewhere/a.md"));
    }

    [Fact]
    public void MissingRoots_AreListed_AndWarnOnlyWhenTheListIsUsed()
    {
        var listed = Create(null, "docs/", "nope/");
        Assert.Equal("nope/", Assert.Single(listed.Missing).Configured);
        Assert.Contains("documentation folder 'nope/' does not exist; skipped", listed.Warnings);

        var single = Create("nope/", null);
        Assert.Single(single.Missing);
        Assert.Empty(single.Warnings);
    }

    [Fact]
    public void Leaf_IsSanitisedToASuiteId()
    {
        var root = Assert.Single(Create(null, "product/My Specs!/").Roots);
        Assert.Equal("My-Specs-", root.Leaf);
        Assert.Equal("guides", Assert.Single(Create(null, "product/.-guides").Roots).Leaf);
    }

    [Fact]
    public void RootOutsideTheRepository_KeepsItsRelativeSegments()
    {
        var root = Assert.Single(Create("../product-docs/docs", null).Roots);
        Assert.Equal("../product-docs/docs/", root.RelativePrefix);
        Assert.Equal("docs", root.Leaf);
    }

    [Theory]
    [InlineData("docs", "docs")]
    [InlineData("./docs/", "docs")]
    [InlineData("docs\\sub\\", "docs/sub")]
    [InlineData("./", ".")]
    [InlineData("", ".")]
    public void Normalize_StripsSpellingDifferences(string entry, string expected) =>
        Assert.Equal(expected, DocRootSet.Normalize(entry));
}

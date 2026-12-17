using Spectra.Core.Coverage;

namespace Spectra.Core.Tests.Coverage;

/// <summary>Spec 106 (FR-014–FR-016): source refs resolve against the repository and every documentation root.</summary>
public sealed class SourceRefResolverMultiRootTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "spectra-106-refs-" + Guid.NewGuid().ToString("N"));
    private readonly SourceRefResolver _resolver;

    public SourceRefResolverMultiRootTests()
    {
        Write("docs/a.md");
        Write("docs/shared.md");
        Write("product/specs/billing/invoices.md");
        Write("product/specs/shared.md");
        Write("product/specs/only-specs.md");
        Write("shared.md");
        _resolver = new SourceRefResolver(_root, ["docs/", "product/specs/"]);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string relative)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "# " + relative);
    }

    private string Full(string relative) => Path.GetFullPath(Path.Combine(_root, relative));

    [Fact]
    public void RepoRelativeRef_IntoTheSecondRoot_Resolves()
    {
        var r = _resolver.Resolve(["product/specs/billing/invoices.md#Totals"]);
        Assert.Equal("product/specs/billing/invoices.md", Assert.Single(r.Resolved).RelativePath);
        Assert.Empty(r.Ambiguities);
    }

    [Fact]
    public void BareRef_InExactlyOneRoot_Resolves()
    {
        var r = _resolver.Resolve(["only-specs.md", "billing/invoices.md"]);
        Assert.Equal(["product/specs/only-specs.md", "product/specs/billing/invoices.md"], r.Resolved.Select(x => x.RelativePath));
        Assert.Empty(r.Ambiguities);
    }

    [Fact]
    public void BareRef_InTwoRoots_UsesTheFirstRoot_AndRecordsOneAmbiguity()
    {
        File.Delete(Full("shared.md")); // no repo-relative hit
        var r = _resolver.Resolve(["shared.md#Intro"]);

        Assert.Equal("docs/shared.md", Assert.Single(r.Resolved).RelativePath);
        var ambiguity = Assert.Single(r.Ambiguities);
        Assert.Equal("shared.md#Intro", ambiguity.Ref);
        Assert.Equal(Full("docs/shared.md"), ambiguity.ChosenFullPath);
        Assert.Equal([Full("docs/shared.md"), Full("product/specs/shared.md")], ambiguity.Candidates);
        Assert.Equal(
            "source ref 'shared.md#Intro' matches 2 documentation folders; using docs/shared.md (also: product/specs/shared.md)",
            ambiguity.Note(_resolver.RepoRoot));
    }

    [Fact]
    public void RepoRelativeHit_BeatsRootHits_Silently()
    {
        var r = _resolver.Resolve(["shared.md"]);
        Assert.Equal("shared.md", Assert.Single(r.Resolved).RelativePath);
        Assert.Empty(r.Ambiguities);
    }

    [Fact]
    public void RefOutsideEveryAllowedRoot_IsOutsideAllowedRoots()
    {
        var r = _resolver.Resolve(["../elsewhere/x.md"]);
        Assert.Equal(MissingReason.OutsideAllowedRoots, Assert.Single(r.Missing).Reason);
    }

    [Fact]
    public void CandidateLocations_OnePerRoot_WithTheRootSet()
    {
        var locations = _resolver.CandidateLocations("guide.md");

        Assert.Equal(3, locations.Count);
        Assert.Equal(RefLocationKind.RepoRelative, locations[0].Kind);
        Assert.Null(locations[0].SourceDir);
        Assert.Equal((Full("docs/guide.md"), RefLocationKind.SourceDirRelative, Full("docs")),
            (locations[1].FullPath, locations[1].Kind, locations[1].SourceDir!.TrimEnd(Path.DirectorySeparatorChar)));
        Assert.Equal((Full("product/specs/guide.md"), RefLocationKind.SourceDirRelative, Full("product/specs")),
            (locations[2].FullPath, locations[2].Kind, locations[2].SourceDir!.TrimEnd(Path.DirectorySeparatorChar)));
    }

    [Fact]
    public void ContainingSourceDir_PicksTheMostSpecificRoot()
    {
        var nested = new SourceRefResolver(_root, ["product/", "product/specs/"]);
        Assert.Equal(Full("product/specs"), nested.ContainingSourceDir(Full("product/specs/billing/invoices.md"))!.TrimEnd(Path.DirectorySeparatorChar));
        Assert.Equal(Full("product"), nested.ContainingSourceDir(Full("product/other.md"))!.TrimEnd(Path.DirectorySeparatorChar));
        Assert.Null(nested.ContainingSourceDir(Full("docs/a.md")));
    }

    [Fact]
    public void SingleRoot_HasNoAmbiguities()
    {
        var single = new SourceRefResolver(_root, "docs/");
        var r = single.Resolve(["a.md", "docs/a.md"]);
        Assert.Equal(2, r.Resolved.Count);
        Assert.Empty(r.Ambiguities);
    }

    [Fact]
    public void EmptyRootList_IsRejected() =>
        Assert.Throws<ArgumentException>(() => new SourceRefResolver(_root, Array.Empty<string>()));
}

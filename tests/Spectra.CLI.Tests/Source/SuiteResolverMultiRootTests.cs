using Spectra.CLI.Source;
using Spectra.Core.Models.Config;
using Spectra.Core.Source;

namespace Spectra.CLI.Tests.Source;

/// <summary>
/// Spec 106 (FR-007–FR-010): suite resolution over several documentation roots — the containing root's directory
/// default, the owner-keeps-the-name clash rule, kept prefixes (<c>prefix_of</c>), merges and notes. Worked cases from
/// specs/106-multiple-doc-folders/data-model.md.
/// </summary>
public sealed class SuiteResolverMultiRootTests
{
    private static readonly string Repo = Path.Combine(Path.GetTempPath(), "spectra-106-resolver-repo");

    private sealed record Run(
        string[] Roots,
        string[] Docs,
        Dictionary<string, string>? Previous = null,
        Dictionary<string, string?>? PreviousPrefixOf = null,
        Dictionary<string, string>? Overrides = null,
        Dictionary<string, string>? Frontmatter = null);

    private static ResolutionResult Resolve(Run run)
    {
        var config = new SourceConfig
        {
            LocalDirs = run.Roots.Length == 1 ? null : run.Roots,
            LocalDir = run.Roots[0],
            GroupOverrides = run.Overrides ?? [],
        };
        var docs = run.Docs
            .Select(p => new DiscoveredDoc(p, run.Frontmatter is not null && run.Frontmatter.TryGetValue(p, out var fm) ? fm : null))
            .ToList();
        return new SuiteResolver().Resolve(docs, config, DocRootSet.Create(Repo, config),
            run.Previous ?? [], run.PreviousPrefixOf ?? []);
    }

    /// <summary>What the next run reads: every assignment, and every suite with its <c>prefix_of</c>.</summary>
    private static (Dictionary<string, string>, Dictionary<string, string?>) Index(ResolutionResult r) =>
        (r.Assignments.ToDictionary(kv => kv.Key, kv => kv.Value),
         r.Assignments.Values.Distinct().ToDictionary(id => id, id => r.PrefixOf.TryGetValue(id, out var p) ? (string?)p : null));

    [Fact]
    public void DirectoryDefault_ComesFromTheContainingRoot()
    {
        var r = Resolve(new(["docs/", "product/specs/"], ["docs/auth/a.md", "product/specs/billing/b.md"]));
        Assert.Equal("auth", r.Assignments["docs/auth/a.md"]);
        Assert.Equal("billing", r.Assignments["product/specs/billing/b.md"]);
        Assert.Empty(r.Notes);
        Assert.Empty(r.PrefixOf);
    }

    [Fact]
    public void DocsDirectlyInAnyRoot_ShareRootSuite_NeverPrefixed()
    {
        var r = Resolve(new(["docs/", "product/specs/"], ["docs/README.md", "product/specs/README.md"]));
        Assert.Equal("_root", r.Assignments["docs/README.md"]);
        Assert.Equal("_root", r.Assignments["product/specs/README.md"]);
        Assert.Empty(r.Notes);
    }

    [Fact]
    public void FirstIndexClash_FirstListedRootKeepsThePlainName()
    {
        var r = Resolve(new(["docs/", "product/specs/"], ["docs/auth/a.md", "product/specs/auth/b.md"]));
        Assert.Equal("auth", r.Assignments["docs/auth/a.md"]);
        Assert.Equal("specs-auth", r.Assignments["product/specs/auth/b.md"]);
        Assert.Equal("auth", r.PrefixOf["specs-auth"]);
        Assert.False(r.PrefixOf.ContainsKey("auth"));
        Assert.Equal(
            "suite 'auth' also found in product/specs/; its documents are in suite specs-auth (auth stays with docs/)",
            Assert.Single(r.Notes));
    }

    [Fact]
    public void PreviousHolder_KeepsThePlainName_EvenWhenListedSecond()
    {
        var r = Resolve(new(["product/specs/", "docs/"], ["docs/auth/a.md", "product/specs/auth/b.md"],
            Previous: new() { ["docs/auth/a.md"] = "auth" },
            PreviousPrefixOf: new() { ["auth"] = null }));
        Assert.Equal("auth", r.Assignments["docs/auth/a.md"]);
        Assert.Equal("specs-auth", r.Assignments["product/specs/auth/b.md"]);
        Assert.Single(r.Notes);
    }

    [Fact]
    public void KeptPrefix_SurvivesRemovingTheHolder_WithOneNote()
    {
        var previous = new Dictionary<string, string> { ["docs/auth/a.md"] = "auth", ["product/specs/auth/b.md"] = "specs-auth" };
        var prefixes = new Dictionary<string, string?> { ["auth"] = null, ["specs-auth"] = "auth" };

        // docs/ removed from the roots.
        var removed = Resolve(new(["product/specs/"], ["product/specs/auth/b.md"], previous, prefixes));
        Assert.Equal("specs-auth", removed.Assignments["product/specs/auth/b.md"]);
        Assert.Equal("auth", removed.PrefixOf["specs-auth"]);
        Assert.Equal(
            "suite specs-auth keeps its name; 'auth' no longer has documents. Pin with group_overrides to rename it",
            Assert.Single(removed.Notes));

        // docs/ still listed, but its auth/ deleted.
        var deleted = Resolve(new(["docs/", "product/specs/"], ["docs/other/x.md", "product/specs/auth/b.md"], previous, prefixes));
        Assert.Equal("specs-auth", deleted.Assignments["product/specs/auth/b.md"]);
        Assert.Contains(deleted.Notes, n => n.StartsWith("suite specs-auth keeps its name", StringComparison.Ordinal));

        // The next run has no 'auth' entry, so the note doesn't repeat.
        var (prev2, prefixes2) = Index(removed);
        Assert.Empty(Resolve(new(["product/specs/"], ["product/specs/auth/b.md"], prev2, prefixes2)).Notes);
    }

    [Fact]
    public void ThirdRootAddedLater_TakesTheFreePlainName_WhileThePrefixStays()
    {
        var r = Resolve(new(["product/specs/", "team/"], ["product/specs/auth/b.md", "team/auth/c.md"],
            Previous: new() { ["product/specs/auth/b.md"] = "specs-auth" },
            PreviousPrefixOf: new() { ["specs-auth"] = "auth" }));
        Assert.Equal("specs-auth", r.Assignments["product/specs/auth/b.md"]);
        Assert.Equal("auth", r.Assignments["team/auth/c.md"]);
        Assert.Empty(r.Notes);
    }

    [Fact]
    public void PrefixedNamesThatStillClash_Merge_WithANote()
    {
        var r = Resolve(new(["x/", "a/docs/", "b/docs/"], ["x/auth/1.md", "a/docs/auth/2.md", "b/docs/auth/3.md"]));
        Assert.Equal("auth", r.Assignments["x/auth/1.md"]);
        Assert.Equal("docs-auth", r.Assignments["a/docs/auth/2.md"]);
        Assert.Equal("docs-auth", r.Assignments["b/docs/auth/3.md"]);
        Assert.Equal("suite 'docs-auth' merges documents from a/docs/ and b/docs/", Assert.Single(r.Notes));
    }

    [Fact]
    public void PrefixedNameMeetingAPinnedSuite_Merges_WithANote()
    {
        var r = Resolve(new(["docs/", "product/specs/"], ["docs/auth/a.md", "product/specs/auth/b.md", "docs/misc/pinned.md"],
            Overrides: new() { ["docs/misc/pinned.md"] = "specs-auth" }));
        Assert.Equal("specs-auth", r.Assignments["docs/misc/pinned.md"]);
        Assert.Equal("specs-auth", r.Assignments["product/specs/auth/b.md"]);
        Assert.Equal("auth", r.PrefixOf["specs-auth"]);
        Assert.Equal("suite 'specs-auth' merges documents from product/specs/ and documents pinned to it", Assert.Single(r.Notes));
    }

    [Fact]
    public void LeaflessRepoRoot_ThatIsNotTheOwner_MergesIntoTheOwnersSuite()
    {
        var r = Resolve(new(["docs/", "."], ["docs/auth/a.md", "auth/z.md"]));
        Assert.Equal("auth", r.Assignments["docs/auth/a.md"]);
        Assert.Equal("auth", r.Assignments["auth/z.md"]);
        Assert.Empty(r.PrefixOf);
        Assert.Equal("suite 'auth' merges documents from docs/ and ./", Assert.Single(r.Notes));
    }

    [Fact]
    public void LeaflessRepoRoot_ListedFirst_DoesNotTakeAHeldName()
    {
        var r = Resolve(new([".", "docs/"], ["docs/auth/a.md", "auth/z.md"],
            Previous: new() { ["docs/auth/a.md"] = "auth", ["auth/z.md"] = "auth" },
            PreviousPrefixOf: new() { ["auth"] = null }));
        Assert.Equal("auth", r.Assignments["docs/auth/a.md"]);
        Assert.Equal("auth", r.Assignments["auth/z.md"]);
        Assert.Empty(r.PrefixOf);
        Assert.Empty(r.Notes);
    }

    [Fact]
    public void FrontmatterAndOverrides_AreNeverPrefixed_AndNeverTriggerAPrefix()
    {
        var r = Resolve(new(["docs/", "product/specs/"],
            ["docs/auth/a.md", "product/specs/x/fm.md", "product/specs/y/ov.md"],
            Overrides: new() { ["product/specs/y/ov.md"] = "auth" },
            Frontmatter: new() { ["product/specs/x/fm.md"] = "auth" }));
        Assert.All(r.Assignments.Values, v => Assert.Equal("auth", v));
        Assert.Empty(r.PrefixOf);
        Assert.Empty(r.Notes);
    }

    [Fact]
    public void SingleRoot_FrontmatterPlusFolder_MergeAsToday_NoNote()
    {
        var r = Resolve(new(["docs/"], ["docs/auth/a.md", "docs/other/b.md"],
            Frontmatter: new() { ["docs/other/b.md"] = "auth" }));
        Assert.Equal("auth", r.Assignments["docs/other/b.md"]);
        Assert.Empty(r.Notes);
        Assert.Empty(r.PrefixOf);
    }

    [Fact]
    public void LookAlikeFolder_WithoutMarker_IsNeverSticky()
    {
        var r = Resolve(new(["docs/"], ["docs/docs-auth/t.md", "docs/auth/l.md"],
            Previous: new() { ["docs/docs-auth/t.md"] = "docs-auth" },
            PreviousPrefixOf: new() { ["docs-auth"] = null }));
        Assert.Equal("docs-auth", r.Assignments["docs/docs-auth/t.md"]);
        Assert.Equal("auth", r.Assignments["docs/auth/l.md"]);
        Assert.Empty(r.PrefixOf);
        Assert.Empty(r.Notes);
    }

    [Fact]
    public void PinnedDocuments_DoNotConferOwnership()
    {
        var r = Resolve(new(["team/", "docs/"], ["api/overview.md", "docs/auth/a.md", "team/auth/c.md"],
            Previous: new() { ["api/overview.md"] = "auth", ["docs/auth/a.md"] = "auth" },
            PreviousPrefixOf: new() { ["auth"] = null },
            Overrides: new() { ["api/overview.md"] = "auth" }));
        Assert.Equal("auth", r.Assignments["docs/auth/a.md"]);
        Assert.Equal("auth", r.Assignments["api/overview.md"]);
        Assert.Equal("team-auth", r.Assignments["team/auth/c.md"]);
    }

    [Fact]
    public void Notes_PrintOnce_AndAgainWhenADocumentJoinsThePrefixedSuite()
    {
        var roots = new[] { "docs/", "product/specs/" };
        var first = Resolve(new(roots, ["docs/auth/a.md", "product/specs/auth/b.md"]));
        Assert.Single(first.Notes);

        var (prev, prefixes) = Index(first);
        var again = Resolve(new(roots, ["docs/auth/a.md", "product/specs/auth/b.md"], prev, prefixes));
        Assert.Empty(again.Notes);
        Assert.Equal(first.Assignments, again.Assignments);

        var joined = Resolve(new(roots, ["docs/auth/a.md", "product/specs/auth/b.md", "product/specs/auth/new.md"], prev, prefixes));
        Assert.Equal("specs-auth", joined.Assignments["product/specs/auth/new.md"]);
        Assert.Single(joined.Notes);
    }

    [Fact]
    public void Reordering_KeepsEveryId()
    {
        var first = Resolve(new(["docs/", "product/specs/"], ["docs/auth/a.md", "product/specs/auth/b.md"]));
        var (prev, prefixes) = Index(first);
        var reordered = Resolve(new(["product/specs/", "docs/"], ["docs/auth/a.md", "product/specs/auth/b.md"], prev, prefixes));
        Assert.Equal(first.Assignments, reordered.Assignments);
        Assert.Empty(reordered.Notes);
    }

    [Fact]
    public void NestedRoots_UseTheMostSpecificRoot()
    {
        var r = Resolve(new(["product/", "product/specs/"], ["product/specs/auth/a.md", "product/guides/b.md"]));
        Assert.Equal("auth", r.Assignments["product/specs/auth/a.md"]);
        Assert.Equal("guides", r.Assignments["product/guides/b.md"]);
    }
}

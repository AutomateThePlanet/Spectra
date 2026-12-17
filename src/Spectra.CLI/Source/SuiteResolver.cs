using Spectra.Core.Models.Config;
using Spectra.Core.Models.Index;
using Spectra.Core.Source;

namespace Spectra.CLI.Source;

/// <summary>
/// Assigns each discovered document to a suite. Spec 040 §3.5 priority order:
/// frontmatter override → config override → directory default → <c>_root</c> fallback.
/// </summary>
/// <remarks>
/// <para>The directory default is the first path segment beneath the documentation root that contains the document.</para>
/// <para>Spec 106: with several roots, a directory-default name that comes from two or more roots is a clash. One root
/// holds the plain name (the one that held it in the previous index, else the first listed); every other clashing root
/// gets <c>&lt;root leaf&gt;-&lt;name&gt;</c>, and a prefixed suite the previous index marked with <c>prefix_of</c>
/// keeps its name. Equal final IDs merge. The full rule is in specs/106-multiple-doc-folders/data-model.md. With one
/// root no name can clash, so the result is the pre-106 result.</para>
/// </remarks>
public sealed class SuiteResolver
{
    private const string RootSuiteId = "_root";

    private static readonly IReadOnlyDictionary<string, string> NoAssignments = new Dictionary<string, string>();
    private static readonly IReadOnlyDictionary<string, string?> NoPrefixes = new Dictionary<string, string?>();

    /// <summary>
    /// Resolves a suite ID for every input document against the roots of <paramref name="sourceConfig"/>, with no
    /// previous index (a first index).
    /// </summary>
    public ResolutionResult Resolve(
        IReadOnlyList<DiscoveredDoc> documents,
        SourceConfig sourceConfig)
    {
        ArgumentNullException.ThrowIfNull(sourceConfig);
        return Resolve(documents, sourceConfig, DocRootSet.Create(Directory.GetCurrentDirectory(), sourceConfig),
            NoAssignments, NoPrefixes);
    }

    /// <summary>
    /// Resolves a suite ID for every input document.
    /// </summary>
    /// <param name="documents">Input docs. <c>RelativePath</c> is repo-relative,
    /// forward-slash; <c>FrontmatterSuite</c>/<c>FrontmatterAnalyze</c> are the
    /// already-parsed frontmatter values (null when absent).</param>
    /// <param name="sourceConfig">Used for the per-path <c>group_overrides</c> map.</param>
    /// <param name="roots">The documentation roots; the containing root gives the directory default.</param>
    /// <param name="previousAssignment">Document path → suite ID from the previous per-suite index files (empty for a
    /// first index). Decides who held a name and which notes are new.</param>
    /// <param name="previousPrefixOf">Every suite ID in the previous manifest → its <c>prefix_of</c> (null when not
    /// prefixed).</param>
    /// <returns>A result containing the resolved suite ID per document, frontmatter validation errors, the change
    /// notes, and the <c>prefix_of</c> of every prefixed suite.</returns>
    public ResolutionResult Resolve(
        IReadOnlyList<DiscoveredDoc> documents,
        SourceConfig sourceConfig,
        DocRootSet roots,
        IReadOnlyDictionary<string, string> previousAssignment,
        IReadOnlyDictionary<string, string?> previousPrefixOf)
    {
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(sourceConfig);
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(previousAssignment);
        ArgumentNullException.ThrowIfNull(previousPrefixOf);

        var errors = new List<string>();
        var groupOverrides = sourceConfig.GroupOverrides ?? new Dictionary<string, string>();
        var outside = new DocRoot("", roots.Primary.RelativePrefix, "", null, false, int.MaxValue);

        // Pass 1: pinned suite or directory default, and the containing root, per document.
        var docs = new List<Doc>(documents.Count);
        foreach (var d in documents)
        {
            var pinned = Pinned(d, groupOverrides, errors);
            var root = roots.ContainingRootOfRelative(d.RelativePath) ?? outside;
            var dflt = pinned is null ? DirectoryDefault(d.RelativePath, root.RelativePrefix) : null;
            docs.Add(new Doc(d.RelativePath, pinned, dflt, root));
        }

        // Which root had an unpinned document in a given suite in the previous index.
        var hadIn = new HashSet<(DocRoot, string)>();
        foreach (var doc in docs.Where(x => x.Pinned is null))
        {
            if (previousAssignment.TryGetValue(doc.Path, out var prev))
            {
                hadIn.Add((doc.Root, prev));
            }
        }

        // Pass 2: per clashing name, the holder, the sticky (kept-prefix) roots and the owner.
        var rootsByName = docs
            .Where(x => x.Default is not null && x.Default != RootSuiteId)
            .GroupBy(x => x.Default!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Root).Distinct().ToList(), StringComparer.Ordinal);

        var owner = new Dictionary<string, DocRoot?>(StringComparer.Ordinal);
        var sticky = new HashSet<(DocRoot, string)>();
        foreach (var (name, clashing) in rootsByName)
        {
            var held = Pick(clashing.Where(r => hadIn.Contains((r, name))));
            foreach (var r in clashing)
            {
                if (r != held && r.Leaf is not null
                    && previousPrefixOf.TryGetValue($"{r.Leaf}-{name}", out var marker)
                    && string.Equals(marker, name, StringComparison.Ordinal)
                    && hadIn.Contains((r, $"{r.Leaf}-{name}")))
                {
                    sticky.Add((r, name));
                }
            }

            owner[name] = held ?? clashing.Where(r => !sticky.Contains((r, name))).MinBy(r => r.Order);
        }

        // Pass 3: final IDs.
        var assignments = new Dictionary<string, string>(StringComparer.Ordinal);
        var prefixOf = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var doc in docs)
        {
            doc.Final = Final(doc, owner, sticky);
            assignments[doc.Path] = doc.Final;
            if (doc.Branch == Branch.Prefixed)
            {
                prefixOf[doc.Final] = doc.Default!;
            }
        }

        var notes = Notes(docs, owner, sticky, previousAssignment, previousPrefixOf);
        return new ResolutionResult(assignments, errors, notes, prefixOf);
    }

    private static string Final(Doc doc, Dictionary<string, DocRoot?> owner, HashSet<(DocRoot, string)> sticky)
    {
        if (doc.Pinned is not null)
        {
            doc.Branch = Branch.Pinned;
            return doc.Pinned;
        }

        var name = doc.Default!;
        if (name == RootSuiteId)
        {
            doc.Branch = Branch.Plain;
            return name;
        }

        if (sticky.Contains((doc.Root, name)))
        {
            doc.Branch = Branch.Prefixed;
            return $"{doc.Root.Leaf}-{name}";
        }

        if (owner[name] == doc.Root)
        {
            doc.Branch = Branch.Plain;
            return name;
        }

        if (doc.Root.Leaf is not null)
        {
            doc.Branch = Branch.Prefixed;
            return $"{doc.Root.Leaf}-{name}";
        }

        // A leafless root (the repository root) that doesn't own the name merges into the owner's suite.
        doc.Branch = Branch.LeaflessMerge;
        return name;
    }

    /// <summary>Roots with a folder name before the leafless root, then the lowest order.</summary>
    private static DocRoot? Pick(IEnumerable<DocRoot> candidates) =>
        candidates.OrderBy(r => r.Leaf is null ? 1 : 0).ThenBy(r => r.Order).FirstOrDefault();

    private static List<string> Notes(
        List<Doc> docs,
        Dictionary<string, DocRoot?> owner,
        HashSet<(DocRoot, string)> sticky,
        IReadOnlyDictionary<string, string> previousAssignment,
        IReadOnlyDictionary<string, string?> previousPrefixOf)
    {
        bool Changed(Doc d) => !previousAssignment.TryGetValue(d.Path, out var prev) || prev != d.Final;

        var notes = new List<string>();
        var finals = docs.Select(d => d.Final).ToHashSet(StringComparer.Ordinal);

        foreach (var suite in docs.GroupBy(d => d.Final, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var members = suite.ToList();
            var prefixed = members.Where(d => d.Branch == Branch.Prefixed).ToList();
            var leafless = members.Where(d => d.Branch == Branch.LeaflessMerge).ToList();

            // A prefixed name meeting another suite name: documents from another root, or pinned or plain documents.
            var prefixMerge = prefixed.Count > 0
                && (members.Any(d => d.Branch != Branch.Prefixed) || prefixed.Select(d => d.Root).Distinct().Count() > 1);

            if (prefixMerge || leafless.Count > 0)
            {
                var involved = prefixMerge ? members : leafless;
                if (involved.Any(Changed))
                {
                    var folders = members.Where(d => d.Branch != Branch.Pinned).Select(d => d.Root).Distinct()
                        .OrderBy(r => r.Order).Select(Display).ToList();
                    if (members.Any(d => d.Branch == Branch.Pinned))
                    {
                        folders.Add("documents pinned to it");
                    }

                    notes.Add($"suite '{suite.Key}' merges documents from {string.Join(" and ", folders)}");
                }

                continue;
            }

            if (prefixed.Count > 0 && prefixed.Any(Changed))
            {
                var name = prefixed[0].Default!;
                var from = string.Join(" and ", prefixed.Select(d => d.Root).Distinct().OrderBy(r => r.Order).Select(Display));
                var stays = owner.TryGetValue(name, out var o) && o is not null ? $" ({name} stays with {Display(o)})" : "";
                notes.Add($"suite '{name}' also found in {from}; its documents are in suite {suite.Key}{stays}");
            }
        }

        // Kept prefix: sticky this run, the old index had the plain suite, and this run leaves it with no documents.
        foreach (var (root, name) in sticky.OrderBy(s => s.Item2, StringComparer.Ordinal).ThenBy(s => s.Item1.Order))
        {
            var hadPlain = previousPrefixOf.ContainsKey(name) || previousAssignment.Values.Contains(name, StringComparer.Ordinal);
            if (hadPlain && !finals.Contains(name))
            {
                notes.Add($"suite {root.Leaf}-{name} keeps its name; '{name}' no longer has documents. Pin with group_overrides to rename it");
            }
        }

        return notes;
    }

    private static string Display(DocRoot root) => root.RelativePrefix.Length == 0 ? "./" : root.RelativePrefix;

    private static string? Pinned(DiscoveredDoc doc, IReadOnlyDictionary<string, string> groupOverrides, List<string> errors)
    {
        // 1. Frontmatter override (highest priority).
        if (!string.IsNullOrEmpty(doc.FrontmatterSuite))
        {
            if (!DocSuiteEntry.IdRegex.IsMatch(doc.FrontmatterSuite))
            {
                errors.Add(
                    $"Invalid suite identifier in frontmatter of '{doc.RelativePath}': '{doc.FrontmatterSuite}'. " +
                    $"Suite IDs must match {DocSuiteEntry.IdRegex} (no slashes, spaces, or leading dot/dash).");
                // Fall through to defaults rather than failing the whole resolve.
            }
            else
            {
                return doc.FrontmatterSuite;
            }
        }

        // 2. Config override (per-path map).
        return groupOverrides.TryGetValue(doc.RelativePath, out var configuredId) ? configuredId : null;
    }

    /// <summary>3. Directory-based default: first segment beneath the containing root, or <c>_root</c>.</summary>
    private static string DirectoryDefault(string relativePath, string rootPrefix)
    {
        var beneathRoot = StripPrefix(relativePath, rootPrefix);
        var firstSlash = beneathRoot.IndexOf('/');
        if (firstSlash < 0)
        {
            // Document lives directly in the root → root fallback.
            return RootSuiteId;
        }

        var firstSegment = beneathRoot.Substring(0, firstSlash);
        if (string.IsNullOrEmpty(firstSegment))
        {
            return RootSuiteId;
        }

        return Sanitize(firstSegment);
    }

    private static string StripPrefix(string relativePath, string prefix)
    {
        if (string.IsNullOrEmpty(prefix)) return relativePath;
        return relativePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? relativePath.Substring(prefix.Length)
            : relativePath;
    }

    private static string Sanitize(string segment)
    {
        // Replace any path separators with '.' for nested joins.
        var sanitized = segment.Replace('/', '.').Replace('\\', '.');
        return sanitized.Trim('.');
    }

    private enum Branch { Pinned, Plain, Prefixed, LeaflessMerge }

    private sealed class Doc(string path, string? pinned, string? dflt, DocRoot root)
    {
        public string Path { get; } = path;
        public string? Pinned { get; } = pinned;
        public string? Default { get; } = dflt;
        public DocRoot Root { get; } = root;
        public string Final { get; set; } = "";
        public Branch Branch { get; set; }
    }
}

/// <summary>
/// One discovered document fed into <see cref="SuiteResolver"/>.
/// </summary>
public readonly record struct DiscoveredDoc(
    string RelativePath,
    string? FrontmatterSuite = null,
    bool? FrontmatterAnalyze = null);

/// <summary>
/// Result of <see cref="SuiteResolver.Resolve(IReadOnlyList{DiscoveredDoc}, SourceConfig)"/>.
/// </summary>
public sealed class ResolutionResult
{
    public ResolutionResult(
        IReadOnlyDictionary<string, string> assignments,
        IReadOnlyList<string> errors,
        IReadOnlyList<string>? notes = null,
        IReadOnlyDictionary<string, string>? prefixOf = null)
    {
        Assignments = assignments;
        Errors = errors;
        Notes = notes ?? [];
        PrefixOf = prefixOf ?? new Dictionary<string, string>();
    }

    /// <summary>Doc-relative-path → resolved suite ID.</summary>
    public IReadOnlyDictionary<string, string> Assignments { get; }

    /// <summary>Frontmatter-rejection messages. Non-empty when callers should warn.</summary>
    public IReadOnlyList<string> Errors { get; }

    /// <summary>Spec 106: clash, cross-root merge and kept-prefix notes, each only in the run where it first applies.</summary>
    public IReadOnlyList<string> Notes { get; }

    /// <summary>Spec 106: prefixed suite ID → the plain name it was derived from (the manifest's <c>prefix_of</c>).</summary>
    public IReadOnlyDictionary<string, string> PrefixOf { get; }
}

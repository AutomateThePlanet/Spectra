using System.Text;
using Spectra.Core.Coverage;
using Spectra.Core.Models.Config;
using Spectra.Core.Models.Index;

namespace Spectra.Core.Source;

/// <summary>
/// Spec 106: one documentation folder SPECTRA reads source documents from.
/// </summary>
/// <param name="Configured">The entry as written in the configuration (for messages and <c>spectra config</c>).</param>
/// <param name="RelativePrefix">Repo-relative, <c>/</c>-separated, with a trailing <c>/</c>; empty for the repository
/// root. A root outside the repository keeps its <c>../</c> segments.</param>
/// <param name="FullPath">Absolute path without a trailing separator.</param>
/// <param name="Leaf">The last path segment sanitised to <see cref="DocSuiteEntry.IdRegex"/> (the suite clash prefix);
/// null for the repository root.</param>
/// <param name="Exists">Whether the folder exists.</param>
/// <param name="Order">Position in <see cref="DocRootSet.Roots"/>; the precedence for bare refs and the clash fallback.</param>
public sealed record DocRoot(string Configured, string RelativePrefix, string FullPath, string? Leaf, bool Exists, int Order);

/// <summary>
/// Spec 106: the ordered, normalised, de-duplicated documentation roots of a workspace, resolved once per command from
/// <c>source.local_dirs</c> (when non-empty) or <c>source.local_dir</c>. Every feature reads roots from here.
/// </summary>
public sealed class DocRootSet
{
    private const string DefaultLocalDir = "docs/";

    private DocRootSet(string repoRoot, IReadOnlyList<DocRoot> roots, bool usesList, IReadOnlyList<string> notes)
    {
        RepoRoot = repoRoot;
        Roots = roots;
        UsesList = usesList;
        Notes = notes;
    }

    /// <summary>The repository root, full path without a trailing separator.</summary>
    public string RepoRoot { get; }

    /// <summary>The roots in configured order. Never empty.</summary>
    public IReadOnlyList<DocRoot> Roots { get; }

    /// <summary>The first root: the legacy <c>_index.md</c> location and <c>init</c>'s folder.</summary>
    public DocRoot Primary => Roots[0];

    /// <summary>True when the roots came from a non-empty <c>source.local_dirs</c>. Gates the multi-root warnings.</summary>
    public bool UsesList { get; }

    /// <summary>Roots whose folder doesn't exist.</summary>
    public IReadOnlyList<DocRoot> Missing => Roots.Where(r => !r.Exists).ToList();

    /// <summary>Notes found while building the set (an entry listed more than once).</summary>
    public IReadOnlyList<string> Notes { get; }

    /// <summary>The roots' full paths in order: the input to <see cref="SourceRefResolver"/>.</summary>
    public IReadOnlyList<string> FullPaths => Roots.Select(r => r.FullPath).ToList();

    /// <summary>
    /// The messages a command forwards once per run: missing roots and duplicate entries. Empty unless
    /// <see cref="UsesList"/>, so a single-root workspace prints exactly what it printed before (FR-019, FR-023).
    /// </summary>
    public IReadOnlyList<string> Warnings => UsesList
        ? Missing.Select(r => $"documentation folder '{r.Configured}' does not exist; skipped").Concat(Notes).ToList()
        : [];

    /// <summary>Builds the root set for <paramref name="repoRoot"/> from <paramref name="config"/>.</summary>
    public static DocRootSet Create(string repoRoot, SourceConfig? config)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repoRoot));

        var list = config?.LocalDirs?.Where(d => d is not null).ToList();
        var usesList = list is { Count: > 0 };
        IReadOnlyList<string> entries = usesList
            ? list!
            : [string.IsNullOrWhiteSpace(config?.LocalDir) ? DefaultLocalDir : config!.LocalDir];

        var roots = new List<DocRoot>();
        var notes = new List<string>();
        var seen = new HashSet<string>(SourceRefResolver.PathComparer);
        foreach (var entry in entries)
        {
            var fullPath = FullPathOf(root, entry);
            if (!seen.Add(fullPath))
            {
                notes.Add($"documentation folder '{entry}' is listed more than once");
                continue;
            }

            var relative = RelativePrefixOf(root, fullPath);
            roots.Add(new DocRoot(entry, relative, fullPath, LeafOf(relative), Directory.Exists(fullPath), roots.Count));
        }

        return new DocRootSet(root, roots, usesList, notes);
    }

    /// <summary>The normalised spelling of a folder entry, for comparing entries (separators, <c>./</c>, trailing slash).</summary>
    public static string Normalize(string entry)
    {
        var s = (entry ?? string.Empty).Trim().Replace('\\', '/');
        while (s.StartsWith("./", StringComparison.Ordinal))
        {
            s = s[2..];
        }

        s = s.TrimEnd('/');
        return s is "" or "." ? "." : s;
    }

    /// <summary>The most specific root whose folder contains <paramref name="fullPath"/>, or null.</summary>
    public DocRoot? ContainingRoot(string fullPath)
    {
        DocRoot? best = null;
        foreach (var r in Roots)
        {
            if (IsUnder(fullPath, r.FullPath) && (best is null || r.FullPath.Length > best.FullPath.Length))
            {
                best = r;
            }
        }

        return best;
    }

    /// <summary><see cref="ContainingRoot"/> for a repo-relative path (either separator).</summary>
    public DocRoot? ContainingRootOfRelative(string repoRelativePath) =>
        ContainingRoot(Path.GetFullPath(Path.Combine(RepoRoot, repoRelativePath.Replace('\\', '/'))));

    private static string FullPathOf(string repoRoot, string entry)
    {
        var normalized = Normalize(entry);
        var combined = normalized == "." ? repoRoot
            : Path.IsPathRooted(normalized) ? normalized
            : Path.Combine(repoRoot, normalized);
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(combined));
    }

    private static string RelativePrefixOf(string repoRoot, string fullPath)
    {
        if (SourceRefResolver.PathComparer.Equals(fullPath, repoRoot))
        {
            return string.Empty;
        }

        return Path.GetRelativePath(repoRoot, fullPath).Replace('\\', '/').TrimEnd('/') + "/";
    }

    private static string? LeafOf(string relativePrefix)
    {
        var trimmed = relativePrefix.TrimEnd('/');
        if (trimmed.Length == 0)
        {
            return null;
        }

        var segment = trimmed[(trimmed.LastIndexOf('/') + 1)..];
        var sb = new StringBuilder(segment.Length);
        foreach (var c in segment)
        {
            sb.Append(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '-');
        }

        var leaf = sb.ToString().TrimStart('.', '-');
        return leaf.Length > 0 && DocSuiteEntry.IdRegex.IsMatch(leaf) ? leaf : null;
    }

    private static bool IsUnder(string fullPath, string root)
    {
        var comparison = SourceRefResolver.PathComparer == StringComparer.Ordinal
            ? StringComparison.Ordinal
            : StringComparison.OrdinalIgnoreCase;
        return fullPath.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, comparison);
    }
}

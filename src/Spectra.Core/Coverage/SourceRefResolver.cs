namespace Spectra.Core.Coverage;

/// <summary>
/// Resolves a test's <c>source_refs</c> to documentation files (Spec 078). Model-free and deterministic;
/// never throws. The only I/O is <see cref="File.Exists(string)"/>.
/// </summary>
/// <remarks>
/// Per ref: strip the <c>#fragment</c> and normalise separators; then try, in order, a fully-qualified path
/// under the repo root, the ref relative to the repo root, and the ref relative to each configured documentation
/// root in order (legacy bare refs such as <c>file.md</c>; Spec 106: several roots). A candidate resolves only when
/// it is an existing file under an allowed root: the repo root or one of the documentation roots. A documentation
/// root is allowed even when it lies outside the repository (Spec 080 A2, e.g. <c>../product-docs/docs</c>). When the
/// repo-relative candidate doesn't exist and two or more roots hold the file, the first root wins and the choice is
/// recorded in <see cref="SourceRefResolution.Ambiguities"/>.
/// </remarks>
public sealed class SourceRefResolver
{
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>
    /// Spec 102 (F2): the one rule for whether two resolved paths name one file — ordinal on Linux, case-insensitive
    /// elsewhere. <see cref="Resolve"/> deduplicates <see cref="SourceRefResolution.DistinctFullPaths"/> with it, and a
    /// caller that groups <see cref="SourceRefResolution.Resolved"/> by file must use it too (a ref keeps its own casing).
    /// </summary>
    public static StringComparer PathComparer { get; } =
        PathComparison == StringComparison.Ordinal ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    private readonly string _repoRoot;
    private readonly IReadOnlyList<string> _sourceDirs;

    /// <summary>Spec 106: resolves against the repository and every documentation root, in order.</summary>
    /// <param name="repoRoot">The repository root.</param>
    /// <param name="sourceDirs">The documentation roots in configured order (repo-relative or absolute); at least
    /// one (<see cref="Spectra.Core.Source.DocRootSet.FullPaths"/>).</param>
    public SourceRefResolver(string repoRoot, IReadOnlyList<string> sourceDirs)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentNullException.ThrowIfNull(sourceDirs);
        if (sourceDirs.Count == 0 || sourceDirs.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("At least one non-blank documentation root is required.", nameof(sourceDirs));
        }

        _repoRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repoRoot));
        _sourceDirs = sourceDirs
            .Select(d => Path.GetFullPath(Path.IsPathRooted(d) ? d : Path.Combine(_repoRoot, d)))
            .Distinct(PathComparer)
            .ToList();
    }

    /// <summary>A resolver over one documentation root (the pre-106 shape).</summary>
    public SourceRefResolver(string repoRoot, string sourceDir)
        : this(repoRoot, [sourceDir])
    {
    }

    /// <summary>The repository root, full path without a trailing separator.</summary>
    public string RepoRoot => _repoRoot;

    /// <summary>The documentation roots in order, full paths.</summary>
    public IReadOnlyList<string> SourceDirs => _sourceDirs;

    /// <summary>Whether <paramref name="fullPath"/> is under the repo root or a documentation root.</summary>
    public bool IsUnderAllowedRoots(string fullPath) => IsUnderAllowedRoot(fullPath);

    /// <summary>
    /// Spec 106: the most specific documentation root that contains <paramref name="fullPath"/>, or null when it is
    /// under none. A bare ref is written relative to this root.
    /// </summary>
    public string? ContainingSourceDir(string fullPath) =>
        _sourceDirs.Where(d => IsUnder(fullPath, d)).MaxBy(d => Path.TrimEndingDirectorySeparator(d).Length);

    /// <summary>
    /// Spec 086: the places <see cref="Resolve"/> looks for <paramref name="sourceRef"/>'s file, in the same order — a
    /// fully-qualified path; or the repo-relative path, then one fallback per documentation root (Spec 106) that names
    /// a different path. Only candidates under an allowed root are listed; an empty ref, or a ref that climbs out of
    /// every allowed root, has none.
    /// </summary>
    public IReadOnlyList<RefLocation> CandidateLocations(string sourceRef)
    {
        var path = SourceRefNormalizer.StripFragment(sourceRef ?? string.Empty).Trim().Replace('\\', '/');
        if (path.Length == 0)
        {
            return [];
        }

        if (Path.IsPathFullyQualified(path))
        {
            var full = FullPathOrNull(path);
            if (full is not null && IsUnderAllowedRoot(full))
            {
                return [new RefLocation(full, RefLocationKind.Absolute)];
            }
        }

        var relative = path.TrimStart('/');
        var repoCandidate = relative.Length == 0 ? null : FullPathOrNull(Path.Combine(_repoRoot, relative));
        if (repoCandidate is null || !IsUnderAllowedRoot(repoCandidate))
        {
            return [];
        }

        var locations = new List<RefLocation> { new(repoCandidate, RefLocationKind.RepoRelative) };
        foreach (var sourceDir in _sourceDirs)
        {
            var sourceCandidate = FullPathOrNull(Path.Combine(sourceDir, relative));
            if (sourceCandidate is not null && IsUnderAllowedRoot(sourceCandidate)
                && !locations.Any(l => string.Equals(l.FullPath, sourceCandidate, PathComparison)))
            {
                locations.Add(new RefLocation(sourceCandidate, RefLocationKind.SourceDirRelative, sourceDir));
            }
        }

        return locations;
    }

    public SourceRefResolution Resolve(IEnumerable<string> refs)
    {
        ArgumentNullException.ThrowIfNull(refs);

        var resolved = new List<ResolvedSourceRef>();
        var missing = new List<MissingSourceRef>();
        var ambiguities = new List<SourceRefAmbiguity>();

        foreach (var sourceRef in refs)
        {
            var outcome = ResolveOne(sourceRef ?? string.Empty, ambiguities);
            if (outcome.Resolved is not null)
            {
                resolved.Add(outcome.Resolved);
            }
            else
            {
                missing.Add(new MissingSourceRef(sourceRef ?? string.Empty, outcome.Reason));
            }
        }

        var distinct = resolved.Select(r => r.FullPath).Distinct(PathComparer).ToList();

        return new SourceRefResolution(resolved, missing, distinct) { Ambiguities = ambiguities };
    }

    private (ResolvedSourceRef? Resolved, MissingReason Reason) ResolveOne(string sourceRef, List<SourceRefAmbiguity> ambiguities)
    {
        var path = SourceRefNormalizer.StripFragment(sourceRef).Trim().Replace('\\', '/');
        if (path.Length == 0)
        {
            return (null, MissingReason.Empty);
        }

        // 1. Fully-qualified path (e.g. C:/repo/docs/a.md, or /abs on Unix) under an allowed root.
        var existsOutsideRoots = false;
        if (Path.IsPathFullyQualified(path))
        {
            if (TryFile(path) is { } absolute)
            {
                return (Resolved(sourceRef, absolute), MissingReason.NotFound);
            }

            var full = FullPathOrNull(path);
            if (full is not null && IsUnderAllowedRoot(full))
            {
                return (null, MissingReason.NotFound);
            }

            // On Unix "/docs/a.md" is also fully qualified, so it falls through to the repo-relative reading below;
            // if that finds nothing either, a real file outside both roots is reported as such, not as missing.
            existsOutsideRoots = full is not null && File.Exists(full);
        }

        var relative = path.TrimStart('/');
        if (relative.Length == 0)
        {
            return (null, MissingReason.Empty);
        }

        // A repo-relative ref that climbs out of every allowed root never resolves, even via the fallback.
        var repoCandidate = FullPathOrNull(Path.Combine(_repoRoot, relative));
        if (repoCandidate is null || !IsUnderAllowedRoot(repoCandidate))
        {
            return (null, MissingReason.OutsideAllowedRoots);
        }

        // 2. Relative to the repo root (the default generation profile writes docs/<file>.md#<Section>); a hit wins
        //    without a note.
        // 3. Legacy fallback: relative to each documentation root in order (bare refs such as file.md). Spec 106: when
        //    two or more roots hold the file, the first wins and the choice is recorded.
        var found = TryFile(repoCandidate);
        if (found is null)
        {
            var hits = _sourceDirs
                .Select(d => TryFile(Path.Combine(d, relative)))
                .OfType<string>()
                .Distinct(PathComparer)
                .ToList();
            found = hits.FirstOrDefault();
            if (hits.Count > 1)
            {
                ambiguities.Add(new SourceRefAmbiguity(sourceRef, hits[0], hits));
            }
        }

        return found is null
            ? (null, existsOutsideRoots ? MissingReason.OutsideAllowedRoots : MissingReason.NotFound)
            : (Resolved(sourceRef, found), MissingReason.NotFound);
    }

    private ResolvedSourceRef Resolved(string sourceRef, string fullPath) =>
        new(sourceRef, Path.GetRelativePath(_repoRoot, fullPath).Replace('\\', '/'), fullPath);

    /// <summary>The candidate's full path when it is an existing file under an allowed root; otherwise null.</summary>
    private string? TryFile(string candidate)
    {
        var full = FullPathOrNull(candidate);
        return full is not null && IsUnderAllowedRoot(full) && File.Exists(full) ? full : null;
    }

    private static string? FullPathOrNull(string candidate)
    {
        try
        {
            return Path.GetFullPath(candidate);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private bool IsUnderAllowedRoot(string fullPath) =>
        IsUnder(fullPath, _repoRoot) || _sourceDirs.Any(d => IsUnder(fullPath, d));

    private static bool IsUnder(string fullPath, string root) =>
        fullPath.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, PathComparison);
}

/// <summary>Spec 086: how a ref's path was interpreted at one candidate location.</summary>
public enum RefLocationKind
{
    Absolute,
    RepoRelative,
    SourceDirRelative
}

/// <summary>Spec 086: one place a ref's file was looked for.</summary>
/// <param name="FullPath">The candidate file.</param>
/// <param name="Kind">How the ref's path was read.</param>
/// <param name="SourceDir">Spec 106: for <see cref="RefLocationKind.SourceDirRelative"/>, the documentation root
/// (full path) the ref was read against; null otherwise.</param>
public sealed record RefLocation(string FullPath, RefLocationKind Kind, string? SourceDir = null);

/// <summary>Result of resolving a set of source refs.</summary>
/// <param name="Resolved">Refs that resolved to an existing file, in input order.</param>
/// <param name="Missing">Refs that did not resolve, in input order.</param>
/// <param name="DistinctFullPaths">Resolved files, deduplicated by full path.</param>
public sealed record SourceRefResolution(
    IReadOnlyList<ResolvedSourceRef> Resolved,
    IReadOnlyList<MissingSourceRef> Missing,
    IReadOnlyList<string> DistinctFullPaths)
{
    public bool AnyResolved => Resolved.Count > 0;

    /// <summary>
    /// Spec 106: bare refs that two or more documentation roots could satisfy (and the repo-relative reading couldn't);
    /// each resolved to the first root. Empty with one root.
    /// </summary>
    public IReadOnlyList<SourceRefAmbiguity> Ambiguities { get; init; } = [];
}

/// <summary>Spec 106: a bare ref found in several documentation roots.</summary>
/// <param name="Ref">The ref exactly as written in the test.</param>
/// <param name="ChosenFullPath">The file it resolved to (in the first listed root that has it).</param>
/// <param name="Candidates">Every matching file, in root order (the chosen one first).</param>
public sealed record SourceRefAmbiguity(string Ref, string ChosenFullPath, IReadOnlyList<string> Candidates)
{
    /// <summary>The one-line note commands print, with repo-relative paths.</summary>
    public string Note(string repoRoot)
    {
        string Rel(string p) => Path.GetRelativePath(repoRoot, p).Replace('\\', '/');
        var others = Candidates.Where(c => !string.Equals(c, ChosenFullPath, StringComparison.Ordinal)).Select(Rel);
        return $"source ref '{Ref}' matches {Candidates.Count} documentation folders; using {Rel(ChosenFullPath)} (also: {string.Join(", ", others)})";
    }
}

/// <param name="Ref">The ref exactly as written in the test.</param>
/// <param name="RelativePath">Repo-relative path with <c>/</c> separators.</param>
/// <param name="FullPath">Absolute path of the file.</param>
public sealed record ResolvedSourceRef(string Ref, string RelativePath, string FullPath);

/// <param name="Ref">The ref exactly as written in the test.</param>
public sealed record MissingSourceRef(string Ref, MissingReason Reason);

public enum MissingReason
{
    /// <summary>Nothing left after stripping the fragment (e.g. <c>""</c> or <c>#Section</c>).</summary>
    Empty,
    /// <summary>No candidate file exists under the repository or any documentation root.</summary>
    NotFound,
    /// <summary>The ref lies outside the repository and every documentation root (Spec 080 A2).</summary>
    OutsideAllowedRoots
}

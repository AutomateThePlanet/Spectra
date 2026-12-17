using System.Text.RegularExpressions;
using Spectra.Core.Coverage;
using Spectra.Core.Models.Config;
using Spectra.Core.Source;

namespace Spectra.CLI.Source;

/// <summary>
/// Discovers source documentation files in every documentation root (Spec 106: <c>source.local_dirs</c>, or the single
/// <c>source.local_dir</c>).
/// </summary>
public sealed class SourceDiscovery
{
    /// <summary>
    /// Spec 106: SPECTRA's own output folders (repo-relative) that are never documentation, even when a root such as
    /// <c>.</c> contains them. The doc-index folder is added from the source config.
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultOutputDirs = ["test-cases/", "docs/criteria/"];

    private readonly SourceConfig _config;
    private readonly IReadOnlyList<string> _outputDirs;

    public SourceDiscovery(SourceConfig? config = null, IReadOnlyList<string>? outputDirs = null)
    {
        _config = config ?? new SourceConfig();
        _outputDirs = outputDirs ?? DefaultOutputDirs;
    }

    /// <summary>The output folders for a loaded config: its tests dir, criteria dir and doc-index dir.</summary>
    public static IReadOnlyList<string> OutputDirsOf(SpectraConfig config) =>
    [
        string.IsNullOrWhiteSpace(config.Tests?.Dir) ? "test-cases/" : config.Tests.Dir,
        string.IsNullOrWhiteSpace(config.Coverage?.CriteriaDir) ? "docs/criteria/" : config.Coverage.CriteriaDir,
    ];

    /// <summary>
    /// Discovers all source files matching the configuration, root by root in configured order; a file under two
    /// nested roots is returned once (the first walk that reaches it).
    /// </summary>
    public IEnumerable<string> Discover(string basePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(basePath);

        if (!Directory.Exists(basePath))
        {
            yield break;
        }

        var includePatterns = _config.IncludePatterns.Select(CreateGlobRegex).ToList();
        var excludePatterns = _config.ExcludePatterns.Select(CreateGlobRegex).ToList();

        var roots = DocRootSet.Create(basePath, _config);
        var skipped = SkippedFolders(roots.RepoRoot);
        var seen = new HashSet<string>(SourceRefResolver.PathComparer);

        foreach (var root in roots.Roots)
        {
            if (!root.Exists)
            {
                continue;
            }

            foreach (var file in EnumerateFilesRecursively(root.FullPath, skipped))
            {
                if (!seen.Add(Path.GetFullPath(file)))
                {
                    continue;
                }

                var relativePath = Path.GetRelativePath(basePath, file).Replace('\\', '/');

                if (ShouldInclude(relativePath, includePatterns, excludePatterns))
                {
                    yield return file;
                }
            }
        }
    }

    /// <summary>
    /// Discovers files and returns relative paths.
    /// </summary>
    public IEnumerable<(string AbsolutePath, string RelativePath)> DiscoverWithRelativePaths(string basePath)
    {
        foreach (var absolutePath in Discover(basePath))
        {
            var relativePath = Path.GetRelativePath(basePath, absolutePath).Replace('\\', '/');
            yield return (absolutePath, relativePath);
        }
    }

    private HashSet<string> SkippedFolders(string repoRoot)
    {
        var docIndexDir = string.IsNullOrWhiteSpace(_config.DocIndexDir) ? "docs/_index" : _config.DocIndexDir;
        var set = new HashSet<string>(SourceRefResolver.PathComparer);
        foreach (var dir in _outputDirs.Append(docIndexDir))
        {
            if (string.IsNullOrWhiteSpace(dir))
            {
                continue;
            }

            var full = Path.IsPathRooted(dir) ? dir : Path.Combine(repoRoot, dir);
            set.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(full)));
        }

        return set;
    }

    private static IEnumerable<string> EnumerateFilesRecursively(string path, HashSet<string> skipped)
    {
        foreach (var file in Directory.EnumerateFiles(path))
        {
            yield return file;
        }

        foreach (var directory in Directory.EnumerateDirectories(path))
        {
            // Skip hidden directories (.spectra, .execution, .git, …) and SPECTRA's own output folders.
            if (Path.GetFileName(directory).StartsWith('.')
                || skipped.Contains(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory))))
            {
                continue;
            }

            foreach (var file in EnumerateFilesRecursively(directory, skipped))
            {
                yield return file;
            }
        }
    }

    private static bool ShouldInclude(string path, List<Regex> includePatterns, List<Regex> excludePatterns)
    {
        // Check if path matches any exclude pattern
        foreach (var exclude in excludePatterns)
        {
            if (exclude.IsMatch(path))
            {
                return false;
            }
        }

        // Check if path matches any include pattern
        foreach (var include in includePatterns)
        {
            if (include.IsMatch(path))
            {
                return true;
            }
        }

        return false;
    }

    private static Regex CreateGlobRegex(string pattern)
    {
        // Convert glob pattern to regex. Spec 106: a leading **/ also matches zero folders, so a repository-root
        // documentation folder (.) finds its top-level files. Every other repo-relative path has at least one folder,
        // so nothing else changes.
        var escaped = Regex.Escape(pattern);
        var leadingAnyDir = escaped.StartsWith(@"\*\*/", StringComparison.Ordinal);
        if (leadingAnyDir)
        {
            escaped = escaped[5..];
        }

        var regexPattern = "^" + (leadingAnyDir ? "(?:.*/)?" : "") + escaped
            .Replace(@"\*\*", ".*")
            .Replace(@"\*", "[^/]*")
            .Replace(@"\?", ".")
            + "$";

        return new Regex(regexPattern, RegexOptions.IgnoreCase | RegexOptions.Compiled);
    }
}

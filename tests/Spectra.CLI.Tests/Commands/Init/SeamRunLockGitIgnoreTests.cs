using Spectra.CLI.Commands.Init;
using Spectra.CLI.Tests.TestFixtures;

namespace Spectra.CLI.Tests.Commands.Init;

/// <summary>
/// The seam run's lock file (<c>.spectra/seam-run.lock</c>) is workspace-local scratch: it is in the shared pattern list,
/// `spectra init` ignores it, `update-skills` offers it once to an older workspace and never re-adds it after removal,
/// and SPECTRA's own .gitignore carries it.
/// </summary>
[Collection(CriteriaCommandsCollection.Name)]
public sealed class SeamRunLockGitIgnoreTests : IDisposable
{
    private const string Entry = ".spectra/seam-run.lock";

    private readonly BaselineTestWorkspace _ws = new(writeConfig: false);

    public SeamRunLockGitIgnoreTests() => _ws.InitWithRealTemplateAsync().GetAwaiter().GetResult();

    public void Dispose() => _ws.Dispose();

    private string GitIgnorePath => _ws.PathOf(".gitignore");

    private static string[] SplitLines(string text) => text.Replace("\r\n", "\n").Split('\n');

    private int EntryLines() => SplitLines(File.ReadAllText(GitIgnorePath)).Count(l => l.Trim() == Entry);

    private void RemoveEntryAndMarkers() =>
        File.WriteAllText(GitIgnorePath, string.Concat(SplitLines(File.ReadAllText(GitIgnorePath))
            .Where(l => l.Trim() != Entry && !l.StartsWith(SpectraGitIgnore.MarkerPrefix, StringComparison.Ordinal))
            .Select(l => l + "\n")).TrimEnd('\n') + "\n");

    private async Task UpdateSkillsAsync()
    {
        var (exit, _, error) = await _ws.RunAsync("update-skills");
        Assert.True(exit == 0, error);
    }

    [Fact]
    public void Patterns_IncludeTheSeamRunLock() => Assert.Contains(Entry, SpectraGitIgnore.Patterns);

    [Fact]
    public void TheRealInit_GitignoresTheLock_AndRecordsItAsOffered()
    {
        Assert.Equal(1, EntryLines());
        Assert.Contains(Entry, SpectraGitIgnore.Marked(SplitLines(File.ReadAllText(GitIgnorePath))));
    }

    [Fact]
    public async Task UpdateSkills_OffersItOnceToAnOlderWorkspace()
    {
        RemoveEntryAndMarkers();

        await UpdateSkillsAsync();
        Assert.Equal(1, EntryLines());

        await UpdateSkillsAsync();
        Assert.Equal(1, EntryLines());
    }

    [Fact]
    public void SpectrasOwnGitIgnore_IgnoresTheLock()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Spectra.sln")) && !File.Exists(Path.Combine(dir, "Spectra.slnx")))
        {
            dir = Path.GetDirectoryName(dir);
        }

        Assert.NotNull(dir);
        Assert.Contains(SplitLines(File.ReadAllText(Path.Combine(dir!, ".gitignore"))), l => l.Trim() == Entry);
    }
}

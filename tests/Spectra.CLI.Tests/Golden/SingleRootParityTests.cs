using System.Security.Cryptography;
using System.Text;
using Spectra.CLI.Tests.TestFixtures;

namespace Spectra.CLI.Tests.Golden;

/// <summary>
/// Spec 106 (FR-023, SC-002): a workspace that sets only <c>source.local_dir</c> writes byte-identical files after the
/// multiple-documentation-folders change. Each scenario drives the real CLI on a fresh <c>init</c> workspace and
/// compares every command's exit code, stdout and stderr, plus the files under <c>docs/</c>, <c>test-cases/</c> and
/// <c>.spectra/</c>, with records captured from the code before 106 changed any behaviour.
/// </summary>
/// <remarks>
/// <para>Capture: set <c>SPECTRA_GOLDEN_RECORD</c> to <c>1</c> and run this class (writes <c>Golden/106/</c>). Records
/// hold Windows newlines, so the comparison runs on Windows only; the folder is <c>-text</c> in <c>.gitattributes</c>.</para>
/// <para>Scenarios: the <c>TestFixtures/docs</c> tree through index, criteria ingest, test ingest, critic prompt and
/// source baseline; the archived-folders shape (<c>TestFixtures/with_archived</c>); a single suite large enough to
/// spill over (<c>TestFixtures/large_single_suite</c>, recorded as hashes); and the look-alike case: a single root with a
/// real <c>docs-auth/</c> folder, re-indexed after <c>auth/</c> is created, must still give suite <c>auth</c>.</para>
/// <para>The existing <c>Golden/099</c> and <c>Golden/104</c> suites are part of the same guard.</para>
/// </remarks>
[Collection(CriteriaCommandsCollection.Name)]
public sealed class SingleRootParityTests : IDisposable
{
    private const string RecordVariable = "SPECTRA_GOLDEN_RECORD";
    private readonly List<BaselineTestWorkspace> _workspaces = [];

    public void Dispose()
    {
        foreach (var ws in _workspaces)
        {
            ws.Dispose();
        }
    }

    [WindowsFact]
    public Task FixtureDocs_IndexCriteriaTestsPromptAndBaseline_MatchTheRecord() => RunScenarioAsync("fixture-docs", async (ws, step) =>
    {
        CopyTree(Path.Combine(RepoRoot(), "tests", "TestFixtures", "docs"), ws.PathOf("docs"));
        await step("01-docs-index", ["docs", "index", "--output-format", "json"]);

        File.WriteAllText(ws.PathOf(".spectra/parity-criteria.json"),
            "[{\"text\":\"Users MUST sign in with email and password\",\"rfc2119\":\"MUST\",\"priority\":\"high\"}]");
        await step("02-ingest-criteria", ["ai", "ingest-criteria", "--doc", "docs/features/auth/user-authentication.md",
            "--from", ".spectra/parity-criteria.json", "--output-format", "json"]);

        File.WriteAllText(ws.PathOf(".spectra/parity-tests.json"),
            "[{\"id\":\"TC-301\",\"title\":\"User signs in\",\"priority\":\"high\",\"steps\":[\"Open the login page\",\"Sign in\"],"
            + "\"expected_result\":\"The user is signed in\",\"source_refs\":[\"docs/features/auth/user-authentication.md\"],\"criteria\":[]}]");
        await step("03-ingest-tests", ["ai", "ingest-tests", "auth", "--from", ".spectra/parity-tests.json", "--output-format", "json"]);
        await step("04-compile-critic-prompt", ["ai", "compile-critic-prompt", "--suite", "auth", "--test", "TC-301"]);
        await step("05-source-baseline-init", ["ai", "source-baseline", "--init", "--all-suites", "--output-format", "json"]);
    });

    [WindowsFact]
    public Task ArchivedFolders_Index_MatchesTheRecord() => RunScenarioAsync("with-archived", async (ws, step) =>
    {
        ws.WriteDoc("docs/overview.md", "# Overview\n\nThe product at a glance.\n");
        ws.WriteDoc("docs/active/foo.md", "# Foo\n\n## Usage\n\nFoo MUST be enabled.\n");
        ws.WriteDoc("docs/Old/old1.md", "# Old one\n\nRetired.\n");
        ws.WriteDoc("docs/Old/old2.md", "# Old two\n\nRetired.\n");
        ws.WriteDoc("docs/legacy/x.md", "# Legacy\n\nLegacy text.\n");
        ws.WriteDoc("docs/archive/y.md", "# Archive\n\nArchived text.\n");
        ws.WriteDoc("docs/release-notes/3.0.md", "# 3.0\n\nNotes.\n");
        ws.WriteDoc("docs/release-notes/2.0.md", "# 2.0\n\nNotes.\n");
        await step("01-docs-index", ["docs", "index", "--output-format", "json"]);
        await step("02-docs-list-suites", ["docs", "list-suites", "--output-format", "json"]);
    });

    [WindowsFact]
    public Task LargeSingleSuite_SpillsOverAndMatchesTheRecord() => RunScenarioAsync("large-single-suite", async (ws, step) =>
    {
        var paragraph = string.Concat(Enumerable.Repeat("The billing engine MUST round every amount to the cent. ", 40));
        for (var i = 0; i < 200; i++)
        {
            ws.WriteDoc($"docs/big/topic-{i:D3}.md", $"# Topic {i}\n\n## Rules\n\n{paragraph}\n\n## Notes\n\n{paragraph}\n");
        }

        await step("01-docs-index", ["docs", "index", "--output-format", "json"]);
    }, hashFiles: true);

    [WindowsFact]
    public Task LookAlikeFolder_StaysPlainInASingleRoot() => RunScenarioAsync("look-alike", async (ws, step) =>
    {
        ws.WriteDoc("docs/docs-auth/tokens.md", "# Tokens\n\n## Expiry\n\nTokens MUST expire after one hour.\n");
        await step("01-docs-index", ["docs", "index", "--output-format", "json"]);
        ws.WriteDoc("docs/auth/login.md", "# Login\n\n## Sign in\n\nUsers sign in with email.\n");
        await step("02-docs-index-after-auth", ["docs", "index", "--output-format", "json"]);
        await step("03-docs-list-suites", ["docs", "list-suites", "--output-format", "json"]);
    });

    private async Task RunScenarioAsync(
        string scenario,
        Func<BaselineTestWorkspace, Func<string, string[], Task>, Task> body,
        bool hashFiles = false)
    {
        var ws = new BaselineTestWorkspace(writeConfig: false);
        _workspaces.Add(ws);
        var actual = new SortedDictionary<string, string>(StringComparer.Ordinal);

        async Task Step(string name, string[] args)
        {
            var (exit, stdout, stderr) = await ws.RunAsync(args);
            actual[name + ".txt"] =
                $"# step: {name} spectra {string.Join(' ', args)}\n# exit: {exit}\n## stdout\n{stdout}\n## stderr\n{stderr}\n";
        }

        await Step("00-init", ["init", "--skip-skills", "--output-format", "json"]);
        await body(ws, Step);
        actual["files.txt"] = FileTree(ws.Root, hashFiles);

        var masked = actual.ToDictionary(kv => kv.Key, kv => GoldenMasks.Apply(kv.Value, ws.Root), StringComparer.Ordinal);
        var dir = Path.Combine(GoldenDirectory(), scenario);
        var record = Environment.GetEnvironmentVariable(RecordVariable);
        if (!string.IsNullOrEmpty(record))
        {
            Directory.CreateDirectory(dir);
            foreach (var old in Directory.GetFiles(dir, "*.txt"))
            {
                File.Delete(old);
            }

            foreach (var (name, text) in masked)
            {
                File.WriteAllBytes(Path.Combine(dir, name), Encoding.UTF8.GetBytes(text));
            }

            return;
        }

        var expectedNames = Directory.GetFiles(dir, "*.txt").Select(f => Path.GetFileName(f)!)
            .OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.Equal(expectedNames, masked.Keys.ToList());

        var failures = new List<string>();
        foreach (var name in expectedNames)
        {
            var expected = Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(dir, name)));
            if (!string.Equals(expected, masked[name], StringComparison.Ordinal))
            {
                failures.Add($"{scenario}/{name}:\n{FirstDifference(expected, masked[name])}");
            }
        }

        Assert.True(failures.Count == 0, "single-root output differs from the 106 record:\n\n" + string.Join("\n\n", failures));
    }

    /// <summary>
    /// The files under <c>docs/</c>, <c>test-cases/</c> and <c>.spectra/</c>, sorted ordinally, masks applied. With
    /// <paramref name="hashFiles"/>, each file is a sha256 of its masked text (the large fixture writes 400 files).
    /// </summary>
    private static string FileTree(string root, bool hashFiles)
    {
        var sb = new StringBuilder();
        foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                     .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
                     .Where(f => f.StartsWith("docs/", StringComparison.Ordinal)
                                 || f.StartsWith("test-cases/", StringComparison.Ordinal)
                                 || f.StartsWith(".spectra/", StringComparison.Ordinal))
                     .Where(f => !GoldenMasks.IsRunStatusFile(Path.GetFileName(f)))
                     .OrderBy(f => f, StringComparer.Ordinal))
        {
            var text = GoldenMasks.Apply(File.ReadAllText(Path.Combine(root, file)), root);
            if (hashFiles)
            {
                sb.Append(file).Append(' ').Append(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))).Append('\n');
            }
            else
            {
                sb.Append("### ").Append(file).Append('\n').Append(text).Append("\n### end\n");
            }
        }

        return sb.ToString();
    }

    private static string FirstDifference(string expected, string actual)
    {
        var e = expected.Split('\n');
        var a = actual.Split('\n');
        for (var i = 0; i < Math.Max(e.Length, a.Length); i++)
        {
            var el = i < e.Length ? e[i] : "<missing>";
            var al = i < a.Length ? a[i] : "<missing>";
            if (!string.Equals(el, al, StringComparison.Ordinal))
            {
                return $"  line {i + 1}\n  - expected: {el.Replace("\r", "\\r")}\n  + actual:   {al.Replace("\r", "\\r")}";
            }
        }

        return "  (identical lines, different length)";
    }

    private static void CopyTree(string from, string to)
    {
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, File.ReadAllText(file).Replace("\r\n", "\n"));
        }
    }

    private static string GoldenDirectory() => Path.Combine(RepoRoot(), "tests", "Spectra.CLI.Tests", "Golden", "106");

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, ".git")) && !File.Exists(Path.Combine(dir.FullName, ".git")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("not inside the repository");
    }
}

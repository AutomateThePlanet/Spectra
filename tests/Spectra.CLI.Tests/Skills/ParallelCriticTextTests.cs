using System.Text.RegularExpressions;
using Spectra.CLI.Skills;

namespace Spectra.CLI.Tests.Skills;

/// <summary>
/// Spec 105: the generator and repairer start the critics of a batch in parallel (one message, several Agent calls), capped by
/// <c>generation.critic_parallelism</c>; critics only read, so every write stays with the single ingest. The partial route follows
/// <c>generation.repair</c>. The agents report to the live progress page with <c>progress-note</c>, once at the start and once at
/// the end. These tests pin the instruction text — it is the orchestration.
/// </summary>
public sealed class ParallelCriticTextTests
{
    private static string Agent(string file)
    {
        Assert.True(AgentContent.All.TryGetValue(file, out var content), $"{file} is not bundled");
        return Regex.Replace(content!.Replace("\r\n", "\n"), @"\s+", " ");
    }

    private static string Skill()
    {
        var all = SkillContent.All;
        Assert.True(all.TryGetValue("spectra-generate", out var content), "spectra-generate is not bundled");
        return Regex.Replace(content!.Replace("\r\n", "\n"), @"\s+", " ");
    }

    [Theory]
    [InlineData("spectra-generator.agent.md")]
    [InlineData("spectra-repairer.agent.md")]
    [InlineData("spectra-updater.agent.md")]
    public void TheCriticsOfABatch_AreStartedInParallel_InOneMessage_CappedByTheConfigValue(string file)
    {
        var text = Agent(file);

        Assert.Contains("**in parallel**", text);
        Assert.Contains("one message with one Agent call per id", text);
        Assert.Contains("critic_parallelism", text);
        Assert.Contains("groups of at most that many", text);
        Assert.Contains("4 when it is absent", text);
        Assert.Contains("wait for the whole group", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Critics only read", text);
        // the sequential wording is gone
        Assert.DoesNotContain("one at a time", text);
    }

    [Theory]
    [InlineData("spectra-generator.agent.md")]
    [InlineData("spectra-repairer.agent.md")]
    public void TheVerdicts_AreStillIngested_ByOneCall_AfterTheGroups(string file)
    {
        var text = Agent(file);

        Assert.Contains("spectra ai ingest-verdict --suite <suite> --all --ids <id1>,<id2> --output-format json", text);
        Assert.Contains("never read a verdict file", text);
        Assert.Contains("those retries too in one message", text);
        Assert.Contains("critic: not run", text); // the nesting fallback is unchanged
    }

    [Fact]
    public void TheGenerator_ReadsTheCapFromTheIngestResult_AndStillIngestsBatchesOneAtATime()
    {
        var text = Agent("spectra-generator.agent.md");

        Assert.Contains("a number in the result of your last ingest call", text);
        Assert.Contains("spectra ai ingest-tests <suite> --from .spectra/generated.json", text);
        Assert.Contains("generates one batch", text);
    }

    [Fact]
    public void TheRepairer_ReadsTheCapFromTheUpdateIngestResult_AndRepairsOnlyWhatItWasGiven()
    {
        var text = Agent("spectra-repairer.agent.md");

        Assert.Contains("a number in the result of your last ingest call", text);
        Assert.Contains("**one repair attempt** per test", text);
        Assert.Contains("--keep-baseline", text);
    }

    [Fact]
    public void ThePartialRoute_FollowsTheRepairWord_AndNeverRepairsMissingDocumentDetail()
    {
        var skill = Skill();

        Assert.Contains("`verdict partial <score> <repair>`", skill);
        Assert.Contains("`needs-doc-detail` / `repair-off` → none", skill);
        Assert.Contains("(as `partial`)", skill);
        Assert.Contains("--skip-repair", skill);
        Assert.Contains("`ask` → ask once first", skill);
        Assert.Contains("Needs doc detail (not repaired)", skill);
        Assert.Contains("kept-grounded` includes the `needs-doc-detail` ids", skill);
    }

    [Fact]
    public void TheGenerator_ReportsTheRepairWordOnAPartialLine()
    {
        var text = Agent("spectra-generator.agent.md");

        Assert.Contains("for a `partial` verdict add the entry's `repair` value as a last word", text);
        Assert.Contains("<id> | verdict partial <score> needs-doc-detail", text);
    }

    [Fact]
    public void TheSkillFallback_StartsTheCriticsInParallelToo()
    {
        var skill = Skill();

        Assert.Contains("Start them **in parallel** as the generator does", skill);
        Assert.Contains("generation.critic_parallelism", skill);
        Assert.Contains("one message per group", skill);
        Assert.Contains("only the ingest below writes", skill);
    }

    [Theory]
    [InlineData("spectra-analyst.agent.md", "--step analysis --status started", "--step analysis --status done")]
    [InlineData("spectra-generator.agent.md", "--step generate --status started", "--step generate --status done")]
    [InlineData("spectra-critic.agent.md", "--step critic --test <id> --status started", "--step critic --test <id> --status done --detail \"<verdict> <score>\"")]
    [InlineData("spectra-repairer.agent.md", "--step repair --test <id> --status started --detail \"<the claim being fixed>\"", "--status failed --detail \"<error_code>\"")]
    public void TheAgents_ReportTheStartAndTheEnd_WithProgressNote(string file, string start, string end)
    {
        var text = Agent(file);

        Assert.Contains("spectra ai progress-note", text);
        Assert.Contains(start, text);
        Assert.Contains(end, text);
    }

    [Fact]
    public void TheProgressNote_IsNotAShellLoop_ItIsOneCallPerStartAndEnd()
    {
        foreach (var file in new[] { "spectra-generator.agent.md", "spectra-repairer.agent.md", "spectra-critic.agent.md", "spectra-analyst.agent.md" })
        {
            var text = Agent(file);
            Assert.DoesNotContain("for id in", text);
            Assert.Contains("one Bash call", text);
        }
    }
}

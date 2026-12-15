using System.Text.RegularExpressions;
using Spectra.Core.Models.Config;
using Spectra.Core.Models.Grounding;

namespace Spectra.CLI.Verification;

/// <summary>What to do with a partial verdict (the <c>generation.repair</c> rule).</summary>
/// <param name="Disposition"><see cref="RepairClassifier.Repair"/>, <see cref="RepairClassifier.NeedsDocDetail"/>,
/// <see cref="RepairClassifier.RepairOff"/> or <see cref="RepairClassifier.Ask"/>.</param>
/// <param name="Invented">Unsupported claims the test made up about behaviour — the only ones a repair can fix.</param>
/// <param name="DocDetail">Unsupported claims that are test data, preconditions, environment or exact UI text the
/// document doesn't state — a repair cannot fix them, only the document can.</param>
public sealed record RepairDecision(
    string Disposition, IReadOnlyList<CriticFinding> Invented, IReadOnlyList<CriticFinding> DocDetail)
{
    /// <summary>The reason written to the grounding block (<c>partial_reason</c>) when the test is not repaired.</summary>
    public string? PartialReason => Disposition switch
    {
        RepairClassifier.NeedsDocDetail => RepairClassifier.NeedsDocDetail,
        RepairClassifier.RepairOff => RepairClassifier.RepairOff,
        _ => null
    };

    /// <summary>True when a repair attempt should be made now (or, for <c>ask</c>, after the user agrees).</summary>
    public bool WantsRepair => Disposition is RepairClassifier.Repair or RepairClassifier.Ask;
}

/// <summary>
/// Classifies the unsupported claims of a partial verdict. The critic already lists them as findings; a repair can only
/// fix what the test <i>invented</i> about behaviour. A claim the document simply doesn't state — a test-data value, a
/// precondition, environment setup, the exact wording of a message — cannot be repaired (the repairer has no source for
/// it), so repairing such a test only costs a second round of critics.
///
/// The rule is deliberately conservative: a claim is "document detail" only when it is not <c>hallucinated</c>, its reason
/// shows no contradiction / mismatch / arithmetic error, and it is either about a precondition, test data or environment, or its
/// text says the exact message, wording, label or value is not stated. Everything else counts as invented. A partial
/// without any listed unsupported claim is repaired (nothing says it can't be).
/// </summary>
public static partial class RepairClassifier
{
    public const string Repair = "repair";
    public const string NeedsDocDetail = "needs-doc-detail";
    public const string RepairOff = "repair-off";
    public const string Ask = "ask";

    /// <summary>The reason the user's "no" to an <c>ask</c> writes.</summary>
    public const string RepairDeclined = "repair-declined";

    [GeneratedRegex(@"contradict|conflict|mismatch|does not match|doesn't match|not match|incorrect|wrong|arithmetic|off by|differs|different from|instead of|boundary|invalid|inconsistent|not possible|impossible|opposite", RegexOptions.IgnoreCase)]
    private static partial Regex ContradictionRegex();

    [GeneratedRegex(@"^\s*(pre-?conditions?|prerequisites?|test[\s_-]*data|data|environment|setup|set-up|configuration)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DetailElementRegex();

    [GeneratedRegex(
        @"exact (message|text|wording|label|copy|string|caption|error)"
        + @"|(message|text|wording|label|caption|copy) (is|are|was|were) not (stated|specified|given|documented|mentioned)"
        + @"|not (stated|specified|mentioned|documented|defined|provided|listed|given)\b.{0,60}\b(message|text|wording|label|credential|account|environment|url|username|password|setup|configuration|precondition|test data)"
        + @"|(specific|concrete|sample|example|seeded) (credential|account|user|username|password|url)"
        + @"|test data|sample data|environment|set ?up|pre-?exist|prerequisite|precondition",
        RegexOptions.IgnoreCase)]
    private static partial Regex DetailTextRegex();

    /// <summary>True when the unsupported <paramref name="finding"/> is document detail a repair cannot supply.</summary>
    public static bool IsDocDetail(CriticFinding finding)
    {
        if (finding.Status == FindingStatus.Grounded)
        {
            return false;
        }

        if (finding.Status == FindingStatus.Hallucinated)
        {
            return false; // a clear invention or contradiction
        }

        var reasonAndClaim = $"{finding.Reason} {finding.Claim}";
        if (ContradictionRegex().IsMatch(reasonAndClaim))
        {
            return false;
        }

        return DetailElementRegex().IsMatch(finding.Element) || DetailTextRegex().IsMatch(reasonAndClaim);
    }

    /// <summary>The decision for a partial verdict under <paramref name="mode"/> (<c>auto</c>, <c>ask</c> or <c>off</c>).</summary>
    public static RepairDecision Decide(IReadOnlyList<CriticFinding> findings, string mode)
    {
        var unsupported = findings.Where(f => f.Status != FindingStatus.Grounded).ToList();
        var detail = unsupported.Where(IsDocDetail).ToList();
        var invented = unsupported.Where(f => !IsDocDetail(f)).ToList();

        if (string.Equals(mode, GenerationConfig.RepairOff, StringComparison.OrdinalIgnoreCase))
        {
            return new RepairDecision(RepairOff, invented, detail);
        }

        // Nothing listed: nothing says a repair can't help — keep the historical behaviour.
        if (unsupported.Count == 0 || invented.Count > 0)
        {
            return new RepairDecision(
                string.Equals(mode, GenerationConfig.RepairAsk, StringComparison.OrdinalIgnoreCase) ? Ask : Repair,
                invented, detail);
        }

        return new RepairDecision(NeedsDocDetail, invented, detail);
    }

    /// <summary>The decision for a verdict JSON (null when it is not a partial verdict).</summary>
    public static RepairDecision? DecideForVerdictJson(string verdictJson, string mode)
    {
        var classified = VerdictIngestor.Classify(verdictJson);
        if (!classified.IsSuccess || classified.Result!.Verdict != VerificationVerdict.Partial)
        {
            return null;
        }

        return Decide(classified.Result.Findings, mode);
    }
}

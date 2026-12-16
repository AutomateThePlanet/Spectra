using System.Text.Json.Serialization;

namespace Spectra.Core.Models.Config;

/// <summary>
/// Configuration for test generation.
/// </summary>
public sealed class GenerationConfig
{
    [JsonPropertyName("default_count")]
    public int DefaultCount { get; init; } = 15;

    [JsonPropertyName("require_review")]
    public bool RequireReview { get; init; } = true;

    /// <summary>The default of <c>duplicate_threshold</c> and <c>coverage_threshold</c>.</summary>
    public const double DefaultThreshold = 0.6;

    /// <summary>
    /// <c>duplicate_threshold</c> as written (null when missing): the duplicate-detection threshold. Spec 098 (F9): kept
    /// nullable so "set" is known for the one-release coverage fallback.
    /// </summary>
    [JsonPropertyName("duplicate_threshold")]
    public double? DuplicateThresholdSetting { get; init; }

    /// <summary>The duplicate-detection threshold (<c>duplicate_threshold</c>, default 0.6).</summary>
    [JsonIgnore]
    public double DuplicateThreshold => DuplicateThresholdSetting ?? DefaultThreshold;

    /// <summary>
    /// Spec 098 (F9, FR-019): the per-behaviour coverage threshold — a behaviour is already covered when a suite test's
    /// title is at least this similar. Optional; missing or <c>null</c> means 0.6. Must be 0–1.
    /// </summary>
    [JsonPropertyName("coverage_threshold")]
    public double? CoverageThreshold { get; init; }

    /// <summary>
    /// Spec 098 (F9, FR-019, FR-020): the coverage threshold and the config key it came from, with a notice when it fell
    /// back to <c>duplicate_threshold</c>. The fallback applies for one release, only when <c>coverage_threshold</c> is
    /// absent and <c>duplicate_threshold</c> was set to something other than its default (the init template writes 0.6,
    /// which equals the coverage default, so it needs no notice).
    /// </summary>
    public (double Value, string Key, string? Notice) CoverageThresholdChoice()
    {
        if (CoverageThreshold is { } coverage)
        {
            return (coverage, "generation.coverage_threshold", null);
        }

        if (DuplicateThresholdSetting is { } duplicate && duplicate != DefaultThreshold)
        {
            var shown = duplicate.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return (duplicate, "generation.duplicate_threshold",
                $"generation.coverage_threshold is not set; using generation.duplicate_threshold ({shown}) for coverage as before. "
                + "Set generation.coverage_threshold — this fallback will be removed in the next release.");
        }

        return (DefaultThreshold, "generation.coverage_threshold", null);
    }

    [JsonPropertyName("categories")]
    public IReadOnlyList<string> Categories { get; init; } =
        ["happy_path", "negative", "boundary", "integration"];

    /// <summary>
    /// Spec 094: behaviours per generation batch in the analysis plan. Optional; missing or <c>null</c> means 8. Must be
    /// 1–50.
    /// </summary>
    [JsonPropertyName("batch_size")]
    public int? BatchSize { get; init; }

    [JsonIgnore]
    public int EffectiveBatchSize => BatchSize ?? 8;

    /// <summary>Default of <c>critic_parallelism</c>: critics started at once for a batch.</summary>
    public const int DefaultCriticParallelism = 4;

    /// <summary>Largest accepted <c>critic_parallelism</c>.</summary>
    public const int MaxCriticParallelism = 16;

    /// <summary>
    /// How many <c>spectra-critic</c> subagents the generator and repairer start at once for a batch (critics only
    /// read; every write still goes through <c>ingest-verdict</c>, one writer). Optional; missing or <c>null</c> means 4.
    /// Must be 1–16; 1 restores the one-at-a-time behaviour.
    /// </summary>
    [JsonPropertyName("critic_parallelism")]
    public int? CriticParallelism { get; init; }

    [JsonIgnore]
    public int EffectiveCriticParallelism => CriticParallelism ?? DefaultCriticParallelism;

    /// <summary><c>repair</c>: repair only claims the test invented about behaviour (the default).</summary>
    public const string RepairAuto = "auto";

    /// <summary><c>repair</c>: ask the user before any repair.</summary>
    public const string RepairAsk = "ask";

    /// <summary><c>repair</c>: never repair; partial tests are written as partial.</summary>
    public const string RepairOff = "off";

    /// <summary>The accepted values of <c>repair</c>.</summary>
    public static readonly IReadOnlyList<string> RepairModes = [RepairAuto, RepairAsk, RepairOff];

    /// <summary>
    /// What happens to a partial verdict: <c>auto</c> (default) repairs only claims the test invented about behaviour —
    /// a partial whose unsupported claims are all test data, preconditions, environment or exact UI text the document
    /// doesn't state is kept as partial with reason <c>needs-doc-detail</c> (a repair cannot fix a document gap);
    /// <c>ask</c> asks the user once per batch; <c>off</c> never repairs. Optional; missing or <c>null</c> means auto.
    /// </summary>
    [JsonPropertyName("repair")]
    public string? Repair { get; init; }

    [JsonIgnore]
    public string EffectiveRepair => string.IsNullOrWhiteSpace(Repair) ? RepairAuto : Repair.Trim().ToLowerInvariant();
}

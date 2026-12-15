using System.Globalization;
using System.Text.Json.Nodes;

namespace Spectra.CLI.Progress;

/// <summary>
/// The activity side of the seam run: per-step timings (analysis, generation per batch, every critic, repair and re-critic)
/// and the live-activity feed of the progress page. Everything here is recorded by a seam command or by
/// <c>spectra ai progress-note</c> — the page never shows a step nobody reported.
///
/// <c>timings</c> holds one entry per step execution (<c>step</c>, optional <c>test</c>, <c>started_at</c>, and once it ended
/// <c>ended_at</c>, <c>seconds</c>, <c>status</c>); <c>activity</c> holds the last activity time, the per-test status list and the
/// recent events. A step that is reported <c>started</c> twice (the agent's note, then the CLI command the agent runs) is one
/// timing; a step reported <c>done</c> that was never <c>started</c> has no <c>seconds</c> (not measured, not guessed).
/// </summary>
public sealed partial class SeamRunTracker
{
    public const string StepAnalysis = "analysis";
    public const string StepGenerate = "generate";
    public const string StepCritic = "critic";
    public const string StepRepair = "repair";
    public const string StepRecritic = "recritic";

    public const string StatusStarted = "started";
    public const string StatusDone = "done";
    public const string StatusFailed = "failed";

    public static readonly IReadOnlyList<string> Steps = [StepAnalysis, StepGenerate, StepCritic, StepRepair, StepRecritic];
    public static readonly IReadOnlyList<string> NoteStatuses = [StatusStarted, StatusDone, StatusFailed];

    /// <summary>The most events kept in the state file.</summary>
    private const int MaxEvents = 100;

    private const string SourceNote = "note";
    private const string SourceCli = "cli";

    /// <summary>The clock; replaced by the tests.</summary>
    internal Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.UtcNow;

    private string Now() => Clock().ToString("o", CultureInfo.InvariantCulture);

    // ---- public entry points ---------------------------------------------------------------------------------

    /// <summary>
    /// <c>spectra ai progress-note</c>: records that <paramref name="step"/> started / finished / failed, for a test when given.
    /// Appends to the live run's state and re-renders the page; nothing else. False when no run is live (nothing is written).
    /// </summary>
    public bool Note(string step, string? test, string status, string? detail)
    {
        return Mutate(root =>
        {
            // A critic that judges a repaired test is the re-critic.
            if (step == StepCritic && test is not null && FindActTest(root, test)?["repaired"]?.GetValue<bool>() == true)
            {
                step = StepRecritic;
            }

            RecordEvent(root, step, test, status, detail, SourceNote, null);
        });
    }

    /// <summary>A seam command reporting a step (compile-* starts it, ingest-* ends it); no-op without a live run.</summary>
    internal void Auto(string step, string? test, string status, string? detail = null, int? batch = null)
    {
        Mutate(root => RecordEvent(root, step, test, status, detail, SourceCli, batch));
    }

    /// <summary>compile-critic-prompt: the critic of a test started — a re-critic when the test was repaired.</summary>
    internal void CriticStarted(string test)
    {
        Mutate(root =>
        {
            var repaired = FindActTest(root, test)?["repaired"]?.GetValue<bool>() == true;
            RecordEvent(root, repaired ? StepRecritic : StepCritic, test, StatusStarted, null, SourceCli, null);
        });
    }

    /// <summary>compile-repair-prompt / compile-repair-batch: repairs started — the generation page's "Repairing" step.</summary>
    public void RepairStarted(string suite, IReadOnlyList<string> ids)
    {
        if (ids.Count == 0 || !IsLiveFlow(FlowGenerate, suite))
        {
            return;
        }

        Mutate(root =>
        {
            Seam(root)["repair_started"] = true;
            foreach (var id in ids)
            {
                RecordEvent(root, StepRepair, id, StatusStarted, null, SourceCli, null);
            }

            root["status"] = "repairing";
            root["message"] = $"Repairing {ids.Count} test(s) the critic found partial";
        });
    }

    /// <summary>
    /// ingest-update --keep-baseline: the repairs landed. On a generate run this stays on the generation page (the
    /// "Repairing" step); on any other run it is an ordinary update ingest.
    /// </summary>
    public void RepairIngested(string suite, IReadOnlyList<string> written, IReadOnlyList<string> unchanged, IReadOnlyList<string> failed)
    {
        if (!IsLiveFlow(FlowGenerate, suite))
        {
            UpdateIngested(suite, written.Count, unchanged.Count);
            return;
        }

        Mutate(root =>
        {
            Seam(root)["repair_started"] = true;
            foreach (var id in written)
            {
                RecordEvent(root, StepRepair, id, StatusDone, "repair written", SourceCli, null);
            }

            foreach (var id in unchanged)
            {
                RecordEvent(root, StepRepair, id, StatusDone, "repair left the test unchanged", SourceCli, null);
                var t = UpsertActTest(root, id, null);
                t["status"] = "partial";
                t["detail"] = "repair left the test unchanged";
            }

            foreach (var id in failed)
            {
                RecordEvent(root, StepRepair, id, StatusFailed, "repair could not be ingested", SourceCli, null);
            }

            root["status"] = "repairing";
            root["message"] = $"Repaired {written.Count} test(s); re-verifying them with the critic";
        });
    }

    // ---- recording -------------------------------------------------------------------------------------------

    private void RecordEvent(JsonObject root, string step, string? test, string status, string? detail, string source, int? batch)
    {
        var now = Now();
        var activity = Activity(root);
        activity["last_activity_at"] = now;
        if (string.IsNullOrWhiteSpace(test))
        {
            test = null;
        }

        var deduped = false;
        if (status == StatusStarted)
        {
            deduped = !StartTiming(root, step, test, batch, detail, source, now);
        }
        else
        {
            EndTiming(root, step, test, batch, status, detail, source, now, addWhenMissing: true);
        }

        if (!(source == SourceCli && deduped))
        {
            var events = (JsonArray)(activity["events"] ??= new JsonArray());
            var entry = new JsonObject { ["at"] = now, ["step"] = step, ["status"] = status, ["source"] = source };
            if (test is not null)
            {
                entry["test"] = test;
            }

            if (!string.IsNullOrWhiteSpace(detail))
            {
                entry["detail"] = detail;
            }

            events.Add(entry);
            while (events.Count > MaxEvents)
            {
                events.RemoveAt(0);
            }
        }

        if (test is not null)
        {
            ApplyTestStep(root, step, test, status, detail);
        }

        ApplyRunStatus(root, step, test, status, detail);
    }

    private static void ApplyRunStatus(JsonObject root, string step, string? test, string status, string? detail)
    {
        if (Flow(root) != FlowGenerate || IsTerminal(root))
        {
            return;
        }

        var repairing = Seam(root)["repair_started"]?.GetValue<bool>() == true;
        string? next = null;
        string? message = null;
        var label = test is null ? step : $"{step} {test}";
        if (status == StatusStarted)
        {
            switch (step)
            {
                case StepAnalysis:
                    next = "analyzing";
                    break;
                case StepGenerate:
                    next = "generating";
                    break;
                case StepCritic or StepRecritic:
                    next = repairing ? "repairing" : "verifying";
                    break;
                case StepRepair:
                    Seam(root)["repair_started"] = true;
                    next = "repairing";
                    break;
            }

            message = $"{label} started";
        }
        else if (status == StatusFailed)
        {
            message = $"{label} failed" + (string.IsNullOrWhiteSpace(detail) ? "" : $": {detail}");
        }

        if (next is not null && root["status"]?.GetValue<string>() != "analyzed")
        {
            root["status"] = next;
        }

        if (message is not null)
        {
            root["message"] = message;
        }
    }

    // ---- timings ---------------------------------------------------------------------------------------------

    private static JsonObject Activity(JsonObject root) => (JsonObject)(root["activity"] ??= new JsonObject());

    private static JsonArray Timings(JsonObject root) => (JsonArray)(root["timings"] ??= new JsonArray());

    private static JsonArray ActTests(JsonObject root) => (JsonArray)(Activity(root)["tests"] ??= new JsonArray());

    private static bool SameTest(JsonNode? entry, string? test) =>
        string.Equals(entry?["test"]?.GetValue<string>(), test, StringComparison.OrdinalIgnoreCase);

    private static JsonObject? OpenTiming(JsonObject root, string step, string? test)
    {
        foreach (var node in Timings(root))
        {
            if (node is JsonObject t && t["ended_at"] is null
                && t["step"]?.GetValue<string>() == step && SameTest(t, test))
            {
                return t;
            }
        }

        return null;
    }

    /// <summary>Starts a timing; false (and no second entry) when the same step is already running.</summary>
    private static bool StartTiming(JsonObject root, string step, string? test, int? batch, string? detail, string source, string now)
    {
        if (OpenTiming(root, step, test) is { } open)
        {
            if (batch is not null)
            {
                open["batch"] = batch;
            }

            if (!string.IsNullOrWhiteSpace(detail) && open["detail"] is null)
            {
                open["detail"] = detail;
            }

            return false;
        }

        var entry = new JsonObject { ["step"] = step, ["started_at"] = now, ["source"] = source };
        if (test is not null)
        {
            entry["test"] = test;
        }

        if (batch is not null)
        {
            entry["batch"] = batch;
        }

        if (!string.IsNullOrWhiteSpace(detail))
        {
            entry["detail"] = detail;
        }

        Timings(root).Add(entry);
        return true;
    }

    private static void EndTiming(
        JsonObject root, string step, string? test, int? batch, string status, string? detail, string source, string now, bool addWhenMissing)
    {
        var open = OpenTiming(root, step, test);
        if (open is null)
        {
            if (!addWhenMissing)
            {
                return;
            }

            // A second "done" for a step a seam command already closed (the agent's note after the CLI's ingest) is the same
            // step: keep its measured time, take the agent's detail.
            var latest = Timings(root).OfType<JsonObject>().LastOrDefault(t => t["step"]?.GetValue<string>() == step && SameTest(t, test));
            if (latest is not null && latest["ended_at"] is not null)
            {
                if (!string.IsNullOrWhiteSpace(detail) && source == SourceNote)
                {
                    latest["detail"] = detail;
                }

                return;
            }

            // Reported done without a start: the end is recorded, the duration is not (never guessed).
            open = new JsonObject { ["step"] = step, ["source"] = source };
            if (test is not null)
            {
                open["test"] = test;
            }

            Timings(root).Add(open);
        }
        else if (DateTimeOffset.TryParse(open["started_at"]?.GetValue<string>(), CultureInfo.InvariantCulture,
                     DateTimeStyles.AssumeUniversal, out var started)
                 && DateTimeOffset.TryParse(now, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var ended))
        {
            open["seconds"] = Math.Round(Math.Max(0, (ended - started).TotalSeconds), 1);
        }

        if (batch is not null)
        {
            open["batch"] = batch;
        }

        open["ended_at"] = now;
        open["status"] = status;
        open["ended_by"] = source;
        if (!string.IsNullOrWhiteSpace(detail))
        {
            open["detail"] = detail;
        }
    }

    /// <summary>Closes whichever of critic / re-critic is running for a test (ingest-verdict): the fallback when no note ended it.</summary>
    private void CloseCriticIfOpen(JsonObject root, string test, string detail)
    {
        foreach (var step in new[] { StepCritic, StepRecritic })
        {
            if (OpenTiming(root, step, test) is not null)
            {
                EndTiming(root, step, test, null, StatusDone, detail, SourceCli, Now(), addWhenMissing: false);
            }
        }
    }

    /// <summary>Per-step totals, written next to <c>timings</c> every time the state is written.</summary>
    private void WriteTimingTotals(JsonObject root)
    {
        if (root["timings"] is not JsonArray timings || timings.Count == 0)
        {
            return;
        }

        var totals = new JsonObject();
        foreach (var step in Steps)
        {
            var entries = timings.OfType<JsonObject>().Where(t => t["step"]?.GetValue<string>() == step).ToList();
            if (entries.Count == 0)
            {
                continue;
            }

            var seconds = entries.Select(t => t["seconds"]?.GetValue<double>()).Where(s => s is not null).Select(s => s!.Value).ToList();
            totals[step] = new JsonObject
            {
                ["count"] = entries.Count,
                ["total_seconds"] = Math.Round(seconds.Sum(), 1),
                ["max_seconds"] = seconds.Count == 0 ? 0 : Math.Round(seconds.Max(), 1),
            };
        }

        if (DateTimeOffset.TryParse(root["seam"]?["started_at"]?.GetValue<string>(), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var started))
        {
            var end = IsTerminal(root) && DateTimeOffset.TryParse(root["timestamp"]?.GetValue<string>(), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var finished) ? finished : Clock();
            totals["wall_clock_seconds"] = Math.Round(Math.Max(0, (end - started).TotalSeconds), 1);
        }

        root["timing_totals"] = totals;
    }

    // ---- per-test status -------------------------------------------------------------------------------------

    private static JsonObject? FindActTest(JsonObject root, string id) =>
        ActTests(root).OfType<JsonObject>().FirstOrDefault(
            t => string.Equals(t["id"]?.GetValue<string>(), id, StringComparison.OrdinalIgnoreCase));

    private JsonObject UpsertActTest(JsonObject root, string id, string? title)
    {
        var found = FindActTest(root, id);
        if (found is null)
        {
            found = new JsonObject { ["id"] = id, ["title"] = string.IsNullOrWhiteSpace(title) ? id : title, ["status"] = "waiting" };
            ActTests(root).Add(found);
        }
        else if (!string.IsNullOrWhiteSpace(title) && title != id)
        {
            found["title"] = title;
        }

        found["updated_at"] = Now();
        return found;
    }

    private void SetActTest(JsonObject root, string id, string? title, string status, string? reason, string? detail)
    {
        var t = UpsertActTest(root, id, title);
        t["status"] = status;
        SetOrRemove(t, "reason", reason);
        SetOrRemove(t, "detail", detail);
    }

    private static void SetOrRemove(JsonObject o, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            o.Remove(key);
        }
        else
        {
            o[key] = value;
        }
    }

    private void ApplyTestStep(JsonObject root, string step, string test, string status, string? detail)
    {
        switch (step)
        {
            case StepCritic or StepRecritic when status == StatusStarted:
                SetActTest(root, test, null, "verifying", null, step == StepRecritic ? "re-verifying the repair" : null);
                break;
            case StepCritic or StepRecritic when status == StatusDone:
                if (TryParseVerdictDetail(detail, out var verdict, out var reason))
                {
                    SetActTest(root, test, null, verdict, reason, detail);
                }
                else
                {
                    SetActTest(root, test, null, "verifying", null, detail);
                }

                break;
            case StepCritic or StepRecritic:
                SetActTest(root, test, null, "unverified", null, detail ?? "the critic failed");
                break;
            case StepRepair when status == StatusStarted:
                SetActTest(root, test, null, "repairing", null, detail);
                break;
            case StepRepair when status == StatusDone:
                var t = UpsertActTest(root, test, null);
                t["status"] = "verifying";
                t["repaired"] = true;
                SetOrRemove(t, "reason", null);
                t["detail"] = string.IsNullOrWhiteSpace(detail) ? "repaired — re-verification pending" : detail;
                break;
            case StepRepair:
                SetActTest(root, test, null, "partial", "repair failed", detail);
                break;
            default:
                UpsertActTest(root, test, null);
                break;
        }
    }

    /// <summary>"grounded 0.95", "verdict partial 0.62 needs-doc-detail" → verdict and optional reason.</summary>
    internal static bool TryParseVerdictDetail(string? detail, out string verdict, out string? reason)
    {
        verdict = "";
        reason = null;
        if (string.IsNullOrWhiteSpace(detail))
        {
            return false;
        }

        var tokens = detail.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).ToList();
        if (tokens.Count > 0 && tokens[0].Equals("verdict", StringComparison.OrdinalIgnoreCase))
        {
            tokens.RemoveAt(0);
        }

        if (tokens.Count == 0 || tokens[0].ToLowerInvariant() is not ("grounded" or "partial" or "hallucinated"))
        {
            return false;
        }

        verdict = tokens[0].ToLowerInvariant();
        tokens.RemoveAt(0);
        if (tokens.Count > 0 && double.TryParse(tokens[0], NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        {
            tokens.RemoveAt(0);
        }

        reason = tokens.Count == 0 ? null : string.Join(' ', tokens);
        return true;
    }

    private bool IsLiveFlow(string flow, string? suite)
    {
        try
        {
            var current = Load();
            if (current is null || !IsLive(current) || Flow(current) != flow)
            {
                return false;
            }

            var currentSuite = SeamString(current, "suite");
            return string.IsNullOrWhiteSpace(suite) || currentSuite is null
                || string.Equals(currentSuite, suite, StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }
}

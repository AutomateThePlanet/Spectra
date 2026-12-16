using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Spectra.CLI.Progress;

/// <summary>One per-test verification entry fed to the rich progress page (grounded / partial / hallucinated).</summary>
public sealed record SeamVerdict(string Id, string Title, string Verdict, double Score, string? Reason = null);

/// <summary>A test the ingest just persisted: id, title and the file it was written to.</summary>
public sealed record SeamWrittenTest(string Id, string Title, string File);

/// <summary>
/// Token figures the agent itself reported. The CLI never sees the agent's tokens, so a run carries a
/// <c>token_usage</c> block only when these are passed explicitly (never invented).
/// </summary>
public sealed record SeamTokens(int Calls, int TokensIn, int TokensOut, double ElapsedSeconds);

/// <summary>
/// Feeds the rich progress page (<c>.spectra-progress.html</c>, rendered by <see cref="ProgressPageWriter"/>) from the
/// seam commands. Each seam command is a short-lived process, so the run's state lives in <c>.spectra-result.json</c>:
/// every step reads it, changes the fields the old in-process generation used to write (analysis, progress, generation,
/// verification, run_summary, token_usage) and rewrites the file and the page, whose data is inline (works on file://).
/// A private <c>seam</c> object marks a run started here; steps never touch a result file without it, and never
/// reopen a finished run. Every method is best-effort: progress reporting must not fail a seam command.
/// </summary>
public sealed partial class SeamRunTracker
{
    public const string FlowGenerate = "generate";
    public const string FlowCriteria = "extract-criteria";
    public const string FlowUpdate = "update";

    public const string ResultFileName = ".spectra-result.json";

    /// <summary>
    /// The run's own state. <c>.spectra-result.json</c> is shared with every other command (<c>spectra delete</c>, which the
    /// skills run mid-run, overwrites it), so the run keeps its state here and re-renders the result file and the page
    /// from it at each step.
    /// </summary>
    public const string StateRelativePath = ".spectra/seam-run.json";
    public const string PageFileName = ".spectra-progress.html";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private readonly string _root;

    public SeamRunTracker(string root) => _root = root;

    public static SeamRunTracker ForCurrentDirectory() => new(Directory.GetCurrentDirectory());

    public string ResultPath => Path.Combine(_root, ResultFileName);
    public string StatePath => Path.Combine(_root, ".spectra", "seam-run.json");
    public string PagePath => Path.Combine(_root, PageFileName);

    public static bool IsKnownFlow(string? flow) => flow is FlowGenerate or FlowCriteria or FlowUpdate;

    // ---- run lifecycle -------------------------------------------------------------------------------------

    /// <summary>Resets the result file for <paramref name="flow"/> and writes the page.</summary>
    public void Start(string flow, string? suite, string? message = null)
    {
        Guard(() => WithLock(() =>
        {
            var root = new JsonObject
            {
                ["command"] = flow,
                ["status"] = InitialStatus(flow),
                ["timestamp"] = Now(),
                ["message"] = message ?? InitialMessage(flow),
            };
            if (!string.IsNullOrWhiteSpace(suite))
            {
                root["suite"] = suite;
            }

            switch (flow)
            {
                case FlowGenerate:
                    root["generation"] = new JsonObject
                    {
                        ["tests_generated"] = 0,
                        ["tests_written"] = 0,
                        ["tests_rejected_by_critic"] = 0,
                    };
                    root["files_created"] = new JsonArray();
                    break;
                case FlowCriteria:
                    root["documentsProcessed"] = 0;
                    root["criteriaNew"] = 0;
                    root["criteriaUpdated"] = 0;
                    root["totalCriteria"] = 0;
                    break;
                case FlowUpdate:
                    root["testsUpdated"] = 0;
                    root["testsRemoved"] = 0;
                    root["testsUnchanged"] = 0;
                    break;
            }

            root["seam"] = new JsonObject
            {
                ["flow"] = flow,
                ["suite"] = suite,
                ["started_at"] = Now(),
                ["awaiting_approval"] = false,
            };
            if (flow == FlowGenerate)
            {
                // The analysis is the first timed step: it starts with the run.
                Activity(root)["last_activity_at"] = Now();
                StartTiming(root, StepAnalysis, null, null, null, SourceCli, Now());
            }

            Write(root);
            return true;
        }));
    }

    /// <summary>
    /// Whether a live run of <paramref name="flow"/> exists for a step to update. Steps never create a run: a seam command
    /// run on its own (no <c>init-seam-progress</c>) leaves no page or result file behind. A live run of another flow or
    /// suite — what an older criteria or update skill has after its Step 0 (which started a generate run) — is restarted
    /// as the step's flow, so those skills keep working.
    /// </summary>
    private bool EnsureLive(string flow, string? suite)
    {
        try
        {
            var current = Load();
            if (current is null || !IsLive(current))
            {
                return false;
            }

            var sameFlow = Flow(current) == flow;
            var currentSuite = SeamString(current, "suite");
            var sameSuite = string.IsNullOrWhiteSpace(suite) || currentSuite is null
                || string.Equals(currentSuite, suite, StringComparison.Ordinal);
            if (!sameFlow || !sameSuite)
            {
                Start(flow, suite);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    // ---- generation ----------------------------------------------------------------------------------------

    /// <summary>ingest-analysis: the analysis block, then "waiting for approval".</summary>
    public void Analyzed(
        string suite, int totalBehaviors, int alreadyCovered, int recommended,
        IEnumerable<KeyValuePair<string, int>>? breakdown, IEnumerable<KeyValuePair<string, int>>? techniques,
        int plannedTotal, int totalBatches)
    {
        if (!EnsureLive(FlowGenerate, suite))
        {
            return;
        }

        Mutate(root =>
        {
            Activity(root)["last_activity_at"] = Now();
            EndTiming(root, StepAnalysis, null, null, StatusDone, null, SourceCli, Now(), addWhenMissing: false);
            root["status"] = "analyzed";
            root["message"] = plannedTotal > 0
                ? $"Waiting for your approval: {plannedTotal} new test(s) recommended in {totalBatches} batch(es). Answer in your Claude Code session to continue."
                : "Waiting for your decision: every identified behavior is already covered, nothing to generate.";
            root["analysis"] = new JsonObject
            {
                ["total_behaviors"] = totalBehaviors,
                ["already_covered"] = alreadyCovered,
                ["recommended"] = recommended,
                ["breakdown"] = CountsObject(breakdown),
                ["technique_breakdown"] = CountsObject(techniques),
            };
            root.Remove("progress");
            var seam = Seam(root);
            seam["awaiting_approval"] = true;
            seam["planned_total"] = plannedTotal;
            seam["total_batches"] = totalBatches;
        });
    }

    /// <summary>compile-prompt (batch / count / from-description): generation is under way — batch n of m.</summary>
    public void BatchStarted(string suite, int batchIndex, int totalBatches, int plannedTotal, int count)
    {
        if (!EnsureLive(FlowGenerate, suite))
        {
            return;
        }

        Mutate(root =>
        {
            var seam = Seam(root);
            seam["awaiting_approval"] = false;
            seam["planned_total"] = Math.Max(plannedTotal, Int(seam, "planned_total"));
            seam["total_batches"] = Math.Max(totalBatches, Int(seam, "total_batches"));
            seam["current_batch"] = batchIndex;
            var gen = Gen(root);
            gen["tests_requested"] = Int(seam, "planned_total");
            Activity(root)["last_activity_at"] = Now();
            StartTiming(root, StepGenerate, null, batchIndex, $"{count} test(s)", SourceCli, Now());
            root["status"] = "generating";
            root["message"] = $"Batch {batchIndex} of {Int(seam, "total_batches")}: generating {count} test(s)";
            SetProgress(root, "Generating");
        });
    }

    /// <summary>ingest-tests: the tests the batch wrote.</summary>
    public void TestsIngested(string suite, IReadOnlyList<SeamWrittenTest> tests)
    {
        if (!EnsureLive(FlowGenerate, suite))
        {
            return;
        }

        Mutate(root =>
        {
            var gen = Gen(root);
            gen["tests_generated"] = Int(gen, "tests_generated") + tests.Count;
            gen["batches_completed"] = Int(gen, "batches_completed") + 1;
            Activity(root)["last_activity_at"] = Now();
            EndTiming(root, StepGenerate, null, Math.Max(1, Int(Seam(root), "current_batch")), StatusDone,
                $"{tests.Count} test(s) written", SourceCli, Now(), addWhenMissing: true);
            foreach (var written in tests)
            {
                UpsertActTest(root, written.Id, written.Title);
            }

            var files = root["files_created"] as JsonArray ?? new JsonArray();
            foreach (var t in tests)
            {
                var path = t.File.Replace('\\', '/');
                if (!files.Any(f => f?.GetValue<string>() == path))
                {
                    files.Add(path);
                }
            }

            root["files_created"] = files;
            RecountWritten(root);
            var seam = Seam(root);
            seam["awaiting_approval"] = false;
            root["status"] = "generating";
            var batch = Math.Max(1, Int(seam, "current_batch"));
            root["message"] = $"Batch {batch} of {Math.Max(batch, Int(seam, "total_batches"))}: {tests.Count} test(s) written ({Int(gen, "tests_generated")} so far)";
            SetProgress(root, "Generating");
        });
    }

    // ---- verification --------------------------------------------------------------------------------------

    /// <summary>ingest-verdict: the critic's classified verdicts.</summary>
    public void Verdicts(IReadOnlyList<SeamVerdict> verdicts)
    {
        if (verdicts.Count == 0)
        {
            return;
        }

        Mutate(root =>
        {
            foreach (var v in verdicts)
            {
                var entry = Upsert(root, v);
                entry["verdict"] = v.Verdict;
                entry["score"] = Math.Round(v.Score, 2);
                if (!string.IsNullOrWhiteSpace(v.Title))
                {
                    entry["title"] = v.Title;
                }

                if (v.Reason is not null)
                {
                    entry["reason"] = v.Reason;
                }

                Activity(root)["last_activity_at"] = Now();
                CloseCriticIfOpen(root, v.Id, $"{v.Verdict} {Math.Round(v.Score, 2).ToString(CultureInfo.InvariantCulture)}");
                SetActTest(root, v.Id, v.Title, v.Verdict, v.Reason, null);
            }

            // Once a repair has started, the re-critic is part of the "Repairing" step.
            root["status"] = Seam(root)["repair_started"]?.GetValue<bool>() == true ? "repairing" : "verifying";
            var verification = Verification(root);
            var last = verdicts[^1];
            root["message"] = $"Verifying tests with the critic: {verification.Count} verdict(s) in";
            SetProgress(root, "Verifying", last.Id, last.Verdict);
            RecountGrounding(root);
        });
    }

    /// <summary>ingest-grounding: grounding blocks written; <paramref name="repaired"/> marks tests re-verified after a repair.</summary>
    public void GroundingWritten(IReadOnlyList<SeamVerdict> written, bool repaired)
    {
        if (written.Count == 0)
        {
            return;
        }

        Mutate(root =>
        {
            foreach (var v in written)
            {
                var entry = Upsert(root, v);
                entry["verdict"] = v.Verdict;
                entry["score"] = Math.Round(v.Score, 2);
                if (repaired)
                {
                    entry["repaired"] = true;
                }

                Activity(root)["last_activity_at"] = Now();
                var actTest = UpsertActTest(root, v.Id, v.Title);
                actTest["status"] = "done";
                actTest["verdict"] = v.Verdict;
                SetOrRemove(actTest, "detail", repaired && v.Verdict == "grounded" ? "repaired to grounded" : $"grounding written ({v.Verdict})");
            }

            root["status"] = Seam(root)["repair_started"]?.GetValue<bool>() == true ? "repairing" : "verifying";
            root["message"] = repaired
                ? $"Repaired {written.Count} test(s) and re-verified them"
                : $"Grounding written for {written.Count} test(s)";
            var last = written[^1];
            SetProgress(root, "Verifying", last.Id, last.Verdict);
            RecountGrounding(root);
        });
    }

    /// <summary>record-drop: a test dropped by the critic (or a reviewer).</summary>
    public void Dropped(string id, string title, string reason)
    {
        Mutate(root =>
        {
            var entry = Upsert(root, new SeamVerdict(id, title, "hallucinated", 0));
            entry["dropped"] = true;
            Activity(root)["last_activity_at"] = Now();
            SetActTest(root, id, title, "dropped", reason, null);
            if (entry["verdict"] is null)
            {
                entry["verdict"] = "hallucinated";
            }

            var rejected = root["rejected_tests"] as JsonArray ?? new JsonArray();
            if (!rejected.Any(r => string.Equals(r?["id"]?.GetValue<string>(), id, StringComparison.OrdinalIgnoreCase)))
            {
                rejected.Add(new JsonObject
                {
                    ["id"] = id,
                    ["title"] = title,
                    ["verdict"] = "hallucinated",
                    ["reason"] = reason,
                });
            }

            root["rejected_tests"] = rejected;

            // The skill deletes a dropped test right after the trail is written; it is no longer a generated file.
            if (root["files_created"] is JsonArray created)
            {
                for (var i = created.Count - 1; i >= 0; i--)
                {
                    var name = Path.GetFileNameWithoutExtension(created[i]?.GetValue<string>() ?? "");
                    if (string.Equals(name, id, StringComparison.OrdinalIgnoreCase))
                    {
                        created.RemoveAt(i);
                    }
                }
            }

            var gen = Gen(root);
            gen["tests_rejected_by_critic"] = rejected.Count;
            RecountWritten(root);
            root["message"] = $"Dropped {id} ({reason})";
            RecountGrounding(root);
        });
    }

    // ---- criteria extraction -------------------------------------------------------------------------------

    public void CriteriaPrompted(string doc)
    {
        if (!EnsureLive(FlowCriteria, null))
        {
            return;
        }

        Mutate(root =>
        {
            root["status"] = "extracting";
            root["message"] = $"Extracting acceptance criteria from {doc}";
        });
    }

    public void CriteriaIngested(string doc, int added, int modified, int totalForDoc)
    {
        if (!EnsureLive(FlowCriteria, null))
        {
            return;
        }

        Mutate(root =>
        {
            root["documentsProcessed"] = Int(root, "documentsProcessed") + 1;
            root["criteriaNew"] = Int(root, "criteriaNew") + added;
            root["criteriaUpdated"] = Int(root, "criteriaUpdated") + modified;
            root["totalCriteria"] = Int(root, "totalCriteria") + totalForDoc;
            root["status"] = "extracting";
            root["message"] = $"Ingested {doc}: {added} new, {modified} updated";
        });
    }

    // ---- update --------------------------------------------------------------------------------------------

    public void UpdateTriaged(string? suite, string message)
    {
        if (!EnsureLive(FlowUpdate, suite))
        {
            return;
        }

        Mutate(root =>
        {
            root["status"] = "classifying";
            root["message"] = message;
        });
    }

    public void UpdatePrompted(string suite, string what)
    {
        if (!EnsureLive(FlowUpdate, suite))
        {
            return;
        }

        Mutate(root =>
        {
            root["status"] = "updating";
            root["message"] = $"Updating tests: {what}";
        });
    }

    public void UpdateIngested(string suite, int written, int unchanged, int removed = 0)
    {
        if (!EnsureLive(FlowUpdate, suite))
        {
            return;
        }

        Mutate(root =>
        {
            root["testsUpdated"] = Int(root, "testsUpdated") + written;
            root["testsUnchanged"] = Int(root, "testsUnchanged") + unchanged;
            root["testsRemoved"] = Int(root, "testsRemoved") + removed;
            root["status"] = "updating";
            root["message"] = $"{Int(root, "testsUpdated")} test(s) updated, {Int(root, "testsUnchanged")} unchanged";
        });
    }

    // ---- completion ----------------------------------------------------------------------------------------

    /// <summary>The final report step: completes (or fails) the run, with run_summary and, only when given, token usage.</summary>
    public bool Finish(bool failed, string? message, SeamTokens? tokens)
    {
        return Mutate(root =>
        {
            var flow = Flow(root) ?? FlowGenerate;
            root["status"] = failed ? "failed" : "completed";
            root.Remove("progress");
            if (failed)
            {
                root["error"] = message ?? "The run was stopped before it finished.";
            }

            var seam = Seam(root);
            seam["awaiting_approval"] = false;
            var duration = 0.0;
            if (DateTimeOffset.TryParse(SeamString(root, "started_at", seam), out var started))
            {
                duration = Math.Round(Math.Max(0, (Clock() - started).TotalSeconds), 1);
            }

            if (flow == FlowGenerate)
            {
                RecountWritten(root);
                RecountGrounding(root);
                var gen = Gen(root);
                var grounding = gen["grounding"] as JsonObject;
                root["run_summary"] = new JsonObject
                {
                    ["behaviors_identified"] = root["analysis"]?["total_behaviors"]?.DeepClone() ?? 0,
                    ["tests_generated"] = Int(gen, "tests_generated"),
                    ["verdicts"] = grounding?.DeepClone() ?? new JsonObject { ["grounded"] = 0, ["partial"] = 0, ["hallucinated"] = 0 },
                    ["batches"] = Math.Max(Int(gen, "batches_completed"), 0),
                    ["duration_seconds"] = duration,
                };
                WriteTimingTotals(root);
                if (root["timing_totals"] is JsonObject finalTotals)
                {
                    ((JsonObject)root["run_summary"]!)["step_timings"] = finalTotals.DeepClone();
                }

                root["message"] = message ?? $"Done: {Int(gen, "tests_written")} test(s) written"
                    + (Int(gen, "tests_rejected_by_critic") > 0 ? $", {Int(gen, "tests_rejected_by_critic")} dropped by the critic" : "");
            }
            else if (flow == FlowUpdate)
            {
                root["run_summary"] = new JsonObject
                {
                    ["tests_updated"] = Int(root, "testsUpdated"),
                    ["tests_unchanged"] = Int(root, "testsUnchanged"),
                    ["duration_seconds"] = duration,
                };
                root["message"] = message ?? $"Done: {Int(root, "testsUpdated")} test(s) updated, {Int(root, "testsUnchanged")} unchanged";
            }
            else
            {
                root["message"] = message ?? $"Done: {Int(root, "documentsProcessed")} document(s) processed, {Int(root, "criteriaNew")} new criteria";
            }

            if (tokens is not null)
            {
                root["token_usage"] = new JsonObject
                {
                    ["total"] = new JsonObject
                    {
                        ["calls"] = tokens.Calls,
                        ["tokens_in"] = tokens.TokensIn,
                        ["tokens_out"] = tokens.TokensOut,
                        ["total_tokens"] = tokens.TokensIn + tokens.TokensOut,
                        ["elapsed_seconds"] = tokens.ElapsedSeconds,
                    },
                };
            }
        }, allowTerminal: false);
    }

    // ---- plumbing ------------------------------------------------------------------------------------------

    private static JsonObject CountsObject(IEnumerable<KeyValuePair<string, int>>? counts)
    {
        var o = new JsonObject();
        foreach (var kv in counts ?? [])
        {
            o[kv.Key] = kv.Value;
        }

        return o;
    }

    private static string InitialStatus(string flow) => flow switch
    {
        FlowCriteria => "scanning-docs",
        FlowUpdate => "classifying",
        _ => "analyzing",
    };

    private static string InitialMessage(string flow) => flow switch
    {
        FlowCriteria => "Scanning documentation for acceptance criteria...",
        FlowUpdate => "Checking which tests are affected by changes...",
        _ => "Analyzing documentation and identifying testable behaviors...",
    };

    public static string TitleFor(string? flow) => flow switch
    {
        FlowCriteria => "Criteria Extraction",
        FlowUpdate => "Test Update",
        _ => "Test Generation",
    };

    private static void Guard(Action action)
    {
        try
        {
            action();
        }
        catch
        {
            // Progress reporting is best-effort; it never fails a seam command.
        }
    }

    private JsonObject? Load()
    {
        try
        {
            return File.Exists(StatePath) ? JsonNode.Parse(File.ReadAllText(StatePath)) as JsonObject : null;
        }
        catch
        {
            return null;
        }
    }

    private static void AtomicWrite(string path, string json)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, path, overwrite: true);
    }

    private static bool IsTerminal(JsonObject root) =>
        root["status"]?.GetValue<string>() is "completed" or "failed" or "cancelled";

    private static bool IsLive(JsonObject root) => root["seam"] is JsonObject && !IsTerminal(root);

    private static string? Flow(JsonObject root) => (root["seam"] as JsonObject)?["flow"]?.GetValue<string>();

    private static string? SeamString(JsonObject root, string key, JsonObject? seam = null) =>
        ((seam ?? root["seam"] as JsonObject)?[key])?.GetValue<string>();

    private static JsonObject Seam(JsonObject root) => (JsonObject)(root["seam"] ??= new JsonObject());

    private static JsonObject Gen(JsonObject root) => (JsonObject)(root["generation"] ??= new JsonObject());

    private static JsonArray Verification(JsonObject root) => (JsonArray)(root["verification"] ??= new JsonArray());

    private static int Int(JsonObject? o, string key)
    {
        try
        {
            return o?[key]?.GetValue<int>() ?? 0;
        }
        catch
        {
            return 0;
        }
    }

    private static JsonObject Upsert(JsonObject root, SeamVerdict v)
    {
        var list = Verification(root);
        foreach (var node in list)
        {
            if (node is JsonObject o && string.Equals(o["id"]?.GetValue<string>(), v.Id, StringComparison.OrdinalIgnoreCase))
            {
                return o;
            }
        }

        var created = new JsonObject
        {
            ["id"] = v.Id,
            ["title"] = string.IsNullOrWhiteSpace(v.Title) ? v.Id : v.Title,
            ["verdict"] = v.Verdict,
            ["score"] = Math.Round(v.Score, 2),
        };
        list.Add(created);
        return created;
    }

    private static void RecountWritten(JsonObject root)
    {
        var gen = Gen(root);
        gen["tests_written"] = Math.Max(0, Int(gen, "tests_generated") - Int(gen, "tests_rejected_by_critic"));
    }

    private static void RecountGrounding(JsonObject root)
    {
        int grounded = 0, partial = 0, hallucinated = 0;
        foreach (var node in Verification(root))
        {
            switch (node?["verdict"]?.GetValue<string>())
            {
                case "grounded": case "manual": grounded++; break;
                case "partial": partial++; break;
                case "hallucinated": hallucinated++; break;
            }
        }

        Gen(root)["grounding"] = new JsonObject { ["grounded"] = grounded, ["partial"] = partial, ["hallucinated"] = hallucinated };
    }

    private static void SetProgress(JsonObject root, string phase, string? lastId = null, string? lastVerdict = null)
    {
        var seam = Seam(root);
        var gen = Gen(root);
        var target = Math.Max(Int(seam, "planned_total"), Int(gen, "tests_generated"));
        var progress = new JsonObject
        {
            ["phase"] = phase,
            ["testsTarget"] = target,
            ["testsGenerated"] = Int(gen, "tests_generated"),
            ["testsVerified"] = Verification(root).Count,
            ["currentBatch"] = Math.Max(Int(seam, "current_batch"), 0),
            ["totalBatches"] = Math.Max(Int(seam, "total_batches"), 0),
        };
        if (lastId is not null)
        {
            progress["lastTestId"] = lastId;
        }

        if (lastVerdict is not null)
        {
            progress["lastVerdict"] = lastVerdict;
        }

        root["progress"] = progress;
    }

    /// <summary>Applies <paramref name="change"/> to the live seam run (if any) and rewrites the result file and page.</summary>
    private bool Mutate(Action<JsonObject> change, bool allowTerminal = false)
    {
        try
        {
            // Critics started in parallel each report through progress-note, in separate processes: one writer at a time
            // reads, changes and rewrites the state.
            return WithLock(() =>
            {
                var root = Load();
                if (root is null || root["seam"] is not JsonObject || (!allowTerminal && IsTerminal(root)))
                {
                    return false;
                }

                change(root);
                root["timestamp"] = Now();
                Write(root);
                return true;
            });
        }
        catch
        {
            return false;
        }
    }

    public string LockPath => Path.Combine(_root, ".spectra", "seam-run.lock");

    private int _lockDepth;

    /// <summary>
    /// Runs <paramref name="body"/> holding the run's lock file (<c>.spectra/seam-run.lock</c>, exclusive, retried for up to
    /// 5 s). Re-entrant within the process. Progress reporting is best effort: when the lock cannot be taken in time, the body
    /// still runs — a late page is better than a lost step.
    /// </summary>
    private T WithLock<T>(Func<T> body)
    {
        if (_lockDepth > 0)
        {
            return body();
        }

        FileStream? held = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LockPath)!);
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (held is null)
            {
                try
                {
                    held = new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (DateTime.UtcNow >= deadline)
                    {
                        break;
                    }

                    Thread.Sleep(Random.Shared.Next(10, 50));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No lock file possible (read-only folder): the write below fails the same way and is swallowed.
        }

        _lockDepth++;
        try
        {
            return body();
        }
        finally
        {
            _lockDepth--;
            held?.Dispose();
        }
    }

    private void Write(JsonObject root)
    {
        WriteTimingTotals(root);
        var json = root.ToJsonString(Indented);
        Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
        AtomicWrite(StatePath, json);
        AtomicWrite(ResultPath, json);
        ProgressPageWriter.WriteProgressPage(PagePath, json, IsTerminal(root), TitleFor(Flow(root)), Clock());
    }
}

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Web;

namespace Spectra.CLI.Progress;

/// <summary>
/// The live-activity part of the generation progress page: what is running now (with "started N s ago"), the status of
/// every test, the last events and the elapsed time per step, plus the "no progress" warning. It renders only what the
/// CLI recorded in <c>.spectra/seam-run.json</c> (the <c>activity</c> and <c>timings</c> objects, fed by
/// <c>spectra ai progress-note</c> and by the seam commands themselves) — nothing is inferred or invented.
///
/// The markup is rendered on the server side from a fixed <c>now</c>; a few lines of script then keep the "N s ago" texts and
/// the stall warning current between the page's own reloads. Terminal runs show the lists without live parts.
/// </summary>
public static class ProgressActivityRenderer
{
    /// <summary>Seconds without any recorded activity after which the page warns (3 minutes).</summary>
    public const int StallSeconds = 180;

    /// <summary>The warning text; pinned by the golden tests.</summary>
    public const string StallText = "No progress for 3 min – check the Claude Code session";

    /// <summary>How many events the page lists.</summary>
    public const int EventsShown = 10;

    public const string Css = """
        .activity-card { background: var(--color-card); border: 1px solid var(--color-border); border-radius: 12px; padding: 1.25rem 1.5rem; margin-bottom: 1.5rem; box-shadow: 0 1px 3px rgba(0,0,0,0.08); }
        .activity-card h3 { font-size: 0.8rem; text-transform: uppercase; letter-spacing: 0.05em; color: var(--color-text-muted); margin-bottom: 0.6rem; }
        .activity-card ul { list-style: none; }
        .activity-card li { padding: 6px 0; border-bottom: 1px solid var(--color-border); font-size: 0.88rem; display: flex; gap: 10px; align-items: baseline; flex-wrap: wrap; }
        .activity-card li:last-child { border-bottom: none; }
        .activity-last { font-size: 0.8rem; color: var(--color-text-muted); margin-bottom: 0.5rem; }
        .activity-empty { font-size: 0.85rem; color: var(--color-text-muted); }
        .action-label, .test-id { font-family: 'JetBrains Mono', monospace; font-weight: 600; }
        .since { color: var(--color-primary); font-size: 0.8rem; }
        .detail { color: var(--color-text-muted); font-size: 0.82rem; }
        .stall-warning { background: #fef3c7; color: #92400e; border: 1px solid #f59e0b; border-radius: 8px; padding: 10px 14px; margin-bottom: 1rem; font-weight: 600; font-size: 0.88rem; }
        .stall-warning[hidden] { display: none; }
        .test-badge { display: inline-block; padding: 1px 10px; border-radius: 12px; font-size: 0.75rem; font-weight: 600; background: #f1f5f9; color: var(--color-text-muted); }
        .test-badge.verifying, .test-badge.repairing { background: #fef3c7; color: #92400e; }
        .test-badge.grounded, .test-badge.done { background: #dcfce7; color: #16a34a; }
        .test-badge.partial { background: #ffedd5; color: #c2410c; }
        .test-badge.hallucinated, .test-badge.dropped, .test-badge.unverified { background: #fee2e2; color: #dc2626; }
        .event-time { font-family: 'JetBrains Mono', monospace; color: var(--color-text-muted); font-size: 0.8rem; }
        .timing-secs { margin-left: auto; font-family: 'JetBrains Mono', monospace; font-size: 0.82rem; }
        .timing-total { font-weight: 600; }
        """;

    /// <summary>Keeps every <c>data-since</c> text and the stall warning current between reloads.</summary>
    public const string Script = """
        (function() {
            function fmt(s) {
                s = Math.max(0, Math.floor(s));
                if (s < 60) { return s + ' s'; }
                if (s < 3600) { return Math.floor(s / 60) + ' min ' + ('0' + (s % 60)).slice(-2) + ' s'; }
                return Math.floor(s / 3600) + ' h ' + ('0' + Math.floor((s % 3600) / 60)).slice(-2) + ' min';
            }
            function tick() {
                var now = Date.now();
                document.querySelectorAll('[data-since]').forEach(function(el) {
                    var t = Date.parse(el.getAttribute('data-since'));
                    if (isNaN(t)) { return; }
                    var suffix = el.hasAttribute('data-suffix') ? el.getAttribute('data-suffix') : ' ago';
                    el.textContent = (el.getAttribute('data-prefix') || '') + fmt((now - t) / 1000) + suffix;
                });
                var warning = document.getElementById('stall-warning');
                var last = document.getElementById('last-activity');
                if (warning && last) {
                    var t = Date.parse(last.getAttribute('data-since'));
                    var limit = parseInt(warning.getAttribute('data-threshold') || '180', 10) * 1000;
                    warning.hidden = !(warning.getAttribute('data-live') === 'true' && !isNaN(t) && (now - t) >= limit);
                }
            }
            tick();
            setInterval(tick, 1000);
        })();
        """;

    /// <summary>The activity, test status, events and timing sections; empty for a run that recorded none.</summary>
    public static string Build(JsonElement root, DateTimeOffset now, bool isTerminal, bool awaitingApproval)
    {
        var hasActivity = root.TryGetProperty("activity", out var activity) && activity.ValueKind == JsonValueKind.Object;
        var hasTimings = root.TryGetProperty("timings", out var timings) && timings.ValueKind == JsonValueKind.Array
            && timings.GetArrayLength() > 0;
        if (!hasActivity && !hasTimings)
        {
            return "";
        }

        var sb = new StringBuilder();
        if (hasActivity)
        {
            AppendLive(sb, root, activity, timings, hasTimings, now, isTerminal, awaitingApproval);
            AppendTests(sb, activity);
            AppendEvents(sb, activity);
        }

        if (hasTimings)
        {
            AppendTimings(sb, root, timings, now, isTerminal);
        }

        return sb.ToString();
    }

    private static void AppendLive(
        StringBuilder sb, JsonElement root, JsonElement activity, JsonElement timings, bool hasTimings,
        DateTimeOffset now, bool isTerminal, bool awaitingApproval)
    {
        var lastAt = ParseTime(Str(activity, "last_activity_at"));
        var live = !isTerminal && !awaitingApproval && lastAt is not null;
        var stalled = live && (now - lastAt!.Value).TotalSeconds >= StallSeconds;

        sb.Append("""<section id="live-activity" class="activity-card"><h3>Live activity</h3>""");
        sb.Append($"""<div id="stall-warning" class="stall-warning" data-threshold="{StallSeconds}" data-live="{(live ? "true" : "false")}"{(stalled ? "" : " hidden")}>{Escape(StallText)}</div>""");
        if (lastAt is { } last)
        {
            sb.Append($"""<div id="last-activity" class="activity-last" data-since="{Iso(last)}" data-prefix="last activity ">last activity {Ago(now - last)}</div>""");
        }
        else
        {
            sb.Append("""<div id="last-activity" class="activity-last">No activity recorded yet</div>""");
        }

        // What runs now = the timing entries that have started and not ended (several when critics run in parallel).
        var running = new List<JsonElement>();
        if (hasTimings && !isTerminal)
        {
            foreach (var t in timings.EnumerateArray())
            {
                if (Str(t, "ended_at") is null)
                {
                    running.Add(t);
                }
            }
        }

        sb.Append("""<ul id="current-actions">""");
        if (running.Count == 0)
        {
            sb.Append(isTerminal
                ? """<li class="activity-empty">The run has finished.</li>"""
                : awaitingApproval
                    ? """<li class="activity-empty">Waiting for your approval in the Claude Code session.</li>"""
                    : """<li class="activity-empty">No step is recorded as running.</li>""");
        }

        foreach (var t in running)
        {
            var started = ParseTime(Str(t, "started_at"));
            var detail = Str(t, "detail");
            sb.Append($"""<li class="action"><span class="action-label">{Escape(StepLabel(t))}</span>""");
            if (started is { } s)
            {
                sb.Append($"""<span class="since" data-since="{Iso(s)}" data-prefix="started ">started {Ago(now - s)}</span>""");
            }

            if (!string.IsNullOrWhiteSpace(detail))
            {
                sb.Append($"""<span class="detail">{Escape(detail)}</span>""");
            }

            sb.Append("</li>");
        }

        sb.Append("</ul></section>");
    }

    private static void AppendTests(StringBuilder sb, JsonElement activity)
    {
        if (!activity.TryGetProperty("tests", out var tests) || tests.ValueKind != JsonValueKind.Array || tests.GetArrayLength() == 0)
        {
            return;
        }

        sb.Append("""<section id="test-status" class="activity-card"><h3>Tests</h3><ul>""");
        foreach (var t in tests.EnumerateArray())
        {
            var id = Str(t, "id") ?? "";
            var status = Str(t, "status") ?? "waiting";
            var reason = Str(t, "reason");
            var title = Str(t, "title");
            var detail = Str(t, "detail");
            var label = string.IsNullOrWhiteSpace(reason) ? status : $"{status} ({reason})";
            sb.Append($"""<li class="test-status" data-test="{Escape(id)}"><span class="test-id">{Escape(id)}</span>""");
            if (!string.IsNullOrWhiteSpace(title) && title != id)
            {
                sb.Append($"""<span class="test-title">{Escape(title)}</span>""");
            }

            sb.Append($"""<span class="test-badge {Escape(status)}">{Escape(label)}</span>""");
            if (!string.IsNullOrWhiteSpace(detail))
            {
                sb.Append($"""<span class="detail">{Escape(detail)}</span>""");
            }

            sb.Append("</li>");
        }

        sb.Append("</ul></section>");
    }

    private static void AppendEvents(StringBuilder sb, JsonElement activity)
    {
        if (!activity.TryGetProperty("events", out var events) || events.ValueKind != JsonValueKind.Array || events.GetArrayLength() == 0)
        {
            return;
        }

        var all = events.EnumerateArray().ToList();
        sb.Append("""<section id="recent-events" class="activity-card"><h3>Last events</h3><ul>""");
        foreach (var e in Enumerable.Reverse(all).Take(EventsShown))
        {
            var at = ParseTime(Str(e, "at"));
            var step = Str(e, "step") ?? "";
            var test = Str(e, "test");
            var status = Str(e, "status") ?? "";
            var detail = Str(e, "detail");
            sb.Append("""<li class="event">""");
            sb.Append($"""<span class="event-time">{(at is { } a ? a.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture) : "")}</span>""");
            sb.Append($"""<span class="action-label">{Escape(step)}{(string.IsNullOrEmpty(test) ? "" : " · " + Escape(test))}</span>""");
            sb.Append($"""<span class="event-status">{Escape(status)}</span>""");
            if (!string.IsNullOrWhiteSpace(detail))
            {
                sb.Append($"""<span class="detail">{Escape(detail)}</span>""");
            }

            sb.Append("</li>");
        }

        sb.Append("</ul></section>");
    }

    private static void AppendTimings(StringBuilder sb, JsonElement root, JsonElement timings, DateTimeOffset now, bool isTerminal)
    {
        sb.Append("""<section id="step-timings" class="activity-card"><h3>Elapsed per step</h3><ul>""");
        foreach (var t in timings.EnumerateArray())
        {
            var started = ParseTime(Str(t, "started_at"));
            var ended = Str(t, "ended_at");
            sb.Append($"""<li class="timing"><span class="action-label">{Escape(StepLabel(t))}</span>""");
            var status = Str(t, "status");
            if (status == "failed")
            {
                sb.Append("""<span class="test-badge unverified">failed</span>""");
            }

            if (ended is null && started is { } s && !isTerminal)
            {
                sb.Append($"""<span class="timing-secs since" data-since="{Iso(s)}" data-prefix="running " data-suffix="">running {Duration((now - s).TotalSeconds)}</span>""");
            }
            else if (t.TryGetProperty("seconds", out var secs) && secs.ValueKind == JsonValueKind.Number)
            {
                sb.Append($"""<span class="timing-secs">{Duration(secs.GetDouble())}</span>""");
            }
            else
            {
                sb.Append("""<span class="timing-secs detail">not measured</span>""");
            }

            sb.Append("</li>");
        }

        // The wall clock since the run started: the sum of steps double-counts critics that ran in parallel.
        if (root.TryGetProperty("seam", out var seam) && seam.ValueKind == JsonValueKind.Object
            && ParseTime(Str(seam, "started_at")) is { } runStart)
        {
            var end = isTerminal && ParseTime(Str(root, "timestamp")) is { } finished ? finished : now;
            sb.Append($"""<li class="timing timing-total"><span class="action-label">Run so far (wall clock)</span><span class="timing-secs">{Duration(Math.Max(0, (end - runStart).TotalSeconds))}</span></li>""");
        }

        sb.Append("</ul></section>");
    }

    private static string StepLabel(JsonElement t)
    {
        var step = Str(t, "step") ?? "";
        var test = Str(t, "test");
        var batch = t.TryGetProperty("batch", out var b) && b.ValueKind == JsonValueKind.Number ? b.GetInt32() : (int?)null;
        var name = step switch
        {
            "analysis" => "Analysis",
            "generate" => batch is { } n ? $"Generation (batch {n})" : "Generation",
            "critic" => "Critic",
            "repair" => "Repair",
            "recritic" => "Re-critic",
            _ => step
        };
        return string.IsNullOrEmpty(test) ? name : $"{name} {test}";
    }

    /// <summary>"45 s" / "2 min 05 s" / "1 h 02 min".</summary>
    public static string Duration(double seconds)
    {
        var s = (int)Math.Max(0, Math.Floor(seconds));
        return s < 60
            ? $"{s} s"
            : s < 3600
                ? $"{s / 60} min {s % 60:00} s"
                : $"{s / 3600} h {s % 3600 / 60:00} min";
    }

    private static string Ago(TimeSpan span) => Duration(span.TotalSeconds) + " ago";

    private static string Iso(DateTimeOffset t) => t.UtcDateTime.ToString("o", CultureInfo.InvariantCulture);

    private static DateTimeOffset? ParseTime(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : null;

    private static string? Str(JsonElement o, string name) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    private static string Escape(string? text) => HttpUtility.HtmlEncode(text ?? "");
}

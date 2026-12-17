---
title: Configuration
parent: Reference
nav_order: 2
description: "Complete reference for spectra.config.json at the repository root, created by spectra init: every section and key with its type, default and meaning."
---

# Configuration

Complete reference for `spectra.config.json`.

Related: [Getting Started](getting-started.md) | [CLI Reference](cli-reference.md)

---

SPECTRA is configured via `spectra.config.json` at the repository root. Run `spectra init` to create one with defaults.

## Full Schema

```json
{
  "source": { ... },
  "tests": { ... },
  "ai": { ... },
  "generation": { ... },
  "update": { ... },
  "suites": { ... },
  "coverage": { ... },
  "execution": { ... },
  "validation": { ... },
  "git": { ... },
  "dashboard": { ... },
  "selections": { ... },
  "profile": { ... }
}
```

---

## `source` — Documentation Source

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `mode` | string | `"local"` | Source mode; `local` is the only working value |
| `local_dir` | string | `"docs/"` | Path to the documentation folder. Ignored when `local_dirs` is a non-empty list. |
| `local_dirs` | string[] | — | Optional list of documentation folders, read in order. When non-empty it is the complete set of folders and `local_dir` is ignored (with a warning if `local_dir` names a folder that isn't in the list). Absent or `[]` means `local_dir` is the only folder. Manage it with `spectra config add-doc-dir` / `remove-doc-dir` / `list-doc-dirs`. |
| `space_name` | string | — | Accepted and ignored — the Copilot Spaces lookup was removed |
| `doc_index_dir` | string | `"docs/_index"` | Directory containing the v2 index layout (`_manifest.yaml`, `_checksums.json`, `groups/{suite}.index.md`). |
| `doc_index` | string | — | Legacy single-file path. Used only by the auto-migrator on first run after upgrading. New writes always use `doc_index_dir`. |
| `group_overrides` | object | `{}` | Per-document suite overrides: `{ "docs/path.md": "suite-id" }`. Consulted after frontmatter overrides and before the directory-default rule. |
| `max_file_size_kb` | int | `50` | Maximum file size to process |
| `include_patterns` | string[] | `["**/*.md"]` | Glob patterns for files to include |
| `exclude_patterns` | string[] | `["**/CHANGELOG.md"]` | Glob patterns for files to exclude (does NOT touch the analyzer-input filter; see `coverage.analysis_exclude_patterns` for that) |

### Several documentation folders

```json
{
  "source": {
    "local_dirs": ["docs/", "product/specs/"]
  }
}
```

- **One index, one criteria store.** Every folder feeds the same `docs/_index/` and `docs/criteria/`; a document that
  sits under two nested folders (`product/` and `product/specs/`) is indexed once.
- **Order matters only for ties.** The first folder holds the legacy `_index.md`, and a bare `source_refs` entry
  (`billing.md`) found in two folders resolves to the first one, with a note. Refs written repo-relative
  (`product/specs/billing.md#Totals`) are never ambiguous.
- **Suite names.** A document's suite is the first folder beneath the documentation folder that contains it, as
  before. When two folders both have, say, `auth/`, one keeps the plain `auth` and the other's documents go to
  `<folder name>-auth` (`specs-auth` for `product/specs/`); the run reports it once. The plain name stays with the
  folder that already had it in the index, so adding a folder never renames an existing suite, and a prefixed suite
  keeps its name when the plain one's folder is removed later. To rename a suite, pin its documents with
  `group_overrides` (or frontmatter `suite:`); pinned suites are never prefixed.
- **Missing folders** are reported on every run and skipped; they never fail a command.
- `include_patterns` and `exclude_patterns` match repo-relative paths in every folder. A folder of `.` (the repository
  root) skips hidden folders and SPECTRA's own output (tests, criteria, index).

## `tests` — Test Case Output

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `dir` | string | `"test-cases/"` | Test case output directory |
| `id_prefix` | string | `"TC"` | Prefix for test IDs |
| `id_start` | int | `100` | Starting number for first generated ID |

## `ai` — Generation Pacing (no provider/model routing anymore)

> `ai.providers` and the in-process critic were removed entirely along with the GitHub Copilot SDK.
> SPECTRA makes no model calls of its own. Generation and analysis run as ordinary turns in your
> interactive Claude Code session, and the critic runs as the `spectra-critic` subagent, on the model
> `ai.critic.model` names (see below). There is nothing left here to route to a provider or pick a
> generator model; a legacy config with `ai.providers` or old `ai.critic.*` keys still loads (those keys
> are ignored).
> See [Claude Code v2 vs. the GitHub Copilot SDK v1](claude-code-v2-migration.md) and the
> [AI models and cost](ai-models-cost-guide.md).

```json
{
  "ai": {
    "critic": { "model": "sonnet" },
    "generation_timeout_minutes": 5,
    "analysis_timeout_minutes": 2
  }
}
```

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `critic.model` | string | `sonnet` | The model the `spectra-critic` subagent runs on — an alias (`sonnet`, `opus`, `haiku`), a model id, or `inherit` (the session's model). One word that starts with a letter or digit (letters, digits, `.`, `-`, `_`, `:`, `[`, `]`). Anything else is ignored with a warning and `sonnet` is used — never `CONFIG_INVALID`. Optional (missing → `sonnet`). |
| `generation_timeout_minutes` | int | `5` | Accepted; nothing reads it since the in-process generator was removed. |
| `analysis_timeout_minutes` | int | `2` | Accepted; nothing reads it since the in-process analysis was removed. |

`ai.generation_batch_size` is read by nothing: the batch size is `generation.batch_size` (see below). An
existing config that still has it loads as before; `spectra init` no longer writes it.

To choose a model, pick it the same way you'd pick a model for any other Claude Code work
(`/model`, or your plan's default), because whatever your session is running when you drive
`spectra-generate`/`spectra-criteria`/`spectra-update` **is** the model doing that turn. See the
[AI models and cost](ai-models-cost-guide.md#choosing-a-session-model) for guidance on
Haiku/Sonnet/Opus trade-offs.

The critic model is `ai.critic.model`. `spectra init` and `spectra update-skills` write it into the
`model:` frontmatter field of `.claude/agents/spectra-critic.agent.md`, which is what Claude Code reads. After changing
the key, run `spectra update-skills`: an unedited agent file is rewritten with the new model, an edited one is never
overwritten (it is reported as customized). By default the critic runs on `sonnet`, independent of the model your
session generates with (dual-model verification); `inherit` makes it use the session's model. `update-skills` never fails
because of the config: when it is invalid, it warns, keeps the agent's installed model and refreshes everything else.
An invalid `ai.critic.model` alone doesn't make the config invalid: `update-skills` warns
`ai.critic.model <value> is not valid (…); using sonnet` and installs `sonnet`.

### `.spectra-debug.log` — no longer tracks per-call AI timing

Pre-v2, `.spectra-debug.log` recorded one line per SDK call (`ANALYSIS START/OK`, `BATCH
START/OK`, `CRITIC START/OK`) with model, provider, and elapsed time, because SPECTRA's own
process made those calls and could observe them. **SPECTRA doesn't make those
calls anymore**, since generation/analysis run as turns in your own Claude Code session, invisible to
the CLI process. There is nothing left for SPECTRA to time or log for those phases; `debug.enabled`
still exists (see [the `debug` section](#debug--debug-logging)) but the AI-call timing lines it used to produce
no longer apply. Track actual usage/cost through Claude Code's own session/usage indicators. See
the [AI models and cost](ai-models-cost-guide.md#tracking-what-youve-spent).

**Testimize lifecycle lines** are unaffected, because Testimize is an in-process NuGet library (not an
AI call), so `TESTIMIZE DISABLED/HEALTHY/DISPOSED` etc. still log normally when `debug.enabled` is
set.

### `ai.critic` — only `model`

Grounding verification runs as the `spectra-critic` subagent (`.claude/agents/spectra-critic.agent.md`). Its model is
`ai.critic.model` (above); its timeout and concurrency come from how Claude Code itself schedules subagent calls, not
from `spectra.config.json`.

**Legacy blocks.** Workspaces created while the critic still ran in-process still carry its block — the v1.45
template wrote `{"enabled": true, "provider": "github-models", "model": "gpt-5-mini"}`, later templates
`{"enabled": true, "model": "claude-sonnet-4-6", "max_concurrent": 1}`. Its `model` named a provider model, not a Claude
Code one. So an `ai.critic` block with **any** of the retired keys `provider`, `api_key_env`, `base_url`, `enabled`,
`timeout_seconds`, `max_concurrent` is legacy: its `model` is ignored and `sonnet` is used. `spectra validate` names the
retired keys and adds "ai.critic.model from the old in-process critic is ignored; set it again (alias, model id or
inherit) to choose the critic subagent's model"; `update-skills` prints the same sentence once with the model it
installed. To choose the critic's model, replace the block with `"critic": {"model": "<alias, model id or inherit>"}`.
No command ever fails because of `ai.critic` (a non-object block or a non-string model is ignored with a warning). See [Grounding Verification](grounding-verification.md) and
[Claude Code v2 vs. the GitHub Copilot SDK v1](claude-code-v2-migration.md).

## `generation` — Test Case Generation Settings

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `default_count` | int | `15` | Default number of test cases to generate |
| `require_review` | bool | `true` | Require interactive review before writing |
| `duplicate_threshold` | double | `0.6` | Similarity threshold for duplicate detection. (Earlier versions also used it for coverage; that is now `coverage_threshold`. For one release, a config without `coverage_threshold` whose `duplicate_threshold` is not 0.6 keeps using it for coverage, with a notice asking to set `coverage_threshold`.) |
| `coverage_threshold` | double | `0.6` | The analysis coverage threshold — a behaviour whose title is at least this similar to an existing test's title counts as already covered and is not generated. Optional (missing or `null` → 0.6); valid 0–1 (`CONFIG_INVALID` outside); outside (0, 1] the analysis warns (0 = every behaviour covered). |
| `categories` | string[] | `["happy_path", "negative", "boundary", "integration"]` | Test case categories to generate |
| `batch_size` | int | `8` | At most this many behaviors per generation batch in the analysis's generation plan. Optional; valid 1–50 (`CONFIG_INVALID` outside). |
| `critic_parallelism` | int | `4` | How many `spectra-critic` subagents the generator and the repairer start **at once** for a batch. The critics only read; their verdicts are still ingested by one call, so nothing else changes. `1` brings back the one-at-a-time behaviour. Optional; valid 1–16 (`CONFIG_INVALID` outside). Read at run time — no `update-skills` needed. |
| `repair` | string | `"auto"` | What happens to a **partial** test. `auto`: repair only the claims the test *invented* about behaviour; a partial whose unsupported claims are only test data, preconditions, environment or exact UI text the docs don't state is kept as partial with the reason `needs-doc-detail` (a repair cannot fix a gap in the docs). `ask`: ask once per batch before repairing. `off`: never repair; partial tests are written as partial (reason `repair-off`). Optional; `auto`, `ask` or `off` (`CONFIG_INVALID` otherwise). See [Grounding verification](grounding-verification#repair-and-missing-detail). |

For a fast live demo set `"critic_parallelism": 8` (or the number of tests per batch) and `"repair": "off"`, and keep `batch_size` at 8 or below
— see [Grounding verification](grounding-verification#speed).

## `analysis` — Behavior Analysis Categories

Controls how the AI categorizes testable behaviors during the analysis phase
(the `spectra-generate` skill runs it before generation, through `spectra ai compile-analysis-prompt`). See
[Customization > Behavior Categories](customization.md#3-behavior-categories)
for domain-specific examples.

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `categories` | object[] | (6 built-in) | Behavior classification taxonomy injected into the analysis prompt. |
| `categories[].name` | string | — | Category identifier (used in tags and breakdown). |
| `categories[].description` | string | — | One-line description injected into the AI prompt to guide classification. |
| `max_prompt_tokens` | int | `96000` | Pre-flight budget for the behavior-analysis prompt. When the estimated prompt exceeds this, the command exits cleanly with code `4` and an actionable error naming every candidate suite + token cost. Set to 0 to disable the check. Default leaves a 32K margin under the 128K context window for response + prompt template + ancillary content. |

Default categories:

```json
{
  "analysis": {
    "categories": [
      { "name": "happy_path", "description": "Core happy-path functionality" },
      { "name": "negative", "description": "Invalid input, unauthorized access, bad state" },
      { "name": "edge_case", "description": "Unusual but valid scenarios" },
      { "name": "boundary", "description": "Min/max values, exact limits, off-by-one" },
      { "name": "error_handling", "description": "System failures, timeouts, downstream errors" },
      { "name": "security", "description": "Auth checks, input sanitization, data exposure" }
    ]
  }
}
```

## `update` — Test Case Update Settings

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `chunk_size` | int | `30` | Number of test cases to process per AI call |
| `require_review` | bool | `true` | Require interactive review before applying |

## `suites` — Per-Suite Configuration

```json
{
  "suites": {
    "checkout": {
      "component": "checkout",
      "relevant_docs": ["docs/features/checkout.md"],
      "default_tags": ["checkout"],
      "default_priority": "high"
    }
  }
}
```

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `component` | string | — | Default component for test cases in this suite |
| `relevant_docs` | string[] | `[]` | Documentation files relevant to this suite |
| `default_tags` | string[] | `[]` | Default tags for generated test cases |
| `default_priority` | string | `"medium"` | Default priority for generated test cases |

## `coverage` — Coverage Analysis

See [Coverage](coverage.md) for how these settings are used.

```json
{
  "coverage": {
    "automation_dirs": ["tests", "test", "spec", "e2e"],
    "scan_patterns": [
      "[TestCase(\"{id}\")]",
      "@pytest.mark.manual_test(\"{id}\")"
    ],
    "file_extensions": [".cs", ".java", ".py", ".ts"],
    "criteria_file": "docs/criteria/_criteria_index.yaml",
    "file_patterns": ["*.cs", "*.ts", "*.js", "*.py", "*.java"],
    "attribute_patterns": ["..."],
    "test_id_pattern": "TC-\\d{3,}",
    "report_orphans": true,
    "report_broken_links": true,
    "report_mismatches": true
  }
}
```

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `automation_dirs` | string[] | `["tests", "test", "spec", "specs", "e2e"]` | Directories to scan for automation code |
| `scan_patterns` | string[] | (framework defaults) | Templates where `{id}` is replaced with test ID regex |
| `file_extensions` | string[] | `[".cs", ".java", ".py", ".ts"]` | File types to scan for test references |
| `criteria_file` | string | `"docs/criteria/_criteria_index.yaml"` | Path to acceptance criteria index |
| `criteria_dir` | string | `"docs/criteria"` | Directory containing per-document `.criteria.yaml` files |
| `file_patterns` | string[] | `["*.cs", "*.ts", "*.js", "*.py", "*.java"]` | Glob patterns for automation files (legacy) |
| `attribute_patterns` | string[] | (framework defaults) | Regex patterns for test attributes (legacy, use `scan_patterns` instead) |
| `test_id_pattern` | string | `"TC-\\d{3,}"` | Regex for matching test IDs |
| `requirements_file` | string | `"docs/requirements/_requirements.yaml"` | Path to requirements YAML index for requirements coverage analysis |
| `report_orphans` | bool | `true` | Report automation files not linked to any test case |
| `report_broken_links` | bool | `true` | Report tests referencing non-existent files |
| `report_mismatches` | bool | `true` | Report inconsistencies between index and files |
| `criteria_import.default_source_type` | string | `"manual"` | Default source type for imported acceptance criteria |
| `criteria_import.auto_split` | bool | `true` | Automatically split compound criteria into atomic ones during import |
| `criteria_import.normalize_rfc2119` | bool | `true` | Normalize RFC 2119 keywords (MUST, SHALL, SHOULD) in imported criteria |
| `criteria_import.id_prefix` | string | `"AC"` | Prefix for auto-generated acceptance criteria IDs |
| `analysis_exclude_patterns` | string[] | see below | Glob patterns whose matched documents are still indexed and counted in coverage but whose suites are flagged `skip_analysis: true` and excluded from AI analyzer prompts by default. Pass `--include-archived` on `spectra ai compile-analysis-prompt` / `spectra ai analyze` to override. The list **replaces** rather than merges with defaults; set to `[]` to disable all default exclusions. |
| `coverage_exclude_patterns` | string[] | `[]` (empty) | Glob patterns whose matched documents are dropped from the **documentation-coverage denominator only**. Excluded docs remain fully present in the document map for generation, analysis, and indexing, and are reported with a distinct `excluded` status. Defaults to empty (no implicit patterns), so unconfigured workspaces see unchanged coverage output. See [the three exclusion mechanisms](#the-three-exclusion-mechanisms) below. |
| `max_suite_tokens` | int | `80000` | Spillover threshold. When a single suite's `tokens_estimated` exceeds this, the indexer additionally writes per-doc files at `docs/_index/docs/{sanitized}.index.md` so finer-grained loading is possible. |

### Default `analysis_exclude_patterns`

```json
{
  "coverage": {
    "analysis_exclude_patterns": [
      "**/Old/**",
      "**/old/**",
      "**/legacy/**",
      "**/archive/**",
      "**/release-notes/**",
      "**/CHANGELOG*",
      "**/SUMMARY.md"
    ]
  }
}
```

Documents matching these patterns are still counted in coverage reports, though the exclusion only removes them from analyzer-facing prompts. To opt a single document back in despite a pattern match, add `analyze: true` to its frontmatter (planned for a future release).

### Example: `coverage_exclude_patterns`

```json
{
  "coverage": {
    "coverage_exclude_patterns": [
      "docs/release-notes/**",
      "**/SUMMARY.md"
    ]
  }
}
```

Documents matching these patterns are dropped from the documentation-coverage **denominator** and reported with a distinct `excluded` status. They remain in the document map for generation, analysis, and indexing; only the coverage percentage ignores them. The default is empty (`[]`): with no patterns configured, coverage output is unchanged from earlier releases.

### The three exclusion mechanisms

Spectra has **three** independent document-exclusion mechanisms. They are evaluated separately, so matching a document under one has no effect on the others. Choose by the scope you want to affect:

| Config key | Scope of effect | What it does | Default |
|------------|-----------------|--------------|---------|
| `source.exclude_patterns` | **Everything** | Total removal at discovery, so the document never enters the document map. Invisible to generation, analysis, indexing, **and** coverage. | `["**/CHANGELOG.md"]` |
| `coverage.analysis_exclude_patterns` | **Index / AI analysis** | The document is still indexed and **still counts in coverage**, but its suite is flagged `skip_analysis: true` and it is dropped from AI analyzer prompts. | `["**/Old/**", "**/old/**", "**/legacy/**", "**/archive/**", "**/release-notes/**", "**/CHANGELOG*", "**/SUMMARY.md"]` |
| `coverage.coverage_exclude_patterns` | **Coverage % only** | The document is dropped from the documentation-coverage denominator and reported `excluded`. It remains in the map for generation, analysis, and indexing. | `[]` (empty) |

> A document matched by `analysis_exclude_patterns` but **not** by `coverage_exclude_patterns` **still counts** against the coverage percentage. To stop a release-notes folder from dragging the coverage number down without removing it from generation/analysis, use `coverage_exclude_patterns`.

## `selections` — Saved Test Selections

Named test case selections for quick execution. Each selection defines filters that are evaluated across all suites at runtime.

```json
{
  "selections": {
    "smoke": {
      "description": "Quick smoke test — high priority test cases only",
      "priorities": ["high"]
    },
    "regression": {
      "description": "Full regression suite",
      "tags": ["regression"]
    },
    "auth-manual": {
      "description": "Manual auth tests without automation",
      "components": ["auth"],
      "has_automation": false
    }
  }
}
```

| Property | Type | Description |
|----------|------|-------------|
| `description` | string | Human-readable description shown when listing selections |
| `tags` | string[] | Filter by tags (OR within array) |
| `priorities` | string[] | Filter by priority (OR within array) |
| `components` | string[] | Filter by component (OR within array) |
| `has_automation` | bool | `true` = only automated test cases, `false` = only manual test cases |

Filters are combined with AND logic between types. Use the `list_saved_selections` MCP tool to preview how many test cases each selection matches, or start a run with `start_execution_run` using the `selection` parameter.

The default configuration includes a `smoke` selection that matches all high-priority test cases.

---

## `execution` — Execution Settings

This section currently has no configurable fields. During a run, the execution agent answers tester questions about a test step or expected result by reading that test case's `source_refs` documentation files directly, so no configuration is required.

> The former `copilot_space` / `copilot_space_owner` fields were removed and no longer have any effect. Existing config files that still carry these keys keep working, because the keys are simply ignored.

## `validation` — Test Validation Rules

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `required_fields` | string[] | `["id", "priority"]` | Fields required in test case frontmatter |
| `allowed_priorities` | string[] | `["high", "medium", "low"]` | Valid priority values |
| `max_steps` | int | `20` | Maximum test case steps allowed |
| `id_pattern` | string | `"^TC-\\d{3,}$"` | Regex pattern for valid test IDs |

## `git` — Git Operations

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `auto_branch` | bool | `true` | Create feature branches for generated tests |
| `branch_prefix` | string | `"spectra/"` | Branch name prefix |
| `auto_commit` | bool | `true` | Automatically commit generated test cases |
| `auto_pr` | bool | `false` | Automatically create pull requests |

## `dashboard` — Dashboard Generation

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `output_dir` | string | `"./site"` | Default output directory |
| `title` | string | — | Dashboard title (defaults to repository name) |
| `template_dir` | string | — | Custom template directory |
| `include_coverage` | bool | `true` | Include coverage analysis tab |
| `include_runs` | bool | `true` | Include execution history |
| `max_trend_points` | int | `30` | Maximum data points for trend charts |

## `profile` — Profile Loading

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `repository_file` | string | `"spectra.profile.md"` | Repository-level profile filename |
| `suite_file` | string | `"_profile.md"` | Suite-level profile filename |
| `auto_load` | bool | `true` | Meant to load profiles during generation; in 2.7.0 generation doesn't read `spectra.profile.md` ([Known limitation](generation-profiles.md#generation-profiles-spectraprofilemd)) |
| `validate_on_load` | bool | `true` | Validate profile structure on load |
| `include_in_validation` | bool | `true` | Include profile validation in `spectra validate` |

## `testimize` — Testimize Integration (Optional)

Disabled by default. **In 2.7.0 it no longer changes generated tests:** with `enabled: true` the analysis step
only asks the AI to list constrained input fields, which nothing uses yet. See
[Testimize Integration](testimize-integration.md).

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `enabled` | bool | `false` | Master switch. |
| `mode` | string | `"exploratory"` | Maps to Testimize's `TestCaseCategory`: `"exploratory"` → All, `"valid"` → Valid only, `"validation"` → Invalid only. |
| `strategy` | string | `"HybridArtificialBeeColony"` | Algorithm for multi-field suites: `Pairwise`, `OptimizedPairwise`, `Combinatorial`, `OptimizedCombinatorial`, `HybridArtificialBeeColony`. |
| `settings_file` | string? | `null` | Path to a `testimizeSettings.json` with per-type equivalence classes and ABC tuning. |
| `abc_settings` | object? | `null` | ABC algorithm tuning. Not read in 2.7.0. |

## `debug` — Debug Logging

Controls the append-only `.spectra-debug.log` diagnostic file. **Disabled by
default.** When off, no file is created and no disk I/O occurs for debug
logging, eliminating stale-file accumulation in CI environments.

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `enabled` | bool | `false` | Historically, every AI call (analyze, generate, critic, criteria extraction) wrote a timestamped line to the debug log. **SPECTRA makes none of those calls itself**, since generation/analysis/criteria/critic all run as turns/subagent calls in your own Claude Code session, invisible to this log. Testimize lifecycle lines (a non-AI, in-process library) still write normally. Best-effort; never blocks the calling code. |
| `log_file` | string | `".spectra-debug.log"` | Path to the log file. Relative paths resolve against the repo root. |
| `error_log_file` | string | `".spectra-errors.log"` | Path to the dedicated error log. Written only when `enabled` is `true` AND at least one error occurs during the run. On a clean run the file is not created or modified. Captures full exception type, message, response body (truncated to 500 chars), `Retry-After` header, and stack trace per failure. Follows the same `mode` semantics as `log_file`. |
| `mode` | string | `"append"` | Controls how the file is opened at run start. `"append"` prepends a separator + header block before each new run (useful for comparing multiple runs). `"overwrite"` truncates the file and writes just the header (keeps only the latest run). Any other value falls back to `"append"`. |

### What still gets logged (v2)

The AI-call line format (`model=… provider=… tokens_in=… tokens_out=…`), the per-run Run Summary
cost panel, and the dedicated error log (`.spectra-errors.log`) all described SPECTRA observing
its *own* SDK calls, which was pre-v2 behavior. None of it applies anymore: SPECTRA doesn't make those
calls, so it has nothing to time, count, or attribute cost to. What's left:

- **Testimize lifecycle lines** (`DISABLED`/`START`/`NOT_INSTALLED`/`UNHEALTHY`/`HEALTHY`/
  `DISPOSED`) still write normally, since Testimize is an in-process library call, not a model call.
- **`--verbosity diagnostic`** still force-enables `debug.enabled` for a single invocation.

To see what a generation/analysis/criteria/update run actually cost, use Claude Code's own usage
surfaces (your plan's usage indicator, or the API/Console token dashboard); see
[Tracking what you've spent](ai-models-cost-guide.md#tracking-what-youve-spent).

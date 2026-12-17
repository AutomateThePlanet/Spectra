# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [2.10.0] - 2026-12-17 — Several documentation folders

### Added

- **`source.local_dirs`: read documentation from several folders.** A workspace can list its documentation folders
  (`"local_dirs": ["docs/", "product/specs/"]`); when the list is non-empty it replaces `local_dir`, and `spectra` warns
  if `local_dir` names a folder that isn't in it. Every folder feeds the one doc index (`docs/_index/`) and the one
  criteria store (`docs/criteria/`); nested folders never index a document twice; a missing folder is reported on every
  run and skipped. Discovery, suite resolution, criteria, the source baseline and `update-triage`, `relink-sources` and
  git rename detection, `docs topology`, critic and repair source loading, `ai update`, `init` and `spectra config` all
  read the full set. The init template is unchanged.
- **`spectra config add-doc-dir` / `remove-doc-dir` / `list-doc-dirs`.** The first add on a single-folder workspace
  writes `[local_dir, <new>]`; removing the last folder is refused (exit 1); removing the folder `local_dir` names moves
  `local_dir` to the new first entry. `list-doc-dirs --output-format json` gives `{doc_dirs: [{path, exists}], source}`.
- **Suite names across folders.** When two folders produce the same suite name (`docs/auth/`, `product/specs/auth/`),
  the folder that already held the name keeps it (the first listed one on a first index) and the others get
  `<folder name>-<suite>` (`specs-auth`), marked in the manifest with `prefix_of`. Suite IDs never change when folders are
  added, reordered or removed, or on `--force`; names that still clash merge. Each new prefixed suite, cross-folder merge
  or kept prefix is reported once, in `docs index` warnings (JSON: a new `warnings` array, present only when non-empty).
- **Bare `source_refs` across folders.** A ref such as `billing.md` resolves against each folder in order; when two
  folders have the file the first wins with a note. Repo-relative refs are unchanged. A bare ref relinked after a rename
  is written relative to the folder that now holds the document.

### Fixed

- The dashboard's documentation coverage read a hard-coded `docs/` folder; it now reads the configured folders.
- A leading `**/` in `include_patterns` / `exclude_patterns` also matches files directly in the repository root (only
  reachable with a `.` documentation folder).

With only `local_dir` set, every command's output and every written file are byte-identical to 2.9.0.

## [2.9.0] - 2026-12-16 — Faster generation: parallel critics, no useless repair, live activity page

### Changed

- **Faster generation: the critics of a batch run in parallel.** The generator and the repairer used to start
  `spectra-critic` one test at a time, each in a fresh context that re-read the documentation. They now start the critics
  of a batch together — one message with one Agent call per test, in groups of at most `generation.critic_parallelism`
  (new, default 4, valid 1–16; `1` is the old behaviour). The critics only read; the verdicts are still ingested by one
  `ingest-verdict` call, and the analysis, the generation batches and every ingest stay single-writer. The cap reaches the
  agents through the `ingest-tests` and `ingest-update` results (`critic_parallelism`), so changing it needs no
  `update-skills`.
- **A repair no longer runs where it cannot help.** The critic's unsupported claims are now sorted: a partial test whose
  claims are only test data, preconditions, environment or exact UI text the document doesn't state is written as
  `partial` with `partial_reason: needs-doc-detail` instead of going through a repair and a second round of critics —
  a repair can't invent what the docs never say. Claims the test invented about behaviour (anything the critic marks
  hallucinated, a contradiction, a wrong boundary or arithmetic) are repaired as before. New `generation.repair`:
  `auto` (default, the rule above), `ask` (asks once per batch) or `off` (never repair; `repair-off`).
  `ingest-verdict` reports `repair`, `invented_claims` and `doc_detail_claims` per partial verdict, `audit-grounding`
  reports `repair` and gives a doc-detail partial the action `ground`, and `ingest-grounding --skip-repair` writes the
  partials the user declined to repair (`repair-declined`). The generate report lists "Needs doc detail".
- **Repair stays on the generation page.** The generate stepper has a "Repairing" step between Verifying and Completed;
  `compile-repair-prompt` and `ingest-update --keep-baseline` of a generate run no longer switch the page to a
  "Test Update" run with Classifying / Updating, and the re-critic after a repair belongs to the Repairing step.

### Added

- **Timings.** `.spectra-result.json` now carries `timings` — one entry per analysis, generation batch, critic, repair
  and re-critic with `started_at`, `ended_at` and `seconds` — and `timing_totals` (count, total and longest per step,
  wall clock); the final `run_summary` has `step_timings`. A step nobody reported as started has no `seconds` (not measured,
  never guessed). The progress page shows the elapsed time of every step.
- **Live activity on the progress page.** New `spectra ai progress-note --step analysis|generate|critic|repair|recritic
  [--test ID] --status started|done|failed [--detail "…"]`: it only appends to `.spectra/seam-run.json` (under a lock, so
  critics running in parallel can all call it) and re-renders the page; without a live run it changes nothing and still
  succeeds. The analyst, generator, critic and repairer call it once at the start and once at the end of what they do.
  The page lists what runs now with "started N s ago" (several when critics run in parallel), the status of every test
  (waiting / verifying / grounded / partial (reason) / repairing / done), the last 10 events with times and "last activity N s
  ago", and warns "No progress for 3 min – check the Claude Code session" when nothing was recorded for 3 minutes
  (not while it waits for your approval). The page shows only what the CLI recorded.
- **`.spectra/seam-run.lock` is gitignored.** The lock that serialises writes to the seam run state is now in the
  patterns `spectra init` and `spectra update-skills` offer (offered once, never re-added after you remove it) and in
  SPECTRA's own `.gitignore`.

## [2.8.0] - 2026-12-15 — The rich progress page is back, fixes found while upgrading the Calculator demo

2.7.1 was prepared but never published; everything in it ships here.

### Fixed

- **`spectra config <key> <value>` writes the type the config expects.** `spectra config generation.batch_size 2`
  wrote the string `"2"`, after which every command failed with `CONFIG_INVALID`. Numbers and booleans are now written
  as numbers and booleans, a list takes comma-separated values, and a value that does not fit (`two`, `2.5` for a
  whole number, an unknown key, a whole section) is refused with a clear message and leaves the file untouched.
- **The rich generation progress page is back.** Since 2.4.0 generation runs through the compile → in-session → ingest
  seam, which no longer wrote `.spectra-result.json`, so `.spectra-progress.html` was never fed and the skills used a
  throwaway page (`.spectra/seam-progress.html`) that polls `progress.json` with `fetch()`. Chrome blocks that on
  `file://`, so the page sat on "Waiting for progress.json…", and its badge said RUNNING while waiting for approval.
  The seam commands now feed the rich page again: `ingest-analysis` writes the analysis (categories, ISTQB
  techniques, recommended total) and the page says **Waiting for Your Approval**; `compile-prompt` and `ingest-tests`
  drive "batch n of m" and the tests written; `ingest-verdict`, `ingest-grounding` and `record-drop` drive the
  verification bar and the per-test list (grounded / partial / hallucinated, repaired, dropped); the new
  `spectra ai finish-seam-progress` completes the run with its summary. Criteria extraction and update runs feed
  their summary cards the same way. Token cards show only when real figures are passed (the CLI cannot see the
  agent's tokens). `spectra ai init-seam-progress` stays as an alias that starts the rich page (`--flow`, `--suite`),
  so older skills keep working; the fetch page is gone. The stepper of a generate run now shows its own "Verifying"
  step. Existing repositories get the leaner skills with `spectra update-skills`.
- **`spectra run` stores its database where the dashboard reads it.** 2.7.0 wrote runs to
  `.execution/.execution/spectra.db`, so the dashboard's Run History never saw them and the usual `.execution/*.db`
  gitignore rule did not cover the file. Runs are now stored in `.execution/spectra.db`; the first `spectra run`
  command moves an existing nested database (with its `-wal`/`-shm` files) once, and leaves both alone with a warning
  when both exist.
- **`spectra update-skills --dry-run` writes nothing.** It honours the global `--dry-run` option: it lists what would
  be updated ("Would update:") and ends with "Dry run — nothing written.". 2.7.0 ignored the option and wrote the
  files.
- **Documentation coverage no longer counts SPECTRA's own docs index** (`docs/_index.md`, `docs/_index/**`) as a
  document, in `ai analyze --coverage`, `docs changed` and the dashboard. A fully covered repository showed 7 of 8
  (87.5%) instead of 7 of 7.

### Documentation

#### Changed

- **Documentation site redesigned** (SPECTRA Docs v2 look, just-the-docs 0.12.0): new header, hero, right-hand nav,
  footer and design tokens; the nav stays visible while you scroll.
- **User docs rewritten around what you say to your AI agent.** Every guide follows one pattern: what to say, what you
  will see (real screenshots from the Windows Calculator demo), where the results are, and a collapsed "Under the
  hood". `usage.html` is now "Generate test cases"; the long workflow guide still ships in the `USAGE.md` that
  `spectra init` installs (`src/Spectra.CLI/Templates/USAGE.md`), separate from the website page.
- New pages: Extract acceptance criteria, Review flagged tests, Update tests when your docs change, Use SPECTRA in CI,
  Glossary, Coverage reference, AI agent installs. The Quality group is folded into Guides and Architecture;
  Development is now a short Contributing page. No URL was removed.
- Docs checked against the 2.7.0 code: generation does not read `spectra.profile.md`; the Testimize generation step is
  inactive since spec 099; generated tests keep the model's IDs (run `spectra doctor ids`); hallucinated tests are
  deleted with a drop record.
- Screenshots are captured at 2× with `docs/scripts/docs-screenshots/capture.js`, sized to the column, with a phone frame
  for mobile shots and a lightbox. Diagrams are one data-driven component (`_includes/flow.html`) instead of ASCII art.
- The live verification checklist and the full developer guide moved to `docs/contributing/` (repository only).

#### Added

- `docs/scripts/check-rendered-markdown.js`: fails when a built page shows raw Markdown.
- The docs workflow checks colour contrast with axe-core on every page (warnings only for now).
- `sitemap.xml` (jekyll-sitemap).
- The three 2.7.0 known-issue notes for these fixes were removed from the docs.
- SEO and discoverability: `llms.txt` and a build-time `llms-full.txt`, a JSON-LD graph (SoftwareApplication, TechArticle,
  BreadcrumbList), social preview image and Twitter card, meta descriptions on every page, a 404 page (noindex), and
  a sitemap that leaves out internal pages.
- Docs header and footer follow the automatetheplanet.com structure (December 2026); code blocks are shared with the
  BELLATRIX docs, prompts to the agent are prompt blocks.

#### Repository

- Internal working notes, specs and the progress-page snapshot moved out of the public repository; examples use neutral
  names. `docs/scripts/sync-atp-header` takes the website path from an argument or `ATP_WEBSITE_DIR`.
- `publish.yml` publishes to nuget.org with Trusted Publishing (a short-lived key from the GitHub OIDC token, job
  environment `release`) instead of the `NUGET_API_KEY` secret.

## [2.7.0] - 2026-10-27 — SPECTRA for the other AI agents (`spectra init --agent`)

### Added

- **`spectra init --agent <list>`** installs SPECTRA for GitHub Copilot, Cursor, Devin (`windsurf`), Codex CLI, Gemini CLI
  (enterprise), Antigravity CLI (`agy`), Kiro CLI and OpenCode, next to or instead of Claude Code: the 16 skills, the six
  subagents in each agent's own format and tool names, and an always-on instructions file (`.github/instructions/`,
  `.cursor/rules/`, `.devin/rules/`, `.agents/rules/`, `.kiro/steering/`, or one SPECTRA block in `AGENTS.md` /
  `GEMINI.md` pointing at `.spectra/spectra.instructions.md`). `--agent auto` detects the agents already installed, else
  the one agent whose folder is in the repository. Names, aliases and detection match BELLATRIX Agent, so both tools can be
  installed in one repository.
- A skills folder several agents read is written once, and `.claude/skills/` / `.claude/agents/` are reused by agents
  that read them when Claude is installed.
- `.spectra/manifest.<agent>.json` per agent: re-runs refresh SPECTRA's files, skip files you edited (unless
  `--regenerate`) and remove files a newer version no longer installs when you did not edit them.
- `spectra` allowlist entries for the agents that document a project-level one (`.cursor/cli.json`, `.devin/config.json`,
  `opencode.json`), merged by key.
- `--dry-run` with `--agent` writes nothing and prints every planned file, decision and skip.
- On an initialised repository `--agent` adds agents without `--force` and leaves `spectra.config.json` and the Claude
  files alone.
- New page: [Live verification checklist](docs/live-verification-agents.md) per agent.

### Unchanged

- `spectra init` without `--agent` writes exactly the same files as 2.6.0 (pinned by a golden test), plus one notice line
  on stderr in human output naming the other agents. Skill, subagent and prompt content for Claude Code, and every
  workflow (generation, critic, verdicts, repair, review, execution), are unchanged; the content for the other agents is
  the same text with Claude-specific wording replaced at install time.
- `spectra update-skills` refreshes only the Claude install; re-run `spectra init --agent <agent>` for the others.

### Known limitation

- The critic's isolated, mandatory run is enforced by the platform only in Claude Code. In the other agents the critic
  runs when the agent follows the skill's instruction to start it. A critic gate enforced by the CLI is planned.

## [2.6.0] - 2026-10-27 — Doc-change update workflow, stable criteria IDs, lower token use

### Highlights

What 2.5.0 and 2.6.0 (Specs 078–103) change for you, in short — the sections below have the detail:

- **Tests stay current when the docs change.** `spectra ai update-triage` tells you, without a model, which tests a doc
  change touches and why (LOAD, LIGHT, COSMETIC, REMOVED, RELINK, …), grouped by what changed; the `spectra-update`
  skill relinks renamed docs (read-only git), edits the affected tests group by group with the old and new section
  text in the prompt, re-verifies them with the critic and acknowledges the rest. The new
  [When documentation changes](docs/usage.md#when-documentation-changes) guide walks the whole flow.
- **Criterion IDs are stable.** Re-extraction keeps an ID when the requirement is reworded, never reuses one, keeps one
  criteria file per document, and shows you every changeset.
- **Edits never damage your files** — unknown keys, comments and body sections survive every write (2.5.0).
- **Nothing is marked verified that wasn't.** An edit drops the old verdict; stale verdicts are refused; grounding is
  written only for the tests the critic confirmed; `audit-grounding` says exactly what each test still needs.
- **Smaller conversations.** Generation, updates and criteria extraction run in subagents, and generation works in
  section-sized batches that skip behaviours your tests already cover.
- **Lower token use.** The critic reads only the doc sections a test cites (not whole documents, which used to be cut
  off at 8,000 characters) and runs inside the subagents; the skills stay under 16k characters, with the detail moved
  to `reference.md`. The critic now uses its prompt template, so its ISTQB and arithmetic checks apply again.
- **Safer workspace commands** — `update-skills` never overwrites a file you edited, `suite delete` and `delete` clean
  up dependents and leftovers, `validate` fails on unparseable tests.
- **Faster** — each ingest reads the suite once; read-only commands parse less.
- **Docs, help and agent guidance describe the product as it is** — no more `spectra ai generate` or
  `--extract-criteria` anywhere you are told to run something (Spec 100).
- **A durable human review record.** `review-flagged --action accept|feedback|delete` records who reviewed a flagged
  test, when and why in its grounding block; the record survives re-verification and repair, and a fresh review
  quiets the next `partial` re-raise once.

### Changed (Spec 079)

- **Re-extraction keeps criterion IDs.** `spectra ai compile-extraction-prompt` now lists the document's existing
  criteria (`id`, `text`, `source_section`), and the model returns an existing `id` for a criterion that
  expresses the same requirement, even when reworded. `spectra ai ingest-criteria` accepts that optional `id`
  and honours it only when it belongs to this document and appears once; anything else exits **7**
  (`INVALID_CRITERION_ID`) and writes nothing. A criterion without an `id` keeps its ID when its normalised text
  (markup, whitespace and case ignored) is unchanged, and then its stored text is kept verbatim.
- **IDs are never reused and unique across the repository.** New IDs come from `id_high_water_marks` in
  `_criteria_index.yaml` (committed, per prefix such as `AC-CHECKOUT`) instead of "the highest number in this
  doc's file". `ai analyze --import-criteria` uses the same allocator and merges before numbering, so a
  re-import consumes no numbers.
- **Every ingest reports a changeset**: `changeset` in the JSON result (`added`, `modified` with old/new text,
  `removed` with `referencing_tests`/`test_ids` from the test indexes, `metadata` by field), plus `written`,
  `duplicate_ids` and `migration`. A human summary is always printed — on stderr in JSON mode, so stdout stays
  exactly the JSON. When nothing changed, nothing is written.
- **One criteria file per document**, mirroring its path: `docs/a/login.md` → `docs/criteria/docs/a/login.criteria.yaml`.
  `source_doc` is stored repository-relative with `/`, however `--doc` was typed.
- **New `spectra docs migrate-criteria [--dry-run]`** moves an existing workspace to the new layout (IDs
  preserved, idempotent, collisions reported). `ingest-criteria`, `docs retire`, `docs apply-move` and
  `--import-criteria` run it automatically before they write; `docs changed` and `compile-extraction-prompt` only
  warn.
- **`spectra docs changed` reports `deleted` and `moved` documents**, plus `duplicate_ids`, `migration_needed` and
  `warnings`. It compares normalised paths and stays read-only.
- **New `spectra docs retire --doc <path> [--dry-run]`** retires a deleted document's criteria (index entry and
  file) and reports every criterion as removed with the tests still referencing it. **New `spectra docs
  apply-move --from <old> --to <new> [--dry-run]`** keeps a moved document's criteria and IDs without re-extraction.
- **The `spectra-criteria` skill** applies moves, previews deleted documents and retires them only after you
  confirm, and ends with a combined changeset summary including tests that reference removed criteria.
- Criteria writers take `.spectra/criteria.lock` (added to the `spectra init` gitignore list), so concurrent
  writers never lose an index update or issue the same ID.

### Fixed (Spec 079)

- Any rewording of a criterion used to give it a new ID, silently breaking the `criteria:` links in tests.
- Removed criteria's numbers were handed out again, and two documents with the same component (including
  same-named files in different folders) produced duplicate IDs.
- `docs/a/login.md` and `docs/b/login.md` wrote the same `login.criteria.yaml` and overwrote each other.
- The model's `source_section` was silently dropped when the extraction response was parsed.
- A corrupt criteria file (or criteria index) was read as empty, restarting numbering; write paths now fail loud
  with `CRITERIA_FILE_UNREADABLE`.
- `spectra ai update` crashed on duplicate criterion IDs; it now uses the first definition and warns.
- `source_doc` typed with backslashes or `./` never matched, so the document stayed `new` in `docs changed`.
- The criteria index read-modify-write had no lock and a shared temp-file name.

### Changed (review fixes, Spec 080)

- **Config is loaded one way.** Every criteria command and the critic/repair compilers load
  `spectra.config.json` through one loader. A malformed or invalid config is always an error (exit 1,
  `spectra.config.json is invalid: …`); no command falls back to defaults on a config it could not parse (that
  fallback emptied `existing_criteria` and churned IDs). A missing config gives the built-in defaults to read
  commands (`compile-extraction-prompt`, `compile-critic-prompt`, `compile-repair-prompt`,
  `compile-repair-batch`, `docs changed`) and exit 1 (`No spectra.config.json found. Run 'spectra init' first.`)
  to write commands (`ingest-criteria`, `docs retire`, `docs apply-move`, `docs migrate-criteria`,
  `ai analyze --import-criteria`). **`spectra docs changed` with no config now runs on the defaults** instead of
  exiting 1.
- **A source directory outside the repository works.** With `source.local_dir: ../product-docs/docs`, refs into
  that folder resolve for `ai update` and the critic/repair compilers. Refs outside both the repository and the
  source directory are still refused, and the message now says so ("outside the repository and the configured
  source directory") instead of "not found".
- **A rejected ingest reports `"outcome": "Rejected"`** (was `Extracted` with `success: false`). Exit codes are
  unchanged.
- **Failure output is always one JSON document in JSON mode.** `compile-extraction-prompt` failures carry a
  `warnings` array (document not found → `DOCUMENT_NOT_FOUND`, unreadable → `DOCUMENT_UNREADABLE`); the early
  errors of `ingest-criteria` (config, `--from` file not found) use the same failure shape as the other criteria
  commands.

### Fixed (review fixes, Spec 080)

- `spectra ai update` wrote orphan marks and updates to `{id}.md` instead of the test's own file, creating a
  second file with the same ID when the name differed, and `--delete-orphaned` deleted nothing (2.5.0).
- YAML comments in test frontmatter were lost or moved on rewrite: a comment above a key belonged to the key
  before it, and a leading comment travelled with the first key. Comments and blank lines now stay with the key
  below them; the header stays at the top and trailing comments at the end. A removed key takes the comment above
  it with it (2.5.0).
- The known frontmatter keys were listed twice (parser and writer); they now come from one list, guarded by a
  test against the frontmatter model (2.5.0).
- Shared (pre-2.6 collided) criteria files: `compile-extraction-prompt` offered the other document's criteria (so
  ingest rejected the IDs and the document could never be re-extracted), `docs apply-move` copied and relabelled
  them, and a document leaving the file left its criteria behind, so they existed twice and a retired document's
  criteria kept counting in coverage. All four now use the per-criterion `source_doc` provenance, and a document
  leaving a shared file takes its criteria out of it.
- Tags that differed only in order or case counted as a change and rewrote the criteria file; they now compare as
  a set.
- The text normaliser treated any `<letter…>` span as an HTML tag, so `total<limit and qty>5` lost text and two
  different criteria could compare equal. Only well-formed tags of known HTML elements are stripped now.
- `docs changed` had its own copy of the criteria-file scan; it now shares the criteria store's.
- The `spectra-criteria` skill had no instruction for exit 1 from `ingest-criteria`, `apply-move` and `retire`;
  it now reports the error code and stops for that document, retrying once on `LOCK_TIMEOUT`.

### Changed (review fixes, Spec 081)

- **Config sections a command doesn't read are never required.** A `spectra.config.json` without an `ai` section is
  accepted by every criteria and compile command (none of them reads it). Each command checks only the sections it
  reads. If one of those is missing, a read command (`compile-critic-prompt`, `compile-repair-prompt`,
  `compile-repair-batch`, `docs changed`) uses that section's built-in defaults and prints a warning naming it. A write
  command (`ingest-criteria`, `docs retire`) exits 1 with `spectra.config.json is invalid: missing '<section>' section`.
  `coverage` stays optional. Malformed JSON and wrong types are still exit 1 everywhere.
- **One failure shape for the criteria commands.** In JSON mode, every failure of `compile-extraction-prompt`,
  `ingest-criteria`, `docs retire`, `docs apply-move` and `docs migrate-criteria` is one document on stderr:
  `{ "command", "success": false, "error_code", "errors", "warnings" }`, plus `outcome` on ingest failures and
  `missing_input` on compile refusals (`error_code: "MISSING_INPUT"`). `compile-extraction-prompt` no longer emits
  `refused` or `message`. Exit codes and human-mode output are unchanged.
- **More doc markup is ignored when comparing criteria.** The normaliser also strips `figure`, `figcaption`, `details`,
  `summary`, `section`, `article`, `aside`, `caption`, `col`, `colgroup`, `tfoot`, `center`, `font`, `picture`, `source`,
  `big`, `tt`, `wbr`, `samp`, `dfn`, `bdi`, `bdo`, `ruby`, `rt`, `rp`, `input`, `video`, `audio` and `iframe` tags,
  and accepts bare boolean attributes (`<td nowrap>`, `<details open>`). Comparisons such as `a<b and c>d`, and
  placeholder words such as `<data>`, `<time>`, `<label>` and `<header>`, stay text.

### Fixed (review fixes, Spec 081)

- In a shared (pre-2.6) criteria file, a criterion whose `source_doc` was stored as an absolute path belonged to no
  document. Re-extraction changed every ID, and retire and apply-move left the criteria behind. Ownership, and the
  index lookup in `compile-extraction-prompt`, `docs changed` and the write commands (incl. `--dry-run`), now compare
  repository-relative paths.
- A test file's keep-chomped block value (`|+`, `>+`) lost its trailing blank lines when the key after it was removed
  on rewrite. Those lines now stay with the value.

### Changed (review fixes, Spec 082)

- **Criteria writes require `coverage`, not `tests`.** `ingest-criteria`, `docs retire`, `docs apply-move`,
  `docs migrate-criteria` and `ai analyze --import-criteria` exit 1 with
  `spectra.config.json is invalid: missing 'coverage' section` when `coverage` (where criteria are written) is
  missing, also under `--dry-run`, and write nothing. A missing `tests` section, which only feeds the
  referencing-test counts, is now a warning for `ingest-criteria` and `docs retire`, not an error.
  `compile-extraction-prompt`, `compile-critic-prompt` and `docs changed` warn and use the default criteria location
  when `coverage` is missing.
- **A section set to `null` is treated as missing.** Before, it failed validation in every command, and
  `"coverage": null` crashed.
- **Named config error codes.** In JSON mode, config failures carry `error_code` `CONFIG_MISSING`, `CONFIG_INVALID`
  or `CONFIG_SECTION_MISSING` instead of `null`. `ai analyze --import-criteria`'s `ErrorResult` gains `error_code`.
  `compile-critic-prompt` and `docs changed` now report a config failure in JSON mode as the shared failure
  document, where before it was a plain text line. Human-mode wording is unchanged. The `spectra-criteria` skill names
  the codes.

### Fixed (review fixes, Spec 082)

- Capitalised placeholders that share a name with an HTML element (`<Source>`, `<Summary>`, `<Section>`, `<Input>`,
  `<Details>`, `<Caption>`) were stripped as markup, so a change inside one went unnoticed. A tag now counts as markup
  only in HTML form: lowercase, closing, with attributes, or opened and later closed (`<P>Para</P>`).

### Changed (review fixes, Spec 083)

- **One config rule; no section is ever required.** It replaces the per-section rules of the Spec 081 and 082
  entries above:
  - no `spectra.config.json`: read commands use the defaults, and write commands exit 1 with `CONFIG_MISSING`;
  - a config that isn't valid JSON, isn't an object, can't be read, or has duplicate top-level keys (including keys
    that differ only in case): exit 1 with `CONFIG_INVALID`;
  - `source` or `tests` missing or `null`: the defaults, plus one warning, only in the commands that read that section;
  - `coverage` missing or `null`: the defaults, with no warning;
  - anything else: ignored.

  **`CONFIG_SECTION_MISSING` is removed.**
- **`spectra init` writes a `coverage` section** (`criteria_dir: docs/criteria`, `criteria_file:
  docs/criteria/_criteria_index.yaml`), so new workspaces show where criteria go. Existing workspaces need no change.
- **When criterion text counts as HTML.** A known element name in angle brackets is markup only as:
  - a closing tag;
  - a tag with attributes;
  - a self-closing bare tag;
  - a lowercase `<br>`, `<hr>` or `<wbr>`;
  - or an opening tag closed later with exactly the same spelling.

  Lowercase placeholders with no matching close (`<source>`, `<summary>`) are now text, and so is `<Summary>` when
  only `</summary>` follows. Known residual: a lowercase placeholder with its exact lowercase close later in the text
  counts as markup.

### Fixed (review fixes, Spec 083)

- **Criteria commands were broken in every real workspace.** The Spec 082 entry above made `ingest-criteria`,
  `docs retire`, `docs apply-move`, `docs migrate-criteria` and `--import-criteria` refuse a config without
  `coverage` (`CONFIG_SECTION_MISSING`). It also made `compile-extraction-prompt`, `compile-critic-prompt` and
  `docs changed` warn about `coverage` on every run. But the config `spectra init` writes had no `coverage` section,
  and neither do workspaces created before this release. The rule had been checked against the typed default config
  and test fixtures, never against the init template. New end-to-end tests now run the real `spectra init`, and a
  workspace without `coverage`, through the whole criteria workflow.
- **Duplicate keys.** A config with an exact duplicate top-level key crashed the command with an unhandled exception.
  Keys that differ only in case were silently resolved to the last one, possibly `null`. Both are now `CONFIG_INVALID`.

### Added (Spec 084 — source change baseline, Phase 2a)

- **Deterministic change detection for test updates, without git.** Each suite gets a committed
  `test-cases/{suite}/_source-baseline.json`: per test, a fingerprint of every doc section its `source_refs` point at
  (`file#anchor` → that heading through to the next heading of the same or a higher level; no anchor → the whole
  file) and of every criterion it links. Normalised section snapshots live in `.spectra/source-snapshots/` (committed,
  shared, never pruned). Anchors match tolerantly (lowercase letters and digits only), so GitBook, GitHub and
  generator-style anchors all find "Create customer records".
- **`spectra ai update-triage (--suite <s> | --all-suites) [--no-auto-ack] [--dry-run]`** reports each test's state
  since its baseline — UNCHANGED, COSMETIC (markup/whitespace/case only; acknowledged automatically), LIGHT, LOAD (a
  number, a modal word such as must/should/not, or more than `update.light_threshold_words` words changed), REMOVED,
  CRITERIA_CHANGED, CRITERIA_REMOVED — buckets each test by its worst state, groups tests with the same changes
  (`update.group_size`), and says why (`numbers: 10gb→50gb`). Tests without a baseline are UNBASELINED, never
  changed. Compact JSON on stdout, word diffs in `.spectra/update-triage.json`, the summary table in every mode.
  A 2,500-test workspace triages in about 2 s.
- **`spectra ai update-ack --suite <s> (--ids a,b | --group <gid>)`** acknowledges reviewed tests (refreshes their
  baseline, never their files). A group that changed since triage is refused (`TRIAGE_STALE`); a test that still
  lists a REMOVED ref or criterion is refused (`REF_REMOVED` / `CRITERION_REMOVED`).
- **`spectra ai source-baseline --init (--suite <s> | --all-suites) [--force]`** adopts current content as the
  baseline for tests that have none — run it once in a workspace created before this release.
- **Config:** optional `update.group_size` (default 10) and `update.light_threshold_words` (default 12). Missing or
  `null` → the defaults, silently; the init template doesn't carry them.

### Changed (Spec 084)

- **`ingest-tests` and `ingest-update` record baselines.** They take `.spectra/baseline.lock` and load the suite
  baseline before persisting (`LOCK_TIMEOUT` / `BASELINE_UNREADABLE` persist nothing), then record the persisted
  tests' entries; their success JSON gains a `baseline` object. Their content and schema failures (exit 5/6) are
  unchanged.
- **The `spectra-update` skill drives triage:** summary → REMOVED / CRITERIA_REMOVED for review (fix the ref, or
  delete the test with `spectra-delete`) → which buckets to edit (LOAD only, recommended, includes
  CRITERIA_CHANGED; LOAD + LIGHT; chosen groups; report only) → the existing edit loop → `update-ack` for tests kept
  as they are. The `spectra-generate` / `spectra-execute` update rows point at `update-triage --dry-run`.
- **`spectra init`** gitignores `.spectra/baseline.lock` and `.spectra/update-triage.json`.
- **Legacy:** `spectra ai update` and `TestClassifier` are unchanged but no longer used by any skill.

### Fixed (Spec 084)

- **Non-ASCII output on Windows.** The CLI now writes UTF-8 (no BOM) to stdout and stderr. A redirected stream —
  how the skills read every command — used the legacy console code page, so characters such as `→`, `—` or `Ü` in
  JSON results and compiled prompts arrived as `?` or a control character.

### Fixed (review fixes, Spec 085)

- **Anchors find headings with markup or explicit IDs.** A ref now matches a heading by its text with HTML, links and
  a trailing `{#…}` block removed, then by an explicit ID (`id="…"`, `{#id}`), then by a GitHub duplicate suffix
  (`#setup-1` = the second "Setup"). Under 084, refs to GitBook `<a id>` headings, `{#id}` headings and link headings
  never resolved, so they were never baselined (partial for ever), and a plain heading that later gained such markup
  turned REMOVED. Adding an anchor tag, a link or a custom ID to a heading is now COSMETIC. Refs to plain, emphasised
  and inline-code headings resolve exactly as before, and no fingerprint changes. `no_tests` shows cleaned heading
  text.
- **An unparseable test file no longer loses its baseline.** No writer prunes a suite's baseline while any of its test
  files fails to parse; each one warns, naming the files.
- **A rebuild keeps dead refs.** `ingest-update`, `source-baseline --init --force` and `update-ack` keep the previous
  fingerprint of a ref or criterion the test still lists but that is gone, so it keeps showing as REMOVED /
  CRITERIA_REMOVED until the test drops it.
- **Meaning flips are LOAD.** Negations, exceptions and quantifiers (no, never, none, can't, don't, without, unless,
  except, always, all, any, every …) join the LOAD words; a curly apostrophe counts as a straight one.
- **Repairs keep the baseline.** `spectra ai ingest-update --keep-baseline` (single and `--all`) leaves existing
  fingerprints alone and only adds entries for new refs and criteria. The `spectra-generate` repair batch and
  `spectra-review-flagged` pass it, so a repaired test no longer drops out of triage with a doc change pending.
  `baseline.mode` and `warnings` are new in the ingest JSON.
- **The console is left alone.** The 084 UTF-8 fix set the console's output encoding, which also switched the terminal
  window's code page for the rest of the session. Now only redirected stdout and stderr get a UTF-8 writer.

### Added (Spec 086 — git-aware relinking, Phase 2b)

- **Renamed docs are relinked, not lost.** Triage has a new bucket, **RELINK** (above REMOVED): a referenced file is
  missing and git history names the file it was renamed or moved to (`why: renamed to <path>`; groups split by
  target). It covers refs and tests without a baseline too, so a restructure made before the first baseline is found.
- **`spectra ai relink-sources (--suite <s> | --all-suites) [--min-similarity N] [--dry-run]`** rewrites only the
  ref's path (anchor and quoting kept, the rest of the file byte-identical), updates `_index.json`, moves the baseline
  key with its **old** fingerprint (so content the rename also changed shows at the next triage), and clears orphan
  status when every ref then resolves. One rename scan per repository; renames to two places, chains ending at a
  missing file and targets outside the repo/source dir are never candidates.
- **History bootstrap.** `source-baseline --init --from-date <ISO date>` (each repository's last commit at or before
  the date) and `--from-ref <rev> --owner <path>` fill missing entries from the docs as they were, following renames
  back. Existing fingerprints are never changed; refs that didn't exist then stay unbaselined with the reason.
- **`spectra docs topology`** lists the repositories (submodules included) that own the referenced docs, and the docs
  in none, with the reason.
- **The update skill relinks first.** `spectra-update` previews `relink-sources --dry-run`, asks, relinks only on a
  yes, re-triages, and offers `--init --from-date` after relinking for a first-time setup. Its REMOVED step points at
  `--min-similarity` for heavier-edited renames.
- **Read-only git, never required.** Only `rev-parse`, `log`, `show`, `ls-files` and `cat-file` run, with
  `GIT_OPTIONAL_LOCKS=0` and `core.quotepath=false`; no `index.lock` is ever created and SPECTRA never writes to a
  repository. Without git (or outside a repository) everything works as under 085 with a reason.

### Changed (Spec 086)

- A missing file's REMOVED reason now names the git reason: `not found; no git`, `not found; not in a git repository`,
  `not found; no rename found at 90% similarity`, `not found; ambiguous rename`, … (was `not found`).
- `update-ack` refuses a test with a RELINK ref (`REF_REMOVED`, naming `relink-sources`), on `--ids` and `--group`, and
  never creates an entry for one. New refusal code `GIT_REF_UNAVAILABLE` (exit 4) for an unusable `--from-ref` /
  `--owner`.

### Fixed (review fixes, Spec 087)

- **A submodule that isn't checked out is a setup problem, not deleted docs.** In a clone made without
  `--recurse-submodules`, refs into the empty submodule were REMOVED as "no rename found" and the update skill offered
  to delete the tests. Now they are REMOVED with `not found; submodule not checked out: <path> (run git submodule update
  --init)` — never RELINK — in one unchunked group per submodule; triage notes and every `source-baseline --init` warn
  `N reference(s) from M test(s) point into submodule <path>, which isn't checked out …`, even when nothing is baselined
  yet; `relink-sources` and the bootstrap report the reason; and the skill tells the user to initialise the submodule
  and re-run triage instead of offering a review, a delete or a baseline.
- **SPECTRA never runs a `git.exe` from the workspace.** Git was started by its bare name, which Windows also looks up
  in the current folder. Now git is the first `git.exe` / `git` in an absolute PATH entry, started by that path with
  arguments passed one by one — for every git call and for the execution identity (`git config user.name`).
- **An inherited git environment no longer redirects a call.** Inside a git hook (or a shell with `GIT_DIR`,
  `GIT_INDEX_FILE`, `GIT_CONFIG_PARAMETERS` …) SPECTRA's calls read the outer repository, so renames in submodules
  vanished, and injected config could become the execution identity. Every git process now gets the environment
  without those variables.
- **Renames are found when only the casing differs.** On Windows and macOS a ref like `docs/User-Guide/Setup.md`
  for a file git records as `docs/user-guide/setup.md` is now matched ignoring case (git's casing in the new ref;
  two paths differing only in case are `ambiguous rename`), in relinking and in the bootstrap. Linux stays exact.
- **The bootstrap uses the chosen threshold and reports a failed history read.** `source-baseline --init --from-*`
  accepts `--min-similarity` (50–100, as for `relink-sources`; also in the JSON `from`), and a failed "renames since"
  read leaves the refs unbaselined with `git history unavailable: …` instead of reading them from the wrong path.

### Added (Spec 088 — update prompt context, Phase 3)

- **The edit prompt shows the doc.** `compile-update-prompt` now carries each referenced section as it is now (raw),
  the previous version (the baseline snapshot, labelled normalised: lowercased, markup removed), triage's reasons and
  the words that changed. Unchanged sections are shown as they are; unbaselined ones say the previous version is
  unavailable; refs that no longer resolve give triage's reason (REMOVED, RELINK, submodule) and no text.
- **Only linked criteria.** The criteria block lists exactly the criteria the tests link, marked `changed since
  baseline` or `removed`; the suite-wide and repo-wide fallbacks are gone.
- **One prompt per group.** `compile-update-prompt --suite <s> --group <G>` (validated like `update-ack --group`:
  `TRIAGE_MISSING` / `GROUP_NOT_FOUND` / `TRIAGE_STALE`) lists each shared section and criterion once and each test
  once under `### TEST <id>`. Identical inputs give byte-identical prompts.
- **Unchanged = reviewed.** An edit identical to the original (line endings and trailing whitespace aside) is not
  written; `ingest-update` reports `unchanged` and rebuilds the test's baseline, as `update-ack` would (not with
  `--keep-baseline`).
- **`ingest-update --all` cleans up and reports per test.** `results` gives each staging file's outcome (`written` /
  `unchanged` / `failed` with a code, including the new `NO_ORIGINAL`, `ID_MISMATCH`, `UNREADABLE`); consumed files
  are deleted after the baseline is recorded, failed ones are kept, so a second `--all` no longer re-ingests leftovers.
- **The update skill edits per group**: compile `--group`, stage one file per test, one `ingest-update --all`, report
  updated / unchanged / failed, retry a failure at most twice with `--test-id`.

### Changed (Spec 088)

- `compile-update-prompt` refuses (exit 4) only when a test has nothing to reconcile against (`NOTHING_TO_RECONCILE`:
  no resolvable ref and no existing linked criterion), when the prompt exceeds `analysis.max_prompt_tokens`
  (`PROMPT_TOO_LARGE`), or for a group with a customised template from before 088 (`TEMPLATE_OUTDATED`); it follows
  the 083 read rule (defaults without a config). Refusals use the shared failure shape.
- The built-in `test-update` template uses `source_diff`, `acceptance_criteria`, `tests` and `profile_format`. A custom
  template without `{{tests}}` / `{{source_diff}}` still works for `--test-id` (sections through `current_source`)
  with a warning to run `spectra prompts reset test-update`.
- `ingest-update` single form: JSON gains `unchanged`. The `--all` JSON gains `unchanged` and `results`; the human
  summary lists each test and is printed in JSON mode too (stderr).

### Fixed (review fixes, Spec 089)

- **Update edits and critic repairs no longer share a staging folder.** A file kept after a failed ingest was picked up
  by the other flow's next batch and ingested in that flow's baseline mode — a leftover repair ingested by the update
  flow marked pending doc changes as reviewed. Now `ingest-update <suite> --all` reads only `.spectra/updates/<suite>/`
  and `--all --keep-baseline` reads only `.spectra/repairs/<suite>/repaired-<id>.json`, where `spectra-generate`'s
  repair loop now stages its repairs.
- **A staged file holding several tests fails loud.** Only the first test of a staged array was used and the file was
  deleted. An edit (staged file or `--from`) must now hold exactly one test object; more than one fails with
  `MULTIPLE_TESTS`, naming the count and the ids, and nothing is written (exit 5 in the single form; a kept `failed`
  file in a batch).
- **Returning a test unchanged no longer hides a substantive change.** An identical edit rebuilt the baseline whatever
  was pending, so a missed LOAD change vanished from triage. Without `--keep-baseline`, an unchanged test with a
  baseline entry is now classified as triage would: UNCHANGED, COSMETIC and LIGHT are `unchanged` (recorded, as
  before); LOAD, CRITERIA_CHANGED, REMOVED, CRITERIA_REMOVED and RELINK are the new outcome `unchanged_pending` — nothing
  recorded, `bucket` and `why` in the result, the change still in triage. `spectra-update` asks the user per group to
  acknowledge or edit again (LOAD / CRITERIA_CHANGED) and never acknowledges on its own; for REMOVED, CRITERIA_REMOVED
  and RELINK it says the docs changed again since triage and asks for a new triage.
- **Criteria without a baseline value are no longer shown as unchanged.** The edit prompt labels them
  `(not baselined — compare the test with the current text)`, like sections.
- **A batch with failed files says so.** `ingest-update --all` exits 8 when at least one staged file failed (0 when
  none did; `unchanged_pending` is not a failure); the JSON is unchanged. Both skills read `results` and retry instead
  of stopping.
- **The staging folders are gitignored.** `spectra init` adds `.spectra/updates/` and `.spectra/repairs/`; `spectra
  update-skills` now applies the same list to existing workspaces (plain `init` still refuses on them).

### Added (Spec 090 — re-verification after update edits, Phase 4)

- **Edited tests are re-verified.** `spectra-update` gains a re-verify step after each group: it asks once per run
  (default yes), runs the critic on each written test, writes the verdicts, and repairs a partial or hallucinated test
  once (`.spectra/repairs/`, `ingest-update --all --keep-baseline`, re-critic, `--repaired --repair-attempts 1`). Still
  partial → flagged for review. Still hallucinated → it stops for that test and asks you (edit again, restore from git,
  or delete via the delete skill); the update flow never drops or deletes a test. The summary lists grounded, flagged,
  hallucinated and unverified tests.
- **Verdicts are tied to the content they judged.** `compile-critic-prompt` writes
  `.spectra/verdicts/critic-input-<id>.json` (the test's content fingerprint). `ingest-verdict` and `ingest-grounding`
  refuse a verdict whose test changed since: `VERDICT_STALE` (exit 4) in single mode, `skipped_stale` / `stale` with
  `--all`.
- **`ingest-update --dry-run`** (single and `--all`): the same outcomes and exit code as a real run; nothing written,
  no lock taken.

### Changed (Spec 090)

- **An update edit drops the test's critic verdict.** A written edit (with or without `--keep-baseline`) removes the
  critic grounding block in the same write and deletes the verdict file and fingerprint record. A Manual verdict is kept
  and reported (`manual_verdict_kept`). `unchanged` / `unchanged_pending` touch nothing.
- **`ingest-grounding` never overwrites a Manual verdict:** `MANUAL_VERDICT` (exit 4) with `--test`, `skipped_manual` /
  `manual` with `--all`.
- **`compile-repair-prompt` accepts hallucinated verdicts** (partial as before), so the update flow can repair instead of
  dropping a test that existed before.
- **`audit-grounding` lists every indexed test.** Tests without a verdict file are judged by their grounding block
  (critic block → its verdict, Manual → `manual`, none → verdict `none`, `action_needed: critic`); the summary gains
  `unverified`. Entries for tests with a verdict file are unchanged.
- **`spectra delete` cleans up after the update workflow.** It also removes the deleted tests' baseline entries (under
  the baseline lock), their `updated-` / `repaired-` / `failed-` staging files and their verdict files; the JSON adds
  `baseline_entries_removed`, `staging_files_removed`, `verdict_files_removed` and `warnings`, and `--dry-run` lists
  them. Legacy `ai update --delete-orphaned` deletes through the same service.

### Fixed (Spec 090)

- **An edited test no longer keeps a verdict given to different content.** `ingest-update` copied the original's
  grounding block onto the edit, so an edited test stayed "grounded".
- **`spectra delete` no longer damages dependents.** The `depends_on` cleanup matched any `- <ID>` line in the file
  (body steps included), missed the scalar form `depends_on: TC-101`, read the dependent's id from the first `id:` line
  anywhere, and collapsed every run of blank lines in the file. Now ids come from the parsed frontmatter and a scalar
  `depends_on` naming a deleted test is dropped through the lossless writer; nothing else in the file changes.
- **A failed staging file no longer fails every later batch (089 review).** It is renamed to `failed-<id>.json`, which
  `--all` never reads; `results[].file` gives that path, and a later successful ingest of the id deletes it.
- **`update-skills` respects your `.gitignore` (089 review).** It only adds patterns never offered to the workspace
  before (recorded in the skills manifest as `gitignore_offered`), so a removed pattern stays removed; it never creates
  a `.gitignore` (it says `no .gitignore; add: …`); it counts a pattern present only on a whole matching line, honours
  `!pattern`; and it appends without changing existing bytes, in the file's own newline style, naming what it added.

### Fixed (review fixes, Spec 091)

- **A failed critic run no longer revives an old verdict.** After a test changed outside `ingest-update` (a hand edit,
  `relink-sources`, a restore from git), a critic run that compiled the prompt but wrote no verdict paired the old
  verdict with a record matching the new content, and the next grounding batch wrote it. The fingerprint record now
  has `compiled_at`; a verdict file written more than 2 s before it is `VERDICT_STALE` ("older than the last critic
  prompt") in `ingest-verdict` (`--from`, `--all`) and `ingest-grounding` (`--test`, `--all`). Times, not contents, are
  compared, so a new verdict identical to the old one is still accepted.
- **`--all --repaired` no longer marks unrepaired tests as repaired.** It wrote `repaired: true` blocks for every test
  with a fresh verdict and no block, including a test whose repair failed to ingest. `ingest-grounding --all` gains
  `--ids a,b` (unknown ids → `not_found`), and `--all --repaired` without it is refused with `IDS_REQUIRED` (exit 4).
  Both skills pass exactly the re-critiqued tests; `spectra-update` retries a failed repair ingest at most twice and
  then reports "repair failed" instead of re-critiquing it.
- **Kept hallucinated tests are named, not counted as errors.** In `ingest-grounding --all`, a hallucinated verdict for
  a test that still exists (kept by the update flow for the user) is `skipped_hallucinated` / `hallucinated`, and the
  human summary says `TC-140: hallucinated, waiting for review`. Unreadable verdict files and refused writes are still
  `errors`. The human summary of the batch now also goes to stderr in JSON mode.
- **The critic agent describes the compile correctly:** it writes only the fingerprint record, never the verdict, and
  calls no model.
- **Invalid option combinations on `ingest-grounding` are refused:** `--test` with `--all` (where `--all` used to win)
  and `--ids` without `--all` exit 1 with a plain message.

### Changed (Spec 092 — update and criteria subagents, Phase 5)

- **The update and criteria skills orchestrate; subagents do the heavy work.** A large update no longer fills the
  conversation with doc sections, edit prompts, test JSON and verdicts, and criteria extraction no longer pulls whole
  documents into it:
  - `spectra-update` hands each triage group to the new `spectra-updater` subagent (compile → edit → stage → ingest,
    bounded retries) and partial / hallucinated tests to the new `spectra-repairer`; it routes each edited test by the
    critic's one-line answer instead of reading verdict files, and keeps every user decision (buckets, REMOVED review,
    relink, `unchanged_pending`, still hallucinated). A "Context budget contract" says what the main session never
    reads.
  - `spectra-criteria` hands each changed document to the new `spectra-extractor` subagent; moves, retirements and
    migration stay in the main session with your confirmation.
  - Every per-test outcome, baseline summary, warning and criteria changeset line (added, modified old → new, removed
    with referencing tests, metadata) is relayed to you, built from the subagents' returned lines.
- **The critic ends with one line:** `<id> | <verdict> <score>` or `<id> | failed: <reason>`.
- **Every bundled agent installs to `.claude/agents/`** by one rule (nothing goes to `.github/agents/`); `spectra init`
  installs four agents and `spectra update-skills` adds the three new ones to an existing workspace.
- No CLI command, flag, config key, prompt template or file format changed.

### Changed (Spec 093 — generate subagents, Phase 5b)

- **The generate skill orchestrates; subagents do the heavy work.** Analysis runs in the new `spectra-analyst`
  subagent, which returns the recommendation and a batch plan (up to 8 behaviours from one document per batch); after
  your approval each batch is generated by the new `spectra-generator` subagent; partial tests are repaired by
  `spectra-repairer`. Documents, prompts, test JSON and verdicts stay out of the main conversation, and the assistant
  relays every returned line. The final report lists every created test by id and title with its outcome.
- **A test the critic could not judge is kept unverified** instead of being regenerated: the critic runs once more,
  and if there is still no verdict the test gets no grounding block and is listed under "Unverified (critic could not
  judge)" (it shows as `none` / `critic` in `audit-grounding`).
- **`ingest-verdict --suite S --all` returns per-test `results`** (`{id, verdict, score, gate}`) and takes `--ids a,b`
  (unknown ids → `not_found`); counts and lists are unchanged. Its human summary also goes to stderr in JSON mode.
- `spectra init` installs six agents; `spectra update-skills` adds the analyst and generator to existing workspaces.

### Fixed (092 review findings, Spec 093)

- **Tests are routed by the verdict the CLI classified**, in both the generate and the update skill — never by the
  critic's self-reported line; a disagreement leaves the test unverified, and a test is only dropped when both agree.
- **The repairer reports every file it ingests**, including leftover repair files, by id.
- **Every written edit or repair is re-verified or listed unverified** — a leftover from an earlier group, an "edit
  again", or a re-edit after "still hallucinated" no longer loses its verification silently.

### Changed (Spec 094 — section-scoped generation batches, Phase 5c)

- **The analysis saves a generation plan.** `ingest-analysis` resolves each behaviour's `source` (now the most specific
  `doc#anchor` it comes from) with the baseline's section rules, numbers the behaviours `B1…`, and writes
  `.spectra/generation-plan/<suite>.json`: batches of up to `generation.batch_size` (new, default 8, 1–50) behaviours
  from neighbouring sections of one document, with the section fingerprints. Its JSON adds `plan`, `planned_total`,
  `count_rule`, `batches`, `unresolved` and `notes`; its human summary (stderr in JSON mode) lists the batches.
  Behaviours whose source doesn't resolve form an `unsourced` batch, generated by reading the docs.
- **`compile-prompt --batch <id>`** compiles one batch: its behaviours, each of its doc sections once and only their
  acceptance criteria — the generator subagent reads no docs. Refusals (exit 4): `PLAN_MISSING`, `BATCH_NOT_FOUND`,
  `PLAN_STALE` (a section changed since the analysis), `MISSING_INPUT`, `PROMPT_TOO_LARGE`. The mode and warnings go to
  stderr.
- The analyst copies the CLI's batch lines; the generator takes a batch id; the generate skill passes batch ids, never
  generates a 0-count batch, and offers to re-run the analysis after a stale or oversized batch (then asks again).
- `ingest-analysis` loads `spectra.config.json` through the checked loader (a missing config is `CONFIG_MISSING`).

### Fixed (Spec 094)

- **No batch is dropped any more:** every batch gets at least one test; the counts add up to `recommended` whenever
  there are at least as many tests as batches (the 093 analyst dropped batches whose share rounded to 0).
- **Generation prompts no longer name tools that don't exist** (`ListDocumentationFiles`, `ReadTestIndex`,
  `CheckDuplicates`, `GetNextTestIds`) or say to read docs "ON-DEMAND"; count mode says to read the docs with the file
  tools and that ids are assigned when the tests are ingested.
- `documents_analyzed` counts documents, not sections, when sources name sections.

### Fixed (review fixes, Spec 095)

- **`already_covered` / `recommended` count behaviours, per behaviour.** A behaviour is covered when an existing test
  of the suite has a title at least `generation.duplicate_threshold` similar (default 0.6); `covered_by` names that test.
  Before, a suite with any test or criterion reported its test count as "already covered" — a suite with 50 tests
  recommended 0 for an analysis that found 12 new behaviours.
- **The generation plan batches only uncovered behaviours.** Covered behaviours stay in the plan with `covered_by`,
  are listed (`covered` in the JSON, `covered: <title> (<test>)` lines, "Already covered — not generated" in the generate
  skill) and never reach a batch prompt; each batch's count is one per uncovered behaviour. Before, batch prompts asked
  for tests of covered behaviours while the counts excluded them.

### Fixed (Spec 096 — workspace safety, Phase 6 part 1)

- **`spectra update-skills` never overwrites an edited file.** `init` recorded templates, the profile,
  `CUSTOMIZATION.md` and `USAGE.md` under relative keys, but `update-skills` looked them up by absolute path, found no
  record and overwrote an edited copy whenever the bundled content changed. The skills manifest now has one key form
  (repo-relative, `/`); older manifests are normalised on load (two records for one file both count; an absolute key
  from another location is re-rooted by its install path, and only an unrecognised one is dropped, with one summary
  warning). A file with no record is recorded when it equals the bundled content and otherwise skipped:
  `skipped (no record — it may have been edited); run spectra prompts reset <id> or delete it to get the new version`.
- **`spectra suite delete` cleans dependencies like `spectra delete`.** A single-value `depends_on` in another suite is
  cleared through the lossless writer; a list or unparseable one is warned about and left alone. Before, a regex removed
  every indented `- <id>` line in other suites' files (body included) and collapsed their blank-line runs. The suite's
  staging folders (`.spectra/updates/<suite>/`, `.spectra/repairs/<suite>/`), generation plan and its tests' verdict and
  fingerprint-record files are removed too; `--dry-run` lists all of it. JSON adds `dependents_cleaned`, `warnings`,
  `leftovers_removed` (`leftovers` in a dry run); the human summary goes to stderr in JSON mode.
- **`spectra show <id>`** finds tests through the suite folder plus the index's bare `file` (the legacy `suite/file` form
  still works). Before, it missed every test written since 073.
- **`spectra validate` fails on parse errors:** exit 1, status `failed`, `<n> error(s) found.`, and the parse errors in
  the JSON `errors`. Before, a suite whose tests didn't parse reported "Validation passed".
- **`.gitignore`:** the shared list gains `.spectra/verdicts/` and `.spectra/dropped-tests.json` (`update-skills` offers
  them once). What was offered is recorded in `.gitignore` itself as `# spectra-offered: …` lines, so a pattern the
  team removed is never re-added from a teammate's clone.
- **`spectra delete` is faster** (2,500 tests: 3.8 s → 1.1 s): targets resolve through the suite indexes, only files that
  mention `depends_on` have their frontmatter read, only targets and their single-value dependents are parsed in full,
  and the files are read in parallel. Same results.
- **Repository:** `.gitattributes` keeps `*.sh` at LF, so the acceptance scripts run in bash with `core.autocrlf=true`.
- **Tests:** the `WorkingDirectory` collection is defined (no longer runs in parallel), and `ProfileFormatLoaderTests`
  asserts a heading the usage guide has — the suite is fully green for the first time since 078.
- **`ai.generation_batch_size`** is no longer written by `init`; it was read by nothing. `generation.batch_size` (094)
  is the batch size. An existing config that has it still loads.

### Fixed (Spec 097 — verification hardening, Phase 6 part 2)

- **Grounding blocks only for confirmed tests.** The generate skill's critic step and the update skill's re-verify step
  now call `ingest-grounding --all --ids <the tests the critic confirmed>` (skipped when there are none). Before, the
  call had no ids: a test reported unverified still got a `grounded` block, and leftover verdicts of other tests were
  written too, inflating `written` (a false "expected N" warning).
- **`audit-grounding` tells the truth and stays small.** It lists only the suite's indexed tests (other suites' and stray
  verdicts were listed before), flags a verdict the ingest would refuse as stale (`stale: true`, `action_needed:
  critic`, `summary.stale`), and gains `--action critic|repair|review|none` and `--ids` filters (the summary keeps
  covering the whole suite). The generate skill resumes with `--action repair`, so only the tests to repair reach the
  session.
- **No repair from a stale verdict.** `compile-repair-prompt` refuses it with `VERDICT_STALE` (exit 4);
  `compile-repair-batch` leaves it out of its manifest and lists it on stderr under `stale`.
- **One clock.** A verdict is compared with its fingerprint record's own file time (the same file system as the
  verdict), not with `compiled_at` (the CLI's clock). On a network share or container mount with a skewed clock, every
  new verdict was refused as stale.
- **An empty `--ids` means "not given"** in `ingest-grounding` and `ingest-verdict` (it processed nothing before); with
  `--repaired` it is still `IDS_REQUIRED`.
- **`--dry-run` works** on `ingest-grounding --all`, `ingest-verdict` and `ingest-analysis`: the same JSON (plus
  `dry_run: true`) and exit code, nothing written. The global flag was accepted and ignored before — these commands
  wrote anyway. `ingest-grounding --test … --dry-run` is refused (exit 1).
- **The critic's model is configurable:** `ai.critic.model` (default `sonnet`; an alias, a model id, or `inherit`) is
  written into the installed critic agent by `init` and `update-skills`. The agent used to pin `claude-sonnet-4-6`, and
  nothing selected it. The dead in-process critic classes (`CriticFactory`, `CriticModelResolver`, `ICriticRuntime`)
  and the unused `ai.critic` members are removed.

### Fixed (Spec 098 — correctness fixes, Phase 6 part 3)

- **Pre-069 configs work again.** An `ai.critic` block with a key of the removed in-process critic (`provider`,
  `api_key_env`, `base_url`, `enabled`, `timeout_seconds`, `max_concurrent`) is legacy: its `model` (e.g. the v1.45
  template's `gpt-5-mini`) is ignored with a notice and the critic runs on `sonnet`. An invalid `ai.critic.model` (e.g.
  `openai/gpt-4.1`, a number) is a warning, never `CONFIG_INVALID` — before, it failed every command that loads the
  config, and `update-skills` installed `gpt-5-mini` as the critic's model.
- **`audit-grounding` actions come from the verdict:** no block + grounded → `ground` (only the block is missing),
  partial → `repair`, hallucinated → `review`. `--action ground` is new; the summary gains `pending_ground` /
  `pending_review`. The generate skill's resume path grounds, repairs and reports by action — it used to repair all
  three.
- **`suite delete` reports each verdict file once**, under the new `verdict_files_removed`; `leftovers` /
  `leftovers_removed` list only staging folders and the generation plan.
- **`update-skills` keeps the newest manifest record.** A file recorded under two pre-096 keys keeps the hash SPECTRA
  wrote last (or every candidate, in a new `candidates` field, when that can't be told); a user who restores that
  content gets the file updated again instead of "customized" forever.
- **A critic repair never baselines a test.** `ingest-update --keep-baseline` leaves a never-baselined test without an
  entry (`baseline.left_unbaselined`), so triage keeps listing it; it used to record a full entry at the current docs.
- **Heading anchors.** Only a whole `id=` attribute is a heading id (`data-id`, `aria-id` were ids); a heading with an
  image also matches GitHub's anchor (`## ![logo](x.png) Setup` ↔ `#setup`); an id-only heading change against a
  snapshot stored by 084 is cosmetic.
- **Group update prompts** show each test's own state of a criterion (`AC-1 (unchanged)` / `AC-1 (not baselined)`)
  when the group's tests see it differently.
- **`compile-prompt --batch` in `count_fallback`** warns "the documentation changed since the analysis; behaviour
  titles may be outdated" instead of refusing with `PLAN_STALE`; batch mode still refuses.
- **`generation.coverage_threshold`** (default 0.6, 0–1) decides per-behaviour coverage; `duplicate_threshold` is
  duplicate detection only (one release of fallback, with a notice, for a tuned `duplicate_threshold`). The init
  template writes it.

### Changed (Spec 099 — performance and cleanup, Phase 6 part 4)

No behaviour change: every command writes the same files and prints the same JSON, text and exit codes (a golden check
over a real-init workspace, captured on the 098 build, guards it).

- **Ingest reads the suite once.** `ai ingest-tests` and `ai ingest-update` (single, `--all`, `--keep-baseline`) parse
  each test file of the suite once per call; recording the baseline used to parse the whole suite again (N instead of
  2N parses).
- **Each document's headings are scanned once per run** by triage, update prompts, batch prompts and plan resolution
  (one scan per document instead of one per ref and per lookup).
- **Read-only commands no longer capture the lossless-writer layout** (`validate`, `show`, `index`, triage, audit,
  coverage, dashboard, the compile commands, `ingest-analysis`, `ingest-verdict`, `review-flagged` listing). Commands
  that rewrite tests keep it, and the writer now refuses a test read without it instead of rewriting the file
  canonically.
- **`ai ingest-update --all` parses each staged file's JSON once** (it was parsed three times).
- **Dead code removed** — what the in-process generator, the Copilot SDK, the in-process critic and the MCP adapter
  (Specs 058/059/069/070) left behind: the agent tool registry and its tools, the Testimize generation chain, the
  interactive selectors, the session store, presenters, the critic response parser, the Copilot auth/usage helpers,
  and the `Microsoft.Extensions.AI.Abstractions` package reference.
- **Build:** the four compiler warnings are fixed, and the CLI and Core projects treat warnings as errors in every
  configuration (NuGet vulnerability advisories stay warnings).
- **Tests:** the CLI test suite runs in about 7 minutes again (597 s → 418–445 s on the reference machine): shared
  init and git fixtures start fewer processes; no test was weakened, and only tests of deleted code were removed.

### Changed (Spec 100 — docs and guidance, Phase 6 part 5)

Text only: no condition, exit code, JSON key or written-file set changed (the 099 golden check proves it).

- **Docs describe the current product.** README and every user guide present generation, criteria extraction, updates
  and verification through the skills and the real commands; `spectra ai generate`, `spectra auth`, `ai.providers`,
  the in-process critic keys, `ai analyze --extract-criteria` and SPECTRA's MCP server appear only as history. A guard
  test keeps it that way, and `docs/cli-reference.md` now documents every command (`ai init-seam-progress`, `list`,
  `config` and its automation-dir commands, `open`, `prompts`, `run list-active` were missing).
- **New guide: [When documentation changes](docs/usage.md#when-documentation-changes)** — docs changed → criteria →
  triage → relink → REMOVED review → group edits → unchanged/pending → re-verify → acknowledge → what to commit, with
  one worked example whose commands are checked against the CLI.
- **`depends_on`** is documented as one test id; a list is not supported (`validate` reports it, `delete` warns).
- **Help and messages that named removed commands now name the skills:** `config --help` (keys `source.local_dir`,
  `tests.dir`), `run` and `ai update` descriptions (`ai update` is marked legacy), `docs index --skip-criteria` /
  `--include-archived` (accepted, ignored), the init next-step hints (the Copilot Spaces hint is gone), the comments in
  the criteria files `init` writes, the coverage report's and the prompt compilers' "no criteria" text, the dashboard's
  empty-criteria text, the token pre-flight suggestion (`compile-analysis-prompt --doc-suite`,
  `analysis.max_prompt_tokens`), the legacy `ai update` messages, and the run report footer ("Generated by SPECTRA").
  Four bundled skills/agents name the right commands and key. `update-skills` refreshes unedited installed copies;
  `USAGE.md` / `CUSTOMIZATION.md` you edited are kept (delete one and run `update-skills` to get the new text).
- **Agent guidance:** CLAUDE.md is rewritten to the current state (≤ 150 lines; checked against the command tree and the
  folders), AGENTS.md points to it, and PROJECT-KNOWLEDGE.md / architecture-v5.md are marked historical.
- **Constitution 2.1.0:** CLI command contracts instead of MCP tools; the JSON-mode rule (stdout is only the JSON, the
  human summary goes to stderr); the agent writes only `.spectra/` staging inputs that a validated ingest reads;
  batch ingest commands support `--dry-run`.

### Changed (Spec 101 — token economy follow-up)

Fewer tokens per authoring run; only what the critic sees and how the skills and agents are packaged change.

- **The critic reads the sections a test cites.** `compile-critic-prompt` gives each anchor ref's section (with its
  subsections) and each anchor-less ref's whole file, instead of each referenced document whole. Before, every document
  was cut at 8,000 characters, so a cited section deep in a long document could be missing from the critic's prompt;
  now it is there. An anchor that no longer matches a heading gives the whole document with a note. The critic still
  sees no acceptance criteria — it never did (the criteria were loaded and dropped; that unused load is gone).
- **`compile-critic-prompt --full-docs`** gives the pre-101 input (whole documents) — the escape hatch for one test,
  and the baseline of the quality comparison. The `spectra-critic` agent passes it only when asked (`full_docs: true`).
- **The critic runs inside the work subagents.** `spectra-generator`, `spectra-updater` and `spectra-repairer` start
  `spectra-critic` for each test they wrote (a fresh context per test, on `ai.critic.model`), classify the verdicts with
  one `ingest-verdict --all --ids` call and return one verdict line per test (`<id> | verdict <v> <score>`,
  `critic-disagrees …` or `unverified: …`). The skills route by those lines exactly as before; grounding, drops and
  deletes stay in the main session's CLI calls. When nested subagents are off (`CLAUDE_CODE_MAX_SUBAGENT_SPAWN_DEPTH=1`),
  the subagent returns `critic: not run` and the main session runs the critic itself.
- **The update skill asks "Re-verify the edited tests with the critic now? (recommended)" before the first group is
  edited** (it used to ask when the first edited test came back), and passes the answer to the updater and repairer.
- **Lean skills.** `spectra-generate` and `spectra-update` SKILL.md are under 16,000 characters each, so all of each
  comes back after Claude Code compacts a long run. Command tables, exit codes, the bucket list, the resume procedure
  and examples moved to `reference.md` next to each SKILL.md; `init` and `update-skills` install and refresh it under
  the 096 rules (an edited one is kept). The NON-STOP contract and the `written == 0` guard are unchanged, word for word.
- **Agent frontmatter Claude Code reads.** The six bundled agents drop `disable-model-invocation` and `context: fork`
  (skill fields, ignored on a subagent); each description now starts "Only for use by the … skill" and says not to
  delegate to it directly, so Claude picks the skill (and its triage or analysis) instead of the agent.

### Fixed (Spec 102 — review fixes for 101 and the critic prompt template)

- **The critic uses its prompt template.** `compile-critic-prompt` now builds the critic's instructions from
  `critic-verification.md` (`.spectra/prompts/` if present and valid, else the bundled one) in every form and doc mode.
  Since Spec 055 it had used a built-in prompt without the template's ISTQB "Technique Verification" (037) and
  "Arithmetic Verification" (075) sections, and an edited template was ignored. Verdicts may change because the critic
  now applies those checks. The test and documents the critic sees are unchanged.
- **Refs that differ only in case reach the critic together.** On Windows and macOS, `docs/Auth.md#login` plus
  `docs/auth.md#logout` gave the critic only the Login section, and an anchor-less mixed-case ref didn't give the whole
  file. Refs are now grouped by file with the resolver's own comparer.
- **A test title can't be read as a verdict.** The generator reports a created test as `<id> | created: <title>`;
  a title such as "Verdict banner is shown" no longer looks like a `<id> | verdict …` line.
- **The ambiguous-anchor warning** ("more than one heading shares the anchor key") appears only for a section the critic
  actually gets, not for one absorbed into another cited section.

### Changed (Spec 102)

- **A repair that changed nothing is not judged again.** The repairer starts the critic only for `written` repairs;
  an `unchanged` repair keeps the verdict that sent it to repair, which comes back from the same
  `ingest-verdict --all --ids` call and is routed as before. The skills' fallback (`critic: not run`) follows the same
  rule. This deliberately changes Spec 101 FR-026 ("outcomes unchanged apart from the critic's input") for unchanged
  repairs only.
- **`Agent` is the subagent tool's one name** in the skills' tool list and text (Claude Code renamed `Task` in
  v2.1.63; `Task` still works as an alias). `update-skills` refreshes unedited installed skills and agents and keeps
  edited ones (096).
- **Internal:** the unused criteria parameter of the critic prompt compiler is gone; the critic loader matches each
  cited anchor once and slices each document once (same output); a content test keeps the three copies of the agents'
  "Verify with the critic" step identical; `spectra-generate` SKILL.md drops its "(Spec …)" annotations and keeps the
  Key rule to one line (its explanation is in `reference.md`) to stay under the 16,000-character budget.
- **Docs:** `customization.md` says the critic template is used and that the critic model is `ai.critic.model`
  (rendered by `init` / `update-skills`), not an edit to the agent's `model:` field.

### Added (Spec 103 — human review record; Oleg Kuzmanov's `078-human-review-record` branch, renumbered)

- **A durable review record.** `review-flagged --action accept|feedback|delete --test <id> [--note "…"] [--reviewer "…"]`
  runs one action non-interactively. `accept` and `feedback` write `reviewed_by` (git `user.name`, else the OS user),
  `reviewed_at` and the note into the grounding block; the critic's verdict and score are never changed. `feedback`
  is the only action on an unflagged test, and raises it (a test the critic was confident about can be challenged).
  `accept` and `delete` refuse an unflagged test (`NOT_FLAGGED`), a hand-written (`manual`) or `hallucinated` block,
  and a note with an unrepresentable control character, before anything is written.
- **The record survives verification.** Every grounding write carries `reviewed_by`, `reviewed_at`, `note`, `source`
  and `created_by` forward. A review newer than the test's last verification suppresses the next `partial` re-raise
  once (`reraise_suppressed_at`); a flag a reviewer raised stays until `accept` or a changed verdict.
- **`ingest-grounding --all --re-verify`** rewrites grounded tests that have a newer verdict file, so preservation and
  suppression happen in the real flow. Its JSON gains the review counts only when it runs or a review is involved.
- **`feedback --fix`** records the review and prints the repair chain; `compile-repair-prompt --feedback "…"` /
  `--feedback-from-review` put the reviewer's objection in the repair prompt.
- **Visibility.** `review-flagged` lists the review record and a `suppressed` array; `audit-grounding` adds
  `reviewed_by`, `reviewed_at`, `note`, `reraise_suppressed_at`, `review_stale`, `inconsistent` per test and
  `reviewed`, `reraises_suppressed`, `reviews_stale` counts (omitted at 0).

### Fixed (Spec 103 — merge into the integration branch and review fixes)

- **A `feedback --fix` review survives the repair.** The repair's `ingest-update` drops the critic block (Spec 090) and
  the review with it; the review is now staged in `.spectra/reviews/<suite>/<id>.json` and the chain's final
  `ingest-grounding` writes it to the new block. The chain uses `--from .spectra/repaired.json --keep-baseline`.
- **A re-ingested verdict is not a verification pass.** `--re-verify` rewrites a grounded test only from a verdict file
  written after its `verified_at`; re-ingesting the same verdict used to move `verified_at` past the review and spend
  its suppression. A re-verified `partial` is written without `--repaired` (which also needs `--ids`, Spec 091).
- **`feedback --fix` works on a `grounded` test.** `compile-repair-prompt` refused a grounded verdict and empty
  findings; reviewer feedback alone is now something to repair.
- **`feedback --all --fix` is refused** (`BULK_FIX_REFUSED`): it flagged every test and printed no chain.
- **Review actions find the test through the suite index** (`<id>.md` when it isn't indexed).
- **`action_needed` is unchanged** (no new `reviewed` value), so `audit-grounding --action` and the skills keep working.
- The SDK bump in that branch (`global.json` 10.0.101, CI on 8.0.x + 10.0.x) was left out.

### Fixed (merge into main)

- **Linux:** `ingest-criteria` and `compile-extraction-prompt` accept a Windows-style `--doc docs\file.md` (the path
  is normalised before the file is read, so the doc hash is recorded and `docs changed` sees it as unchanged).
- **Linux:** a source ref that is an absolute path to a real file outside the repository and the source directory is
  reported as outside the allowed roots, not as missing (Windows already did this).
- **Build:** NuGet vulnerability-audit warnings (NU1901–NU1904) stay warnings in Release, so a local
  `dotnet build -c Release` no longer fails on the ImageSharp 3.1.12 advisories, which have no patched release yet.
- **Tests:** git fixtures set the author identity through the environment, so submodule tests pass on CI runners
  without a global git identity.

### Changed (dependencies)

- Microsoft.Data.Sqlite and Microsoft.Extensions.Logging 10.0.14, YamlDotNet 17.1.0, Spectre.Console 0.55.2,
  Markdig 1.2.0; test SDK 18.11.0 and coverlet 10.1.0. Versions are aligned across all projects. Dependabot now groups
  NuGet minor/patch and GitHub Actions updates.

### Notes

- **`audit-grounding` (Spec 097)** no longer lists other suites' tests or verdicts of ids in no index. A stale verdict
  shows as `critic (stale)` instead of its old action.
- **`update-skills` (Spec 097) reads `spectra.config.json`** for `ai.critic.model`. An invalid config never fails it:
  one warning, the critic agent keeps its installed model line, everything else is refreshed. A critic agent installed
  before 097 and never edited moves from `claude-sonnet-4-6` to `sonnet`; an edited one is kept.
- **`--dry-run` (Spec 097)** on `ingest-grounding --all` and `ingest-analysis` now writes nothing; a script that passed
  the flag and relied on the writes must drop it.
- **Verdict freshness (Spec 097)** compares file times; a verdict written within 2 s before its record is still fresh.

- **Changed meaning (Spec 095):** `already_covered` is now the number of covered *behaviours*, `recommended` the number
  of uncovered ones. A plan written by 094 still compiles, with a warning to re-run the analysis for the corrected
  counts. `generation.duplicate_threshold` outside (0, 1] is used as given, with a warning: at or below 0 every behaviour
  of a suite that has tests counts as covered, above 1 none does.
- **One-time `source_section` churn.** Because `source_section` is now read, the first re-extraction after
  upgrading reports a `source_section` metadata change on criteria extracted before.
- **Custom prompt templates.** A `.spectra/prompts/criteria-extraction.md` override doesn't include the existing
  criteria; `compile-extraction-prompt` warns. Run `spectra prompts reset criteria-extraction` to get ID reuse.
- **Upgrading.** Run `spectra docs migrate-criteria --dry-run`, then without `--dry-run` (or let the next criteria
  write do it). Two docs that already shared one file are reported as collisions; re-extract both.
- **Known issue, not changed here:** an imported criterion with neither an `id` nor a `source` can't be matched
  on re-import, so re-importing it adds a copy.
- **Repair leftovers from before 089 (Spec 089).** A repair loop from before 089 staged its repairs in
  `.spectra/updates/<suite>/`; one kept there after a failure can't be told apart from an update edit, so the next
  update batch (`ingest-update <suite> --all`) would ingest it and rebuild that test's baseline. Before the first update
  batch after upgrading, look in `.spectra/updates/*/` and delete any `updated-*.json` a repair run left behind.
- **Existing workspaces (Spec 089):** run `spectra update-skills` to get the new skills, the new `test-update` template
  and the two new `.gitignore` entries.
- **Verdicts from before 090 (Spec 090)** have no fingerprint record and are accepted as before.
- **`compile-critic-prompt` now writes a file** (`.spectra/verdicts/critic-input-<id>.json`, next to the verdict files).
- **`depends_on` lists are not supported** (such tests don't parse today); `spectra delete` leaves a dependent with a
  list unchanged and warns.
- **`spectra suite delete` (Spec 096)** no longer edits a dependent whose `depends_on` is a list (it never parsed); it
  warns instead, like `spectra delete`.
- **Skills manifest keys (Spec 096)** are rewritten in the one repo-relative form on the next `update-skills`. A
  `.spectra/skills-manifest.json` key that matches no SPECTRA install path is dropped with one warning.
- **Gitignore marker (Spec 096):** `init` and `update-skills` write a `# spectra-offered: …` line; keep it in the
  committed `.gitignore`. The old per-clone record (`gitignore_offered` in the skills manifest) is migrated once.
- **`spectra validate` (Spec 096)** now exits 1 when a test doesn't parse; a CI step that ran it on such a suite passed
  before and fails now.
- **Customised skills (Spec 091):** a skill copy that calls `ingest-grounding --all --repaired` without `--ids` now
  fails with `IDS_REQUIRED`; run `spectra update-skills` (unmodified copies) or add `--ids`.
- **090 records (Spec 091)** keep the fingerprint-only rule until the critic prompt is compiled again for that test.
- **Compiling the whole suite** (`compile-critic-prompt --suite S` without `--test`) makes every older verdict stale.
- **`ingest-grounding --test` together with `--all` is now refused** (exit 1); `--all` used to win.
- **Existing workspaces (Spec 094):** run `spectra update-skills` — it refreshes unedited copies of the agents, the
  generate skill and `.spectra/prompts/test-generation.md` / `behavior-analysis.md`, and offers the
  `.spectra/generation-plan/` gitignore entry once. A customised `test-generation.md` keeps working: its batches compile
  in count mode with a warning until you run `spectra prompts reset test-generation`. An unedited pre-094 copy uses the
  bundled template until `update-skills` refreshes it.
- **Existing workspaces (Spec 093):** run `spectra update-skills` to get the analyst and generator subagents and the
  orchestrating generate skill; a customised `spectra-generate` skill keeps the in-session flow until you refresh it.
- **Existing workspaces (Spec 092):** run `spectra update-skills` to get the three new subagents and the orchestrating
  update / criteria skills. A customised `spectra-update` or `spectra-criteria` skill is skipped and keeps the
  in-session flow until you refresh it (`spectra update-skills` after discarding your changes).

## [2.5.0] - 2026-09-24 — Lossless test writes and doc-reference resolution

### Changed — Breaking (Spec 078)

- **`spectra ai update --no-interaction` no longer applies changes.** On its own it now classifies
  and reports only: it prints the classification tables, writes `.spectra-result.json`, and leaves
  every test file and `_index.json` untouched. Applying without interactive review needs the global
  `--no-review` flag. **CI that relied on `--no-interaction` to mark or delete orphans must add
  `--no-review`**, e.g. `spectra ai update checkout --no-interaction --no-review`.
- **`--dry-run` now produces the full result.** With `--diff` it used to exit before writing
  `.spectra-result.json`; without `--diff` it still reached the interactive reviewer. A dry run now
  classifies, prints the tables, writes the result and never prompts.
- **`.spectra-result.json` gains `applied`** — `false` for dry runs and classify-only runs, `true`
  when the apply step ran — so a run that changed nothing can be told apart from one that was not
  allowed to.
- **The critic and repair prompt compilers resolve `source_refs` with the same rules as
  `ai update`.** Legacy bare refs (`file.md`) now resolve through `source.local_dir`; refs that point
  outside the repository now fail loud in `compile-critic-prompt` and `compile-repair-prompt`
  (`compile-repair-batch` still skips them).
- **`spectra init` gitignores `.spectra-result.json` and `.spectra-progress.html`.** Every
  long-running command writes them, including classify-only runs. Existing workspaces can add the
  two lines to `.gitignore` by hand.

### Fixed (Spec 078)

- **Rewriting a test no longer loses data.** Every writer — `ingest-tests`, `ingest-update`,
  `ingest-grounding`, `review-flagged` accept, orphan marking, batch write and interactive review
  edits — now keeps every field the parser reads. Previously `description`, `environment`,
  `related_work_items`, `custom`, `automated_by`, `requirements` and `bugs` were silently dropped
  (losing `automated_by` also broke automation coverage), and `ingest-update` lost
  `estimated_duration`.
- **Unchanged content is reproduced verbatim.** Frontmatter keys SPECTRA does not know and body
  sections it does not read (e.g. a hand-written `## Notes`, step sub-bullets) are kept exactly as
  written. Known keys are emitted in one fixed order, so writing a test twice gives identical bytes,
  and changing one field changes only that field's lines.
- **Orphan marking changes only `status`, `orphaned_reason` and `orphaned_date`**, and a test that
  was already orphaned keeps its original `orphaned_date`. Previously it rebuilt the test and dropped
  criteria, grounding, links and more.
- **`status` / `orphaned_reason` / `orphaned_date` are now read back**, so a later rewrite no longer
  silently un-orphans a test.
- **Grounding round-trips.** `source`, `created_by` and `note` are kept; a manual verdict's
  `verified_at` comes from the file instead of the current time; `score` and `verified_at` are
  written culture-invariant and in UTC.
- **YAML escaping.** Changed values containing `: `, ` #`, backslashes, quotes, leading indicator
  characters or line breaks are now quoted correctly instead of producing invalid or different YAML.
  Durations keep their seconds (`1m30s` instead of `1m`).
- **`spectra ai update` finds the documents tests reference.** Refs in the default profile's format
  (`docs/file.md#Section`) were joined onto the source directory and looked up with the fragment,
  so such tests were classified ORPHANED ("Source document not found or empty"). One shared
  resolver now strips the fragment, normalises separators, resolves against the repository root and
  falls back to `source.local_dir` for bare legacy refs. A test is orphaned for a missing source only
  when none of its referenced files exist, and it is classified against the text of **all** its
  referenced documents.
- **The `spectra-update` skill's classification step no longer writes files.** It and the update
  delegation rows in `spectra-generate` / `spectra-execute` now pass `--dry-run`.
- **The `spectra-criteria` skill reads each document once.** The compiled extraction prompt already
  embeds the document text; the skill no longer tells the session to read the file as well.

### Notes

- **Data already lost is not recovered.** Fields dropped by earlier versions are gone from the
  working tree; restore them from Git history (e.g. `git log -p -- test-cases/`).
- **Known issues, not changed here:** `spectra delete` / `spectra suite delete` strip every
  `- TC-n` list line from other test files, not only `depends_on` entries; `spectra doctor ids --fix`
  replaces the id anywhere in the file; coverage analysis compares `source_refs` inconsistently
  (fragments, bare refs); a test with no `source_refs` is still classified ORPHANED.

## [2.4.0] - 2026-07-09 — Claude Code migration (v2)

### Added (Spec 077 — non-stop seam coverage: batch verbs, manifest consumption, general contract preamble)

- **`spectra ai ingest-verdict` gains `--suite --all` batch mode** — enumerates every
  `.spectra/verdicts/critic-verdict-*.json` for a suite, classifies each, and emits a single
  `{grounded, partial, hallucinated, errors}` summary, replacing per-test `--from` shell loops.
- **`spectra ai ingest-update` gains `--all` batch mode** — ingests every staged
  `.spectra/updates/{suite}/updated-{id}.json` patch in one call and reports
  `{written, skipped_no_original, errors}`; `--test-id` is now optional when `--all` is set.
- **`spectra-generate` skill rewritten around the batch verbs** — Step 8a issues one
  `ingest-verdict --suite --all` call after the critic loop instead of per-test ingestion; Step
  8b writes repair patches to the new `.spectra/updates/{suite}/updated-{id}.json` staging
  convention, then batches the ingest, re-critics, and re-ingests verdicts in bulk.
- **A general "NON-STOP CONTRACT" preamble** now precedes the skill's execution steps, naming
  four prohibited behaviors (shell loops, interpreter pipes, manual `.md` edits, verdict field
  rewrites) and requiring the agent to STOP and report whenever no single `spectra` call covers
  a step, instead of improvising. Manifest files must be read in-context with the Read tool —
  never piped through `python -c` / `jq` / another interpreter.

### Fixed (Spec 075/076 — critic arithmetic mandate, index-writer path fix, skill failure-branch guard)

- **The critic now independently verifies computed values.** `critic-verification.md` gained an
  explicit Arithmetic Verification section: whenever an expected result is a computed value
  (unit conversion, formula output, derived constant), the critic must recompute it itself — a
  wrong number is never `grounded` just because the underlying principle is documented.
- **Fixed a poisoned-index bug in the ingest writers.** `IngestTestsCommand` and
  `IngestUpdateCommand` computed each test's index path relative to the *tests* directory
  instead of the *suite* directory, corrupting `_index.json` entries on every round after the
  first. Both now match the bare-filename convention already used by
  `GeneratedTestIngestor.ParseTestCase`.
- **`spectra-generate` gained a failure-branch guard** — the post-repair `ingest-grounding --all`
  result is checked against the kept-grounded count; `written == 0` with `kept-grounded > 0`
  stops the run and reports rather than silently proceeding or hand-editing test files.
- Version bumped to 2.3.0 (Spec 075) then finalized at 2.3.x cleanup (Spec 076) with no further
  functional change beyond the fixes above.

### Fixed (Spec 073/074 — grounding-oracle batch fix)

- **Fixed `audit-grounding`/`compile-repair-batch` always reporting `grounding_written: false`**
  even when the grounding block existed on disk — both read the test's file path relative to the
  tests directory instead of the suite directory. Test fixtures were updated to match the real
  `GeneratedTestIngestor.ParseTestCase` output format.
- **`spectra ai ingest-grounding` gained a `--suite <s> --all` batch form** — scans
  `.spectra/verdicts/`, filters by suite, and writes every eligible grounding block in one pass
  (plain, or `--repaired --repair-attempts N` for post-repair re-verdicts). Idempotent.
- **`spectra-generate` Steps 8–9 restructured** around the two batch calls instead of per-test
  `ingest-grounding`, with an explicit shell-improvisation prohibition (no `find`/`grep`/`cat`/`ls`
  — use `audit-grounding`, `ingest-grounding --all`, `config --raw`, or the Read tool).
- Version bumped to 2.2.1 (Spec 074) alongside these fixes.

### Added (Spec 072 — repair-orchestration hardening & inspection surface)

- **`spectra ai compile-repair-batch --suite <s>`** — a model-free, resume-aware command that
  reads every partial verdict, filters to tests still missing a grounding block, and compiles all
  repair prompts in a single pass as a JSON manifest. Idempotent across resumes.
- **`spectra ai audit-grounding --suite <s>`** — single source of truth for per-test grounding
  state (verdict, score, `grounding_written`, `flagged_for_review`, `action_needed`) used both as
  the repair-loop resume checkpoint and for human inspection, replacing `ls`/grep-frontmatter
  improvisation.
- **`spectra show <id>` gained a `file` field** in its result, closing the last reason an agent
  might reach for `cat _index.json | python -c ...`.
- `spectra-generate` Step 8 rewritten around a manifest-driven numbered repair loop. Version
  bumped to 2.2.0.

### Added (Spec 071 — verdict disposition policy)

- **Critic verdicts are now durable and visible.** `grounded` verdicts write a condensed
  `grounding:` block into the test's frontmatter (verdict, score, verified_at) plus the full
  verdict JSON under `.spectra/verdicts/`. `partial` verdicts get one bounded repair attempt
  (compile-repair-prompt → in-session patch → ingest-update → re-critic → ingest-grounding)
  without blocking the batch. `hallucinated` verdicts are recorded in a
  `.spectra/dropped-tests.json` trail before the existing clean delete.
- New CLI verbs: `ingest-grounding`, `record-drop`, `compile-repair-prompt`, `review-flagged`,
  and a new `spectra-review-flagged` skill.

### Removed (Spec 070 — MCP execution adapter removal)

- **SPECTRA no longer ships its own MCP execution server.** `spectra run` is now the sole
  execution surface, reversing Spec 065's "keep MCP as a thin adapter." The `Spectra.MCP` project
  (server, tools, the 25 tool schemas, `spectra-mcp` packaging) and `Spectra.MCP.Tests` were
  deleted outright; `Spectra.slnx` no longer references them.
- **`spectra init` no longer emits `.vscode/mcp.json` or an `mcp__spectra__*` allowlist** — the
  execution skill/agent talk to the engine exclusively through `spectra run`. The separate
  BELLATRIX/Nova SUT-driver MCP and the Azure DevOps bug-log MCP are unrelated and unaffected.
- The engine itself (`Spectra.Execution`) is untouched — no coverage was lost; every relevant
  test was relocated or ported into `Spectra.Execution.Tests`. Latent fix along the way:
  `spectra run start --selection` now actually applies the saved selection's filters.

### Changed (Spec 069 — criteria-extraction inversion completion + GitHub Copilot SDK removal)

- **The GitHub Copilot SDK and every in-process model path are gone.** Criteria extraction was the
  last live consumer of `ai.providers`; it now runs on the existing model-free seam, driven by the
  `spectra-criteria` skill: `spectra docs changed` (new — deterministic SHA-256 work-list) →
  `spectra ai compile-extraction-prompt` → an in-session model turn → `spectra ai ingest-criteria`
  (fail-loud, bounded retry). No `spectra ai analyze --extract-criteria` model call remains.
- **`spectra docs index` is index-only** — it makes no model call and no longer writes
  `docs/requirements/_requirements.yaml`; `RequirementsExtractor` is retired and `--skip-criteria` is
  an accepted no-op.
- **Import is a deterministic pass-through** — compound-splitting (the last import-time model call) and
  the `--skip-splitting` flag were removed.
- **`spectra init` asks no AI-provider question**, and the generated `spectra.config.json` has no
  `ai.providers`/`ai.critic` block (legacy configs that still carry them load cleanly — unmapped keys
  are ignored). The `MISSING_PROVIDERS` validation rule, the provider/critic config model
  (`ProviderConfig`, `AiConfig.Providers/Critic`), `spectra auth`, `AgentFactory`, and
  `src/Spectra.CLI/Agent/Copilot/` were deleted; the model-free analysis helpers were rescued to
  `Spectra.CLI.Analysis`, and `Microsoft.Extensions.AI.Abstractions` is now referenced directly
  (was transitive via the SDK). `.criteria.yaml` / `_criteria_index.yaml` output is byte-compatible.

### Changed (Spec 068 — shared-namespace `init` contract: SPECTRA conformance)

- **`spectra init` now merges `.vscode/mcp.json` by key instead of skipping it when present.**
  The previous writer returned early if the file already existed, so when a peer ATP tool (e.g. a
  BELLATRIX MCP server) had written `.vscode/mcp.json` first, SPECTRA silently never registered its
  `spectra` server. The new `VsCodeMcpConfigInstaller` (mirroring `ClaudeSettingsInstaller`) does a
  read-modify-write that adds/updates only the `servers.spectra` key and preserves every foreign
  server and top-level key (e.g. `inputs`). It is idempotent — when the entry is already current the
  file is left byte-unchanged (preserving user comments) — tolerates JSONC (comments/trailing
  commas), and **fails loud** on an unparseable file rather than overwriting it. Realizes FR-013/
  FR-014/FR-015/FR-018 of the shared-namespace init contract (zero silent loss when multiple tools
  scaffold into one repo). Other SPECTRA init behaviors (prefixed `.claude/skills/spectra-*`, the
  unique `spectra-critic` subagent, manifest-scoped hash-tracked `update-skills`, abort-without-
  `--force`) were already compliant and are unchanged. New `VsCodeMcpConfigInstallerTests` (10) +
  `InitVsCodeMcpMergeTests` (2). BELLATRIX-side conformance (FR-020–FR-025) is tracked separately in
  its own repository.

### Added (Spec 067 — execution agent/SKILL revision: orchestrate, don't drive the loop)

- **The execution agent and skill were rewritten from per-test loop-driver to orchestrator +
  on-call**, now that the console (Spec 066) owns the verdict loop. The agent selects tests, runs
  `spectra run start`, launches `spectra run console`, hands over the local URL, and stays
  on-call — it never presents tests or records verdicts in chat itself.
- The show→wait→record loop, the Test Presentation block, and the verdict-mapping table were
  removed from `spectra-execute.md`/`spectra-execution.agent.md` in favor of a console-launch
  step and an On-call section. A follow-up pass purged remaining chat-driven-loop prose from the
  quickstart and help skills and corrected a stale doc claim that the execution agent was an
  unported GitHub Copilot agent.

### Added (Spec 066 — execution console: local detached web server)

- **`spectra run console`** — a local, detached HTTP server (`System.Net.HttpListener`, no
  ASP.NET Core) serving an ephemeral page where a QA engineer drives a manual run from the
  browser: current test, PASS/FAIL/BLOCKED, comment, screenshot. It's a third transport over the
  same `ExecutionEngine`/SQLite store, sibling to the CLI handler and the (now-removed) MCP
  tools — SQLite stays the single source of truth, so refreshing or reopening the page loses
  nothing.
- Confirmed to survive its launcher exiting on Windows; binds `127.0.0.1` with no elevation;
  `spectra run console --stop` terminates it cleanly.

### Added (Spec 065 — execution surface consolidation: CLI run + MCP-as-adapter)

- **`spectra run …` became a first-class CLI surface** over the same deterministic execution
  engine used by the (now-removed) MCP server. The engine and storage were extracted into the
  transport-neutral `Spectra.Execution` class library so short-lived CLI processes and the MCP
  adapter shared identical behavior — including lossless queue reconstruction (Spec 064).
- `ExecutionDb` now opens with `PRAGMA journal_mode=WAL; busy_timeout=5000` so concurrent
  short-lived writers no longer hit `SQLITE_BUSY`.

### Added (Spec 064 — lossless execution-queue reconstruction)

- **Fixed the root cause blocking a CLI-driven execution surface**: the in-memory `TestQueue` was
  previously reconstructed from SQLite *lossily* (hard-coded priority, no dependency chain,
  alphabetical re-ordering), so any process that didn't hold the original queue silently lost
  dependency-blocking and ordering. A durable `queue_snapshot` table now persists the full
  orchestration state at run-build time, and reconstruction is DB-complete and fails loud
  (`QueueReconstructionException` / `RECONSTRUCTION_FAILED`) on a missing or inconsistent
  snapshot instead of silently degrading.

### Fixed (execution identity stability)

- **`UserIdentityResolver` now resolves a single, process-stable identity.** It previously shelled out
  to `git config user.name` on every call with a per-instance cache, falling back to
  `Environment.UserName` when that subprocess was slow, blocked, or failed to spawn. Because each
  `spectra run` handler call builds a fresh `RunServices` (and a fresh resolver), and runs are
  stored/looked-up by identity (`RunRepository.GetActiveRunByUserAsync`), a slow `git` spawn under load
  could make `start` resolve the git name and a later `advance` fall back to the OS name — two
  identities in one session — so the loop saw **"no active run."** The cache is now process-wide
  (resolve once, reuse everywhere), the git timeout is handled without throwing, and a kill-on-timeout
  guard was added. This also collapses thousands of redundant `git` spawns (which antivirus may
  intercept) to one. Net effect: deterministic active-run resolution, and the run-loop/parity tests are
  no longer flaky under parallel load. New `UserIdentityStabilityTests`.

### Added (Spec 063 — targeted test updates / inverted update seam)

- **Doc-aware targeted update now exists.** Previously `spectra ai update` only *classified* tests
  (UP_TO_DATE / OUTDATED / ORPHANED / REDUNDANT) and never rewrote OUTDATED ones against changed
  docs; the skill's "rewrites affected test cases" claim was false. This spec adds the missing
  update counterpart of the inverted compile→in-session→ingest seam.
- **Two new CLI commands.** `spectra ai compile-update-prompt --suite <s> --test-id <id>` emits a
  deterministic, model-free **edit** prompt (existing test + changed source/criteria + "edit, don't
  regenerate; preserve id/structure/manual fields"); `spectra ai ingest-update <suite> --test-id
  <id> [--from <file>]` is the fail-loud boundary that validates the edit and persists it through
  the single `TestPersistenceService` write+index path.
- **Invariants protected deterministically at ingest, never trusted to the model.** `ingest-update`
  takes the **id from the original** (no new id allocated — an edit, not a create), re-asserts a
  pre-existing **`Manual` verdict / grounding** (and all non-round-tripped fields) from the original,
  and runs a **drift guard** that fails loud (`DRIFT_DETECTED`, exit 5) when the edit changes a
  protected field not implicated by the doc change (priority, component, tags). New
  `UpdatePromptCompiler`, `UpdatedTestIngestor` (+ `DriftReport`/`DriftEntry`); the generation
  parse/validate pipeline is reused verbatim.
- **`spectra-update` skill rewritten** to drive compile → in-session edit → ingest with bounded
  fail-loud retry, replacing the false "the command rewrites for you" framing. `TestClassifier`
  (selector) and `TestPersistenceService` (persist) reused unchanged. `usage.md` / `cli-reference.md`
  corrected.

### Added (Spec 062 — boundary-coverage gap detection)

- **The analysis phase now surfaces boundary-coverage gaps.** Extending the existing ISTQB Boundary
  Value Analysis reasoning, the `behavior-analysis` prompt instructs the in-session model to emit a
  top-level `boundary_gaps` array — boundary/edge conditions the docs/criteria imply (min/max,
  off-by-one, empty/null, overflow, timeout) that aren't covered by existing or planned tests. The
  array rides alongside `behaviors` (mirroring `field_specs`).
- **Carried in the typed result, validated fail-loud.** `AnalysisRecommendation` gains an additive
  `BoundaryGaps` field; `ingest-analysis` emits it (JSON `boundary_gaps` + a human `Boundary gaps:`
  section) alongside `technique_breakdown`. A malformed payload (not an array, or an element missing
  `field`/`kind`/`description`) fails loud via the existing `ParseFailure` outcome → exit 6 with a
  specific, index-attributed error — never silently dropped. A missing/empty section ingests cleanly
  as no gaps (backward-compatible). Boundary gaps are **advisory**: they never change `recommended`,
  the breakdowns, or generation's blocking behavior.
- **Grounding/completeness split, deliberately.** Detection lives on the analysis seam (seam b), not
  the grounding critic (seam a). The critic (`spectra-critic.agent.md`, `CriticPromptBuilder`,
  `VerdictIngestor`) and all of `Spectra.Core` are **untouched** — a guard test asserts the verdict
  vocabulary stays grounding-only (`grounded`/`partial`/`hallucinated`/`manual`). `grounding-verification`
  docs updated to clarify the split.
- `Spectra.Core` (558) and `Spectra.MCP` (381) test corpora unchanged and green; CLI corpus gains new
  boundary-gap, ingest-command, and critic-unchanged guard tests.

### Added (Spec 061 — execution report enrichment)

- **Post-run execution reports (JSON/Markdown/HTML) now carry per-test fields already present on
  the source test case but previously dropped**: priority, tags, component, linked
  acceptance-criteria IDs, and source-doc refs, plus a run-level timing breakdown. Purely
  additive — populated from data already passed into the report generator, no new plumbing.

### Added (Spec 060 — coverage-scoped doc exclusions)

- **New `coverage.coverage_exclude_patterns` config** — a third, coverage-scoped document
  exclusion that drops matched docs from the documentation-coverage denominator only. Excluded
  docs stay in the document map for generation/analysis/indexing and are reported with a
  distinct "excluded" status rather than silently vanishing from the count.

### Changed (Spec 059 — generation-skill inversion + completion)

- **Generation now runs in the interactive session, not in-process.** The `spectra-generate` skill
  (and `spectra-generation` agent) were rewritten so all three flows — bulk, from-description, and
  behavior analysis — run through the deterministic compile→generate-in-session→ingest seam with the
  mandatory `spectra-critic` step and the fail-loud bounded retry. The skill no longer invokes any
  `spectra ai generate` command.
- **New model-free CLI seam commands:** `spectra ai compile-prompt --from-description` (single-test
  mode), `spectra ai compile-analysis-prompt`, and `spectra ai ingest-analysis` (deterministic
  behavior-analysis accounting). The from-description and analyze flows now route through the same
  seam as bulk generation (Spec 053).
- **Removed the in-process generation path:** `CopilotGenerationAgent`, `BehaviorAnalyzer`,
  `UserDescribedGenerator`, `ProviderChain`, `AgentFactory.CreateAgentAsync` (+ its hardcoded
  fallback), and the `spectra ai generate` command. Their deterministic logic (criteria loading,
  prompt shaping, analysis accounting) was relocated to `CriteriaContextLoader`,
  `DescriptionPromptBuilder`, `AnalysisPromptCompiler`, and `AnalysisRecommendationBuilder`.
- **Retained (out of scope — narrow-complete):** `CopilotService`, `ProviderMapping`, `ai.providers`,
  and the GitHub Copilot SDK remain because the still-in-process **criteria-extraction** path
  (`CriteriaExtractor`/`RequirementsExtractor`, driven by `ai analyze --extract-criteria` / `docs
  index`) and **Copilot auth** (`AuthHandler`/`InitHandler`) still use them. Full SDK + `ai.providers`
  retirement awaits a spec that also inverts those paths.
- `Spectra.Core` (542) and `Spectra.MCP` (368) test corpora unchanged and green.

### Changed (Spec 058 — critic-provider retirement + config cleanup)

- The grounding **critic** no longer runs as an in-process model call. Verification of record runs
  as the `spectra-critic` `context: fork` subagent (Spec 055); the in-process critic
  (`CopilotCritic`), the `CriticFactory` SDK path, and the `CopilotService` critic session/model
  helpers were removed.
- `ai.critic.model` is now the **only** critic selector. The retired keys `ai.fallback_strategy`,
  `ai.critic.provider`, `ai.critic.api_key_env`, and `ai.critic.base_url` were removed from the
  config model and the `spectra init` seed. A `spectra.config.json` that still carries them loads
  unchanged; `spectra validate` surfaces a non-blocking notice naming the retired keys (never a
  silent drop). The critic default model is `claude-sonnet-4-6`.
- **Retained (pending Spec 059):** the in-process test **generator**, `ai.providers`, and the GitHub
  Copilot SDK. Full provider retirement — removing `ai.providers`/the SDK and inverting the
  generation skill onto the `compile-prompt`/`ingest-tests` seam — is deferred to Spec 059.
- Surviving config (`analysis.max_prompt_tokens`, `debug.enabled`) and the entire `Spectra.MCP`
  server are unchanged. Both demo repos were migrated to the cleaned schema.

### Summary

v2.4.0 closes out the Claude Code migration: the GitHub Copilot SDK and every in-process model
path are gone, execution runs entirely through the `spectra run` CLI surface (no MCP server),
and all generation/criteria/update/critic inference happens in the user's interactive Claude Code
session via the deterministic compile → in-session → ingest seam. See
[Claude Code v2 vs. the GitHub Copilot SDK v1](claude-code-v2-migration.md) for a full usage and
functionality comparison against pre-migration releases, and the
[AI Models & Cost Guide](ai-models-cost-guide.md) for the updated cost model.

## [1.52.6] - 2026-06-03 — Test reliability & filter binding hardening (047–051)

Consolidated, user-facing summary of the 047–051 reliability block. Spec 052 added
the cross-spec integration tests, named regression guards, and large-corpus scale
guard that make these fixes individually recognizable in CI, and audited the docs and
SKILLs for coherence. No new features and no behavior change shipped in 1.52.6 itself.

### Fixed

- Acceptance-criteria extraction no longer silently skips documents after a parse
  failure. Inconclusive extractions are retried and never permanently cached. (#047)
- `docs index` no longer aborts wholesale on large projects after 60s; a 2-minute
  per-document deadline applies individually, so one slow document can't kill the
  whole corpus. (#047)
- From-description tests (`spectra ai generate --from-description`) are now registered
  in `_index.json` immediately and discoverable by all MCP tools (`find_test_cases`,
  saved selections, filtered runs) with no manual rebuild. (#049)
- From-description test generation now populates the `criteria:` field when criteria
  exist for the suite. (#050)
- `start_execution_run` with a priority/tag/component filter now actually filters the
  run instead of silently dropping the filter and enqueueing the whole suite. (#051)

### Added

- Non-blocking warning when `docs index` indexed documents but produced zero
  acceptance criteria, with the recovery command shown inline (and a `criteria_warning`
  field in the JSON result). (#048)
- Non-blocking note in generation results when the target suite has no matching
  acceptance criteria. (#048)
- Actionable error messages with field suggestions for misshapen MCP request
  parameters, replacing silent property drops. (#051)
- An additive `outcome` field on acceptance-criteria sources (default `extracted`);
  legacy entries deserialize unchanged. (#048)

### Changed

- `start_execution_run` now accepts the same top-level `priorities`/`tags`/`components`
  filter shape as `find_test_cases`. The legacy nested `filters: { priority, tags,
  component }` shape is deprecated but still honored this release. (#051)

## [1.52.0] - 2026-04-30

### Added — Spec 040 lifecycle: Test Lifecycle & Process Control

Four day-to-day Copilot Chat workflow gaps closed in one branch:

- **`spectra delete <test-id>...`** — safely delete one or more test cases. Refuses by default if the test has `automated_by` entries (use `--force` to override) and cascades `depends_on` cleanup across the workspace atomically. `--dry-run` previews everything without touching the filesystem. Hard delete; Git is the undo.
- **`spectra suite list|rename|delete`** — manage test suites. Rename is atomic with rollback on partial failure (directory move → suite-index rewrite → `spectra.config.json` rewrite of selections + per-suite block). Delete cascades cross-suite `depends_on` cleanup before recursive directory removal. Test IDs are global and unchanged by suite renames.
- **`spectra cancel [--force]`** — stop a long-running operation. Three-layer cancellation: cooperative `CancellationToken` → `.spectra/.cancel` sentinel polled by every long-running handler at batch boundaries → `Process.Kill(entireProcessTree: true)` after a 5 s grace window. Result reports `target_pid`, `target_command`, `shutdown_path` (cooperative/forced), and `elapsed_seconds`. Long-running commands now exit `130` on cancellation and write their result with `status: "cancelled"`.
- **`spectra doctor ids [--fix]`** — audit and repair test ID uniqueness across suites. Reads frontmatter directly (defends against stale `_index.json`), reports duplicates with file paths and mtimes, and `--fix` renumbers later occurrences (oldest by mtime keeps the original ID). Returns exit `9` (`DUPLICATES_FOUND`) when duplicates are reported under `--no-interaction` without `--fix` — CI-friendly regression gate.

#### Cross-process ID-collision fix (the silent-correctness bug)

New `Spectra.Core.IdAllocation.PersistentTestIdAllocator` wraps the existing in-memory `Spectra.Core.Index.TestIdAllocator` with:

- A cross-process `FileShare.None` lock at `.spectra/id-allocator.lock` (10 s timeout, exponential backoff).
- A monotonic high-water-mark in `.spectra/id-allocator.json` — once allocated, an ID is never reused, even if its test is later deleted.
- A union-of-sources seed: HWM ∪ index scan ∪ filesystem frontmatter scan ∪ `tests.id_start - 1`.

The duplicate `Spectra.CLI.Agent.Copilot.TestIdAllocator` class (which had no cross-process awareness) is removed. The `GetNextTestIds` AI tool now allocates through the persistent allocator on every call, holding the file lock only for the duration of the allocation.

#### Cancellation infrastructure

- `Spectra.CLI.Cancellation.CancellationManager` (singleton) owns the process `CancellationTokenSource`, watches the sentinel via a 200 ms polling `SentinelWatcher`, and writes/cleans `.spectra/.pid` via `PidFileManager`. Each long-running handler calls `await CancellationManager.Instance.RegisterCommandAsync(name, ct)` at start and disposes the registration in `finally`.
- Wired into: `ai generate`, `ai update`, `ai analyze --coverage`, `dashboard`, `docs index`. Each translates `OperationCanceledException` into a structured cancelled result via `CancelledResultWriter.WriteMinimal()`.
- `ProgressManager.Cancel()` and `ProgressPageWriter` extended: `cancelled` is a terminal phase alongside `completed`/`failed`, with its own striped/yellow CSS class.

#### New SKILLs

- `spectra-delete` (13th SKILL) — preview-then-confirm flow for single and bulk deletion.
- `spectra-suite` (14th SKILL) — list, rename, delete recipes.

The six existing long-running SKILLs (`spectra-generate`, `spectra-update`, `spectra-coverage`, `spectra-criteria`, `spectra-docs`, `spectra-dashboard`) gain a "Cancel the current run" recipe. `spectra-quickstart` adds a "Stop a running operation" workflow. `spectra-help` adds a "Diagnose test ID issues" recipe. The `spectra-generation.agent.md` delegation table routes `delete`/`suite`/`cancel`/`doctor` user phrases to the new SKILLs.

### Migration

After upgrading:

1. **First run rebuilds the ID allocator state** automatically — you'll see one info-level log line like `[INFO] Initialized ID allocator: high water mark = TC-NNN`.
2. **Audit existing duplicates** (no automatic renumbering on upgrade — Spec 040 deliberately preserves IDs that may be referenced externally):
   ```
   spectra doctor ids
   ```
3. **Repair duplicates** if and only if you've decided to change the IDs:
   ```
   spectra doctor ids --fix
   ```
   `--fix` may invalidate references in external trackers (Jira/ADO), CI configs that hardcode IDs, and `[TestCase("TC-NNN")]` automation attributes. The fix updates literal-string `depends_on` references in test files; in-source automation refs are reported under `unfixable_references` for manual review.
4. **`spectra update-skills`** to install `spectra-delete` and `spectra-suite` if you've customized your existing SKILL files.
5. **`.gitignore`** auto-extended on next `spectra init` to include `.spectra/.pid`, `.spectra/.cancel`, `.spectra/id-allocator.lock`, `.spectra/id-allocator.json`. If you're not running `init` again, add them manually.

### Status string additions

`CommandResult.Status` (free-form string per existing convention, no code-level enum) gains two stable values: `cancelled` and `no_active_run`. Existing values are unchanged.

---

## [1.51.0] - 2026-04-30

### Changed — Spec 040: Document Index Restructure (bug fix for the 204K-token analyzer overflow)

The single-file `docs/_index.md` is replaced by a per-suite layout under `docs/_index/`:

- `_manifest.yaml` — small (~2-5K tokens), always loaded into AI prompts.
- `groups/{suite}.index.md` — per-suite index files, lazy-loaded.
- `_checksums.json` — content-hash table; never sent to AI; decoupled from index content.

Migration is automatic on first `spectra docs index` run. The legacy file is preserved as `docs/_index.md.bak`. See [`docs/migration-040.md`](docs/migration-040.md) for the full guide.

### Fixed

- **204K-token analyzer overflow on large projects.** Running `spectra ai generate` against a 500+ document corpus no longer fails with `400 prompt token count of 204224 exceeds the limit of 128000`. The analyzer now (a) reads the manifest first, (b) filters to the relevant doc-suite via the new `--suite` semantics (the test-suite arg doubles as a doc-suite filter per FR-028), (c) runs a pre-flight token-budget check before any AI call. Overflow now exits cleanly with code `4` and an actionable message naming every candidate suite + token cost, rather than the raw model-side 400.

### Added

- **Pre-flight budget check** at `Spectra.CLI/Index/PreFlightTokenChecker.cs`. Configurable via `ai.analysis.max_prompt_tokens` (default 96,000 — leaves a 32K margin under the 128K context window).
- **`AnalyzerInputBuilder`** at `Spectra.CLI/Agent/Copilot/AnalyzerInputBuilder.cs` — bridges manifest reading, suite selection, document filtering, and pre-flight enforcement upstream of `BehaviorAnalyzer`.
- **`DocSuiteSelector`** with priority-ordered selection (`--suite` exact match → `--focus` keyword packing to 70% of budget → no-filter highest-tokens-first).
- **Real glob matcher** at `Spectra.CLI/Source/ExclusionPatternMatcher.cs` wrapping `Microsoft.Extensions.FileSystemGlobbing`.
- **Per-doc spillover writer** in `DocumentIndexService.EnsureNewLayoutAsync` — when a single suite exceeds `coverage.max_suite_tokens` (default 80,000), per-doc files land at `docs/_index/docs/{sanitized}.index.md` and the manifest entry gains a `spillover_files` list (Spec 041 prep).
- **`--include-archived` flag** on `spectra docs index`, `spectra ai generate`, and `spectra ai analyze` — re-includes pattern-excluded suites in the AI input.
- **`--no-migrate` flag** on `spectra docs index` — errors out when a legacy file is present rather than auto-migrating.
- **`--suites <ids>` flag** on `spectra docs index` — re-indexes only the named suites.
- **`spectra docs list-suites`** — table or JSON listing of every suite with doc count, tokens, and analysis status.
- **`spectra docs show-suite <id>`** — prints a single suite's index file.
- **Frontmatter `suite:` override** — per-document override of the directory-default suite assignment.
- **Default exclusion patterns** under `coverage.analysis_exclude_patterns`: `**/Old/**`, `**/old/**`, `**/legacy/**`, `**/archive/**`, `**/release-notes/**`, `**/CHANGELOG*`, `**/SUMMARY.md`. Documents matching these patterns are still indexed and counted in coverage but their suites are flagged `skip_analysis: true` and excluded from analyzer prompts by default.
- **`MigrationRecord`** in `DocsIndexResult` — surfaces the one-time migration's stats (suites created, docs migrated, largest suite, warnings).
- **`Suites` and `Manifest` fields** in `DocsIndexResult` — per-suite breakdown and manifest path in JSON output.
- **`PreFlightBudget = 4`** exit code in `Spectra.CLI/Infrastructure/ExitCodes.cs`.

### Removed

- **`Spectra.Core/Index/DocumentIndexWriter.cs`** — legacy single-file writer. Deleted outright.
- **`DocumentIndexService.EnsureIndexAsync`** — replaced by `EnsureNewLayoutAsync`. All three top-level entry points (`Generate`, `Init`, `Analyze`) flipped to the v2 method.
- **Phase-3 transition shim** that briefly wrote both layouts side-by-side. The legacy `docs/_index.md` is no longer produced; only the manifest + per-suite + checksum store.
- `tests/Spectra.Core.Tests/Index/DocumentIndexWriterTests.cs` and `DocumentIndexReaderTests.cs` — superseded by the v2 round-trip tests.

### Internal

- `Spectra.Core/Index/DocumentIndexReader.cs` is now `internal sealed`. Used only by `LegacyIndexMigrator` for the one-time migration parse. `InternalsVisibleTo` declared for `Spectra.CLI` and `Spectra.Core.Tests` in `Spectra.Core.csproj`.
- `CoverageSnapshotBuilder.ReadDocSectionRefsAsync` reads the manifest first, falls back to legacy parsing only when the manifest is absent (transitional safety net for already-migrated repos that haven't re-indexed yet).

### Tests

- ≈30+ new test methods across `DocSuiteSelectorTests`, `AnalyzerInputBuilderTests`, `ManifestDocumentFilterTests`, `ExclusionPatternMatcherTests`, `SpilloverWriterTests`, `DocsListSuitesHandlerTests`, `DocsShowSuiteHandlerTests`, plus rewritten `DocumentIndexServiceTests` and `LegacyIndexMigratorTests`.
- 0 regressions across `Spectra.Core.Tests`, `Spectra.CLI.Tests`, and `Spectra.MCP.Tests`.

## [1.48.3] - 2026-04-12

### Changed — Testimize migrated from MCP child process to in-process NuGet

- **Direct `Testimize` 1.1.10 NuGet reference** in `Spectra.CLI.csproj`. The library runs in the same process as the CLI — no child process spawn, no JSON-RPC, no MCP handshake.
- **New `TestimizeRunner`** at `src/Spectra.CLI/Agent/Testimize/TestimizeRunner.cs` orchestrates the in-process call. Maps `FieldSpec` values from behavior analysis onto `TestimizeInputBuilder.Add*` calls, maps `config.Testimize.Strategy` / `Mode` strings onto the library's enums, and calls `TestimizeEngine.Configure(...).Generate()`. Runs once per suite between behavior analysis and the batch generation loop (not once per batch).
- **Behavior-analysis schema extended** with a top-level `field_specs[]` array. The AI emits structured field constraints (numeric ranges, string lengths, date ranges, enumerated values, required flags, expected error messages) in the same JSON response as `behaviors`. `BehaviorAnalyzer.ParseFieldSpecs` deserialises it. When the AI returns no field specs, `TestimizeRunner` falls back to the local `FieldSpecAnalysisTools.Analyze` regex extractor over the raw documentation.
- **Test-generation prompt template** rewritten: the old `{{#if testimize_enabled}}` block that instructed the model to call `testimize/generate_hybrid_test_cases` / `testimize/generate_pairwise_test_cases` is replaced by `{{#if testimize_dataset}}`, which embeds a literal `PRE-COMPUTED ALGORITHMIC TEST DATA (from Testimize, strategy=…)` YAML block with the exact values, categories, and expected error messages the engine produced. The model no longer has to "choose" to use Testimize — the values are in the prompt as authoritative facts.
- **New shared types** `Spectra.Core.Models.Testimize.FieldSpec`, `TestimizeDataset`, `TestimizeRow`, `TestimizeCell` — contract between behavior analysis, `TestimizeRunner`, and the prompt embedder. Spectra.Core has no dependency on Testimize itself, keeping the library surface isolated to Spectra.CLI.
- **`testimizeSettings.json` ships with the tool** at `src/Spectra.CLI/Templates/testimizeSettings.json`. Copied to the tool's output directory so `Testimize.FakerFactory.Initialize` finds it at runtime (without it, the library throws `NullReferenceException` before generating anything).
- **`TESTIMIZE OK strategy=… fields=… test_data_sets=… elapsed=…s` log line** in `.spectra-debug.log`, once per suite, when generation succeeds. Replaces `TESTIMIZE CONFIGURED` / `LOADED` / `STATUS_CHANGED` / `DISPOSED` / `GATE mcp_loaded` lines. New skip reasons: `disabled`, `no_field_specs`, `insufficient_fields` (Testimize requires ≥ 2 parameters). Also `TESTIMIZE FALLBACK source=regex fields=<n>` when the regex extractor recovers from an empty AI response, and `TESTIMIZE ERROR exception=<Type> message="…"` when the engine throws.

### Removed

- `src/Spectra.CLI/Agent/Copilot/McpConfigBuilder.cs` + tests — no longer needed, MCP server registration is gone.
- `src/Spectra.CLI/Agent/Testimize/TestimizeDetector.cs` + tests — the `dotnet tool list -g` probe for the old global `Testimize.MCP.Server` tool is obsolete.
- `tests/Spectra.CLI.Tests/Agent/Copilot/TestimizeStrategyResolverTests.cs` — tested `CopilotGenerationAgent.ResolveTestimizeStrategyToolName`, which mapped config strategy to MCP tool names. The helper is deleted.
- MCP event subscription branches in `CopilotGenerationAgent`: `SessionMcpServersLoadedEvent`, `SessionMcpServerStatusChangedEvent`, `mcpServersLoadedTcs` `TaskCompletionSource`, and the 30-second `GATE mcp_loaded` block added in 1.48.2.
- `mcpServers` parameter from `CopilotService.CreateGenerationSessionAsync`.
- `TestimizeMcpConfig` nested class and `Mcp` property from `TestimizeConfig`. Old configs with `testimize.mcp.command` / `args` still parse cleanly — the JSON serializer ignores the unknown keys — but those values no longer affect anything.
- `testimize.mcp` block from the default `spectra.config.json` template.
- `InstallCommand` field from `TestimizeCheckResult` — there is no global tool to install anymore.

### Rewritten

- `TestimizeCheckHandler` now probes the `Testimize` assembly via reflection (`typeof(Testimize.Usage.TestimizeEngine).Assembly`) instead of shelling out to `dotnet tool list -g`. "Installed" means "assembly is loadable in the current process" — always true when Spectra.CLI is running, since it's a compile-time `PackageReference`. `Healthy` means `Enabled && Installed`.

### Why

Across every log from 1.48.1 and 1.48.2 the Copilot SDK consistently fired `TESTIMIZE LOADED` ~700 ms *after* `BATCH START`, never before. The SDK loads MCP servers lazily — the child process doesn't spawn until the first `SendAndWaitAsync` — so the model's tool catalog is frozen before testimize's tools can reach it. Every attempt to gate the send on `SessionMcpServersLoadedEvent` timed out because the event cannot fire until the send it's trying to gate. The in-process path sidesteps the entire race: by the time the prompt is built, the test data already exists as strings that go straight into the prompt, and the model uses them verbatim.

### Notes

- All tests still pass: 514 Core / 351 MCP / 839 CLI (1704 total). New `TestimizeRunnerTests` covers strategy/mode enum mapping, empty-spec skip, insufficient-fields skip, regex fallback recovery, Integer+Email, Date+Integer, and SingleSelect+Integer happy paths.
- Testimize prints its output-generator result to stdout and attempts to copy it to the clipboard on every run. `TestimizeRunner` temporarily redirects `Console.Out` during the `Generate()` call so neither corrupts `--output-format json` nor fails on headless CI.
- Testimize's generators require ≥ 2 parameters (`Pairwise testing requires at least two parameters.`). Single-field suites skip cleanly with `TESTIMIZE SKIP reason=insufficient_fields fields=1 …`.

## [1.48.0] - 2026-04-12

### Added — Spec 043: Parallel Critic Verification & Error Log

- **`ai.critic.max_concurrent` config option** (default `1`, max `20`) — runs the critic verification phase in parallel using a `SemaphoreSlim` throttle. With `max_concurrent: 5` on a 200-test suite, the critic phase typically completes in ~1/5 of sequential time. Output is unchanged: results are written into a pre-sized array indexed by original position, so test files, indexes, and verdicts come back in the same order regardless of completion order. Manual-verdict short-circuit is preserved. Default of `1` keeps the byte-identical sequential path.
- **`.spectra-errors.log` dedicated error log** — companion to `.spectra-debug.log`. Written only when `debug.enabled: true` AND at least one error occurs during the run (lazy file creation; clean runs leave it untouched). Captures full exception type, message, response body (truncated to 500 chars), `Retry-After` header, and stack trace. New `debug.error_log_file` config (default `.spectra-errors.log`) and matching `mode` (append/overwrite) following the debug log. Errors are captured at every catch site that talks to the AI runtime: `BehaviorAnalyzer`, `CopilotGenerationAgent`, `CopilotCritic`, `CriteriaExtractor` (via `AnalyzeHandler`), and `UpdateHandler`. Each captured error gets a `see=.spectra-errors.log` cross-reference suffix on the corresponding debug log line.
- **Rate limit + error counts in Run Summary** — new `Errors`, `Rate limits`, and `Critic concurrency` rows in the Spectre.Console panel. When `Rate limits > 0`, a hint `(consider reducing ai.critic.max_concurrent)` appears next to the count. The same counts suffix the `RUN TOTAL` debug log line as ` rate_limits=<n> errors=<n>` (always present, even on zero runs, for grep-friendly CI consumption).
- **`ErrorLogger` static class** at `src/Spectra.CLI/Infrastructure/ErrorLogger.cs` — mirrors `DebugLogger`'s static-class pattern. Thread-safe via single lock. File-write failures are caught, emit one stderr warning, then disable further writes for the run (graceful degradation; never aborts the run). Includes `IsRateLimit(Exception)` classifier (HTTP 429 / `HttpStatusCode.TooManyRequests` / message-substring fallbacks for `429`, `rate limit`, `too many requests`, `rate_limit_exceeded`).
- **`RunErrorTracker` instance class** at `src/Spectra.CLI/Services/RunErrorTracker.cs` — per-run counters with `Errors` + `RateLimits` properties; thread-safe via `Interlocked`. Lives on `GenerateHandler` and `UpdateHandler` and is forwarded into `BehaviorAnalyzer`, `CopilotGenerationAgent`, `CriticFactory.TryCreate`, and `CopilotCritic` constructor.
- **+14 new tests** — `CriticConfigClampTests` (clamping ≤0→1, >20→20, in-range pass-through, JSON roundtrip), `ErrorLoggerTests` (file lazy-creation, disabled no-op, stack trace + response body capture, response truncation at 500, retry-after, multi-error append, concurrent-write thread safety, `IsRateLimit` classifier), `RunErrorTrackerTests` (counter atomicity under 1000-task contention), and 2 new `RunSummaryDebugFormatterTests` cases for the error/rate-limit suffixes.

### Changed
- `RunSummaryDebugFormatter.FormatRunTotal` gained an optional `RunErrorTracker` parameter; line now always ends with ` rate_limits=<n> errors=<n>`.
- `RunSummaryPresenter.Render` gained optional `errorTracker` and `criticConcurrency` parameters that drive the new rows.
- `CopilotCritic.VerifyTestAsync` distinguishes rate-limit failures from generic exceptions in the debug log (`CRITIC RATE_LIMITED` vs. `CRITIC ERROR`).
- `CriticFactory.TryCreate` and `TryCreateAsync` accept an optional `RunErrorTracker` parameter and forward it to `CopilotCritic`.
- `AgentFactory.CreateAgentAsync` accepts an optional `RunErrorTracker` parameter and forwards it to `CopilotGenerationAgent`.

### Notes
- `max_concurrent > 10` emits a one-line stderr warning at run start about provider rate-limit risk. `max_concurrent > 20` emits a "clamped to 20" warning.
- The error log uses lazy file creation: on a clean run, no `.spectra-errors.log` file is touched, so its mere existence indicates "this run had at least one failure".
- All existing tests still pass (513 Core / 351 MCP / 827 CLI). Adds 14 new tests.

## [1.47.1] - 2026-04-11

### Added
- **`TOOL CALL` lines in `.spectra-debug.log` for the generation flow.** `CopilotGenerationAgent` now subscribes to `ToolExecutionStartEvent` + `ToolExecutionCompleteEvent` from the Copilot SDK and emits one line per tool invocation, with elapsed time computed by correlating start/complete via `ToolCallId`. Format: `TOOL CALL tool=<name> mcp_server=<server-or--> elapsed=<sec>s success=<bool>`. For MCP tools the SDK exposes `McpServerName` + `McpToolName` directly, so testimize calls show as `tool=generate_hybrid_test_cases mcp_server=testimize elapsed=1.23s success=true` — making it possible to verify (a) whether the AI is actually invoking testimize tools during generation, or just ignoring them, and (b) which built-in tools (ReadDocument, GetNextTestIds, BatchWriteTests, ...) take how long. Previously only the testimize lifecycle (CONFIGURED/LOADED/STATUS_CHANGED/DISPOSED) was logged, with no visibility into per-call usage.

### Notes
- Tool-call tracking is per-session, scoped to a single `GenerateTestsAsync` call. The correlation dictionary is `ConcurrentDictionary<string, ...>` since SDK events fire from internal tasks.
- Only added to the generation agent (`CopilotGenerationAgent`). The other Copilot-SDK agents — `BehaviorAnalyzer`, `CriteriaExtractor`, `GroundingAgent` (critic) — don't currently emit `TOOL CALL` lines. They could be extended the same way if needed; the only flow where MCP tools (testimize) are wired in is generation, which is what this change targets.

## [1.47.0] - 2026-04-11

### Added
- **Live progress bars for `spectra ai generate` and `spectra ai update`** (spec 041). Long runs (`--count 40+`) now show real progress feedback in two places:
  - **Terminal**: a `Generating tests` Spectre.Console progress bar advances per batch, followed by a `Verifying tests` bar that increments once per critic call (showing the most recent test ID and verdict). For `update`, an `Updating tests` bar advances per applied proposal.
  - **Browser progress page** (`.spectra-progress.html`): a new live progress section renders the same data driven by an in-flight `progress` object inside `.spectra-result.json`, picked up on the existing 1.5s auto-refresh cycle. Verification bar is dimmed during the generation phase, then activated.
- **`progress` field in `.spectra-result.json`** — present only while a run is in flight (snapshot of phase, target, generated, verified, current batch, total batches, last test ID, last verdict). Removed automatically by `ProgressManager.Complete()` / `Fail()` so the final result file shows `runSummary` instead. Schema documented in `specs/041-progress-bars/contracts/result-json-progress-schema.md`.
- **`ProgressReporter.ProgressTwoTaskAsync(...)`** — new wrapper that creates two sequential Spectre tasks inside a single live region. Handles passed to the action implement a small `IProgressTaskHandle` abstraction so command handlers don't take a direct dependency on Spectre internals.
- **`ProgressSnapshot` + `ProgressPhase` model** at `src/Spectra.CLI/Progress/ProgressSnapshot.cs`.
- **+17 unit tests** — `ProgressBarTests`, `ProgressManagerProgressFieldTests`, `ProgressPageProgressBarTests` covering suppression rules, progress field clear-on-complete/fail, and HTML rendering for generation/verifying/updating phases.

### Changed
- **`ProgressReporter` suppression rules** — now suppresses progress bars not just under `--output-format json`, but also under `--verbosity quiet` and when stdout is non-interactive (redirected, piped, or no TTY). SKILL/CI invocations remain ANSI-free.
- **`ProgressReporter.StatusAsync`** — short-circuits when the reporter is inside an active `ProgressTwoTaskAsync` block, so existing inline `_progress.StatusAsync(...)` spinners inside the batch loop don't conflict with the outer progress bars.
- **`UpdateHandler.ApplyChangesAsync`** — gained an optional `onProposalApplied` callback parameter for per-proposal progress reporting. Existing call sites unaffected.

### Notes
- ETA / time-remaining display, per-test progress within a single generation batch, and formal cancel-with-cleanup on Ctrl+C are explicitly out of scope. See `specs/041-progress-bars/spec.md`.
- `--output-format json` and `--verbosity quiet` behavior is unchanged: SKILLs and CI scripts see no progress-bar output on stdout.

## [1.46.1] - 2026-04-11

### Fixed
- **False `TESTIMIZE UNHEALTHY no_load_event_within_3s` line in debug log.** The 3-second grace window in `GenerationAgent` was based on a wrong assumption about how fast the Copilot CLI's MCP client handshakes with a server — in reality it takes ~60s to attempt + time out an initialize against a non-spec-compliant server. Removed the grace window entirely. The SDK's `SessionMcpServersLoadedEvent` is the single source of truth; when it fires (success or failure), the real status is logged with the real error message. Generation proceeds immediately because the SDK does not block session creation on MCP loading.
- **Session-companion fix in `Testimize.MCP.Server`** (separate repo): the server previously emitted JSON-RPC responses with both `"result"` and `"error":null`, which is a [JSON-RPC 2.0 spec violation](https://www.jsonrpc.org/specification#response_object) — the spec says a response MUST contain `result` OR `error`, not both. The Copilot CLI's MCP client (built on `@modelcontextprotocol/sdk`) correctly rejects malformed responses and times out at ~60s with `MCP error -32001: Request timed out`. Fix: serialize only the field that applies. See `Testimize.MCP.Server/Program.cs` change; requires rebuilding testimize-mcp 1.1.10 from source and reinstalling.

### Notes
- **Zero code-path changes beyond the 3s grace removal** — token tracking, debug log formatting, run summary, `RUN TOTAL` line, and the native `SessionConfig.McpServers` wiring from v1.46.0 are all untouched.
- The SDK's behavior (blocking vs non-blocking session creation on MCP load) was empirically verified by observing the timing in `.spectra-debug.log`: session creation completed immediately, generation ran in parallel with the MCP handshake, and the load event arrived ~68s later with `status=Failed`.

## [1.46.0] - 2026-04-11

### Added
- **Native MCP integration for Testimize** — `spectra ai generate` now passes Testimize to the Copilot SDK via its native `SessionConfig.McpServers` API. The SDK owns the full lifecycle: process spawn, `initialize` handshake, framing variant (Content-Length OR newline-delimited), tool discovery, cost attribution (`AssistantUsageData.Initiator = "mcp-sampling"`), permission prompts, and OAuth. No more custom JSON-RPC protocol client.
- **`McpConfigBuilder.BuildTestimizeServer(TestimizeConfig)`** — small static helper that translates the user-facing `testimize` config block into an `McpLocalServerConfig` for the SDK. Unit-tested in isolation.
- **`CopilotService.CreateGenerationSessionAsync(..., mcpServers)`** — new optional parameter on the session factory that forwards an MCP server map into `SessionConfig.McpServers`. Existing callers unaffected.
- **SDK-driven testimize lifecycle in `.spectra-debug.log`** — the agent subscribes to `SessionMcpServersLoadedEvent` and `SessionMcpServerStatusChangedEvent` and writes `TESTIMIZE CONFIGURED / LOADED / STATUS_CHANGED / DISPOSED` lines driven by the SDK's own status enum (`Connected / Failed / NeedsAuth / Pending / Disabled / NotConfigured`). No more 5-second probe hangs.
- **`testimize_strategy` prompt placeholder** — the `test-generation.md` template now embeds the preferred testimize tool name (derived from `testimize.strategy`) so the AI knows whether to prefer `testimize/generate_hybrid_test_cases` (HybridArtificialBeeColony, default) or `testimize/generate_pairwise_test_cases` (fast Pairwise).
- **Defensive 3-second grace window** — if testimize is configured but the SDK hasn't reported a load status by the time the handler is ready to send the prompt, the agent logs `TESTIMIZE UNHEALTHY reason=no_load_event_within_3s` and continues. The AI will still succeed, just without testimize's optimized test data.
- **+17 tests** — `McpConfigBuilderTests` (7 cases) and `TestimizeStrategyResolverTests` (4 theory cases + 1 fact + 1 edge), plus updates to `TestimizeConditionalBlockTests` and `AnalyzeFieldSpecTests` to reflect the new tool names.

### Fixed
- **Testimize health probe 5-second hang.** Root cause: our custom `TestimizeMcpClient` used `Content-Length: N\r\n\r\n<body>` MCP-spec-v1 framing, but `Testimize.MCP.Server` uses newline-delimited JSON (`ReadLineAsync`/`WriteLineAsync`). Worse, Spectra wrote the JSON body with no trailing `\n`, so testimize's `ReadLineAsync` blocked forever waiting for one — while Spectra's own `ReadLineAsync` blocked waiting for a response. Exactly 5 seconds later, the probe timeout fired. Deleting the client and delegating to the SDK's native MCP implementation fixes this class of bug permanently (the SDK handles both framing variants correctly).

### Removed
- **`src/Spectra.CLI/Agent/Testimize/TestimizeMcpClient.cs`** — the 240-line custom JSON-RPC-over-stdio client with the Content-Length framing bug. Gone.
- **`src/Spectra.CLI/Agent/Testimize/TestimizeTools.cs`** — the `CreateGenerateTestDataTool` `AIFunction` wrapper that routed to the broken client. Gone. The AI now calls the real testimize MCP tools directly.
- **Tests for the deleted classes** — `TestimizeMcpClientTests`, `TestimizeMcpClientGracefulTests`, `TestimizeToolsTests`. Also deleted one obsolete test from `TestimizeCheckHandlerTests` (`Check_EnabledButBogusCommand_...`) that asserted old-client behavior.
- `spectra testimize check`'s "healthy" field now just mirrors `installed` — the real runtime health check moved to `spectra ai generate` where the debug log's `TESTIMIZE LOADED server=testimize status=Connected` line is the authoritative signal.

### Changed
- **`FieldSpecAnalysisTools.cs`** (new file, replaces the surviving half of `TestimizeTools.cs`) — contains `CreateAnalyzeFieldSpecTool` + the local regex-based `ExtractFields` helper. No behavior change; same signatures, new class name scoped to what the code actually does.
- **`test-generation.md` prompt template** — the `{{#if testimize_enabled}}` block now names both real testimize MCP tools explicitly, references the new `{{testimize_strategy}}` placeholder, and instructs the AI to call `AnalyzeFieldSpec` first for prose-described fields.
- **`behavior-analysis.md` prompt template** — same update: references `testimize/generate_hybrid_test_cases` / `testimize/generate_pairwise_test_cases` instead of the deleted `GenerateTestData` wrapper name.

### Notes
- The user-facing config schema (`testimize.enabled`, `testimize.mcp.command`, `testimize.mcp.args`, `testimize.strategy`, `testimize.mode`) is **unchanged**. Existing `spectra.config.json` files continue to work with no edits.
- `TestimizeDetector.IsInstalledAsync()` is unchanged — still checks `dotnet tool list -g` for `testimize.mcp.server`.

## [1.45.2] - 2026-04-11

### Added
- **Run header in `.spectra-debug.log`** — every `generate` / `update` run now writes a header block at the start containing the SPECTRA version, the full user command line, and an ISO-8601 UTC timestamp:
  ```text
  ──────────────────────────────────────────────────────────────
  === SPECTRA v1.45.2 | spectra ai generate checkout --count 20 | 2026-04-11T14:30:00Z ===
  ```
  Makes each run self-identifying when grepping or comparing logs across days.
- **`debug.mode` config option** with two values:
  - `"append"` (**default**): keeps existing log content and prepends a horizontal separator + header before each new run. Good for comparing multiple runs post-hoc.
  - `"overwrite"`: truncates `.spectra-debug.log` at run start so only the latest run is preserved. Good for focused troubleshooting.
  Unknown values fall back to `"append"`. Wired from `GenerateHandler` and `UpdateHandler` at run start via new `DebugLogger.BeginRun()`.
- New `DebugLogger.BeginRun()` static method that materializes the header and honors the mode. Best-effort — never throws, no-op when debug logging is disabled.
- Version is read via `AssemblyInformationalVersionAttribute` so the header reflects the actual installed build.
- Command line is reconstructed from `Environment.GetCommandLineArgs()` (skipping the dotnet tool shim path) so it looks like what the user typed.
- +11 tests: `BeginRun_Disabled_NoFileWritten`, `BeginRun_Overwrite_TruncatesAndWritesHeader`, `BeginRun_Append_ExistingFile_PrependsSeparatorAndHeader`, `BeginRun_Append_MissingFile_CreatesWithHeader`, `BeginRun_UnknownMode_TreatedAsAppend`, `BeginRun_HeaderIncludesIsoTimestamp`, `BeginRun_ThenAppendAi_LogContainsHeaderAndAiLine`, `BeginRun_ThenAppendTestimize_LinesSurvive` (regression test for the mode=overwrite truncate), plus `DebugConfigTests.Default_Mode_IsAppend` and two deserialization round-trip tests.

### Removed
- **`.spectra-debug-analysis.txt`** — no longer written by `BehaviorAnalyzer` on `ANALYSIS PARSE_FAIL`. The parse-fail reason is still logged to `.spectra-debug.log`.
- **`.spectra-debug-response.txt`** — no longer written by `GenerationAgent` after each batch. The `SaveDebugResponse` method and its call site have been deleted. The stale "Check .spectra-debug-response.txt for the raw AI output" error message now points at `.spectra-debug.log`.
- All debug output now flows through a single file: `.spectra-debug.log`.

### Verified
- **Testimize lifecycle lines** (`TESTIMIZE DISABLED` / `START` / `NOT_INSTALLED` / `UNHEALTHY` / `HEALTHY` / `DISPOSED`) are written via `DebugLogger.Append("generate", ...)` after `BeginRun`, so they survive the `mode=overwrite` truncate. Covered by `BeginRun_ThenAppendTestimize_LinesSurvive`.

## [1.45.1] - 2026-04-11

### Added
- **Real token counts from `AssistantUsageEvent`** (spec 040 follow-up) — the Copilot SDK surfaces provider-reported `InputTokens` / `OutputTokens` on a separate `AssistantUsageEvent` (not on `AssistantMessageEvent` as Spectra previously assumed). Every AI call site (BehaviorAnalyzer, GenerationAgent batch loop, GroundingAgent critic, CriteriaExtractor — both methods) now subscribes to this event via a new `CopilotUsageObserver` helper, waits a 200ms grace after the request for ordering-safe capture, and records the real counts into `TokenUsageTracker`. No more `?` placeholders in the normal case.
- **`text.Length / 4` fallback** when the usage event fails to arrive within the grace window — captured by the new `TokenEstimator` service. Fallback values are flagged end-to-end: `~tokens_in=…` / `~tokens_out=…` in the debug log and `"estimated": true` on both the `token_usage` report and each affected phase DTO in JSON.
- **`RUN TOTAL` summary line** written to `.spectra-debug.log` at the end of every `generate` / `update` run, via the new `RunSummaryDebugFormatter`. Format: `RUN TOTAL command=generate suite=checkout calls=24 tokens_in=64480 tokens_out=24240 elapsed=2m45s phases=analysis:1/18.5s,generation:3/52.3s,critic:20/1m34s`. Makes the log self-summarizing — one grep and you have the run-level numbers. When any phase used the estimate fallback, the totals gain `~` prefixes.
- New services: `TokenEstimator`, `CopilotUsageObserver`, `RunSummaryDebugFormatter`.
- +36 tests (TokenEstimatorTests, CopilotUsageObserverTests, RunSummaryDebugFormatterTests, TokenUsageReportEstimatedTests, plus extensions to TokenUsageTrackerTests, DebugLoggerTests, GenerateResultTokenUsageTests).

### Changed
- `PhaseUsage`, `TokenUsageTracker.Record`, `TokenUsageReport`, `PhaseUsageDto`, and `DebugLogger.AppendAi` all carry a new `bool estimated` field / parameter. The flag propagates via logical OR during aggregation — any estimated call in a phase flags the whole phase (and the run total) as estimated. Backwards compatible: the parameter defaults to `false`.
- `UpdateHandler` emits the `RUN TOTAL` line with `calls=0 phases=` as a run-boundary marker (no AI calls today — still useful when grepping the log).

### Notes
- Event ordering between `AssistantUsageEvent` and `SessionIdleEvent` is undocumented in the SDK. The 200ms grace via `TaskCompletionSource` handles both orderings: returns immediately if usage arrived before idle, waits briefly if it arrives after. On timeout, the length-based estimate kicks in.
- `AssistantUsageData.InputTokens` / `OutputTokens` are `double?` in the SDK assembly (not `int` as the XML doc implies) — we cast with `(int)(value ?? 0)`.

## [1.45.0] - 2026-04-11

### Added
- **Interactive model preset menu** (spec 041) — `spectra init -i` gains a new "AI Model Preset" step that offers four curated generator + critic pairings: (1) GPT-4.1 + GPT-5 mini (free, unlimited), (2) Claude Sonnet 4.5 + GPT-4.1 critic (premium, high quality), (3) GPT-4.1 + Claude Haiku 4.5 critic (free gen + cross-family critic), (4) Custom — writes preset 1 defaults so you can edit `spectra.config.json` by hand. Non-custom presets rewrite both `ai.providers[0]` and `ai.critic` in a single step and skip the separate granular critic wizard.
- **Embedded `spectra.config.json` template** — the init config template is now an `<EmbeddedResource>` so `spectra init` produces the same file whether run from published (single-file) builds or from dev source. Previously the fallback path used `ConfigLoader.GenerateDefaultConfig()` which omitted the critic block entirely.

### Changed
- **New default models** (spec 041) — `spectra init` now writes `gpt-4.1` (generator) + `gpt-5-mini` (critic) instead of `gpt-4o` / `gpt-4o-mini`. Both are 0× multiplier on any paid Copilot plan, and they're from different model architectures so the dual-model critic (spec 008) provides genuine cross-verification. `SpectraConfig.Default`, `CriticConfig.GetEffectiveModel()`, `CopilotCritic.GetEffectiveModel()`, and `CopilotService.GetCriticModel()` all reflect the new defaults. Per-provider defaults: `github-models` / `openai` / `azure-openai` → `gpt-5-mini`; `anthropic` / `azure-anthropic` → `claude-haiku-4-5`.
- `spectra init -i` granular critic step provider menu updated: dropped `google` (hard-error since spec 039), added `github-models`, updated `anthropic` / `openai` / `azure-openai` / `azure-anthropic` defaults to current model strings.

### Backwards compatibility
- Existing `spectra.config.json` files with `gpt-4o` / `gpt-4o-mini` (or any other valid model) continue to work unchanged. The Copilot SDK still routes those models. No migration is required — the new defaults only affect fresh `spectra init` runs.

## [1.44.0] - 2026-04-11

### Added
- **Token usage tracking & Run Summary** (spec 040) — every `spectra ai generate` and `spectra ai update` run now prints a Run Summary panel (documents, behaviors, tests, verdict breakdown, duration) plus a per-phase Token Usage table grouped by `(phase, model, provider)` with an estimated USD cost for BYOK providers. `github-models` renders *"Included in Copilot plan (rate limits apply)"*. New `TokenUsageTracker` (thread-safe, one instance per run) records every AI call across analysis, generation, critic, and criteria phases. Hardcoded rate table in `CostEstimator` covers gpt-4o, gpt-4o-mini, gpt-4.1 family, claude-sonnet-4, claude-3-5-haiku, deepseek-v3.2.
- **`run_summary` and `token_usage` in JSON output and `.spectra-result.json`** — SKILLs and the live progress page read the same fields, so `spectra-generate` reports token totals + cost in its final summary message. The `.spectra-progress.html` page gains an AI Calls / Tokens In / Tokens Out / Total / AI Time card grid that updates as batches complete.
- **Model + provider in every AI debug log line** — debug log format gains `model=<name> provider=<name> tokens_in=<n|?> tokens_out=<n|?>` suffix on all AI lines (ANALYSIS, BATCH, CRITIC, UPDATE, CRITERIA). Non-AI lines (testimize lifecycle, file I/O) are unchanged.
- **`debug` config section** (spec 040) — new top-level `debug` block in `spectra.config.json` with `enabled` (bool, **default false**) and `log_file` (string, default `.spectra-debug.log`). `spectra init` writes the section disabled by default. `--verbosity diagnostic` force-enables debug logging for a single run without editing config.

### Changed
- **`.spectra-debug.log` is now opt-in.** Default Spectra runs produce zero debug log files, eliminating stale-file accumulation in CI environments. Existing configs without a `debug` section continue to load (no breaking change).
- Unified `TokenUsage` record now lives in `Spectra.Core.Models` with `PromptTokens` / `CompletionTokens` fields (replaces the unused CLI-scoped `InputTokens` / `OutputTokens` record).

### Removed
- **`ai.debug_log_enabled`** has been removed from `AiConfig`. Use the new top-level `debug.enabled` field instead. Existing configs that still set `ai.debug_log_enabled` are silently ignored (System.Text.Json default behavior for unknown fields).

### Notes
- The Copilot SDK does not currently surface `usage.prompt_tokens` / `completion_tokens` on its response object, so token counts are recorded as `null` (rendered as `?` in the debug log and `0` in the Run Summary table). All other Run Summary fields — call count, per-phase elapsed time, model, provider — are captured for every AI call. When the SDK begins exposing usage, a single read point in each agent picks it up with no further wiring.

## [1.43.0]

### Added
- Tolerant analysis JSON parser (recovers from truncated reasoning-model output).
- Shared `DebugLogger` writes `CRITIC START/OK/TIMEOUT/ERROR` and `TESTIMIZE` lifecycle lines to `.spectra-debug.log`.
- Critic now honors `critic.timeout_seconds` (default bumped 30 → 120).
- Progress page polls terminal pages every 5s for fresh-run detection.
- Better `analysis_failed` error message.

## [1.42.0]

### Added
- Configurable `ai.analysis_timeout_minutes` (default 2).
- `[analyze]` lines in `.spectra-debug.log`.
- `spectra-generate` SKILL handles `analysis_failed` status.

### Changed
- Analyze-only path returns `status: "analysis_failed"` with explanatory message instead of fake `analyzed`/15-recommended.

## [1.41.0]

### Added
- Configurable per-batch generation timeout & batch size: `ai.generation_timeout_minutes` (default 5), `ai.generation_batch_size` (default 30), `ai.debug_log_enabled` (default true).
- Per-batch `BATCH START/OK/TIMEOUT` lines in `.spectra-debug.log`.
- Improved timeout error with remediation snippets.

## [1.36.0] - 2026-04-10

### Added
- **Quickstart SKILL & USAGE.md** (spec 032) — `spectra-quickstart` is the 12th bundled SKILL: workflow-oriented onboarding for Copilot Chat triggered by phrases like "help me get started", "tutorial", "walk me through". Presents 12 SPECTRA workflows with example conversations. Companion `USAGE.md` written to project root by `spectra init` as an offline workflow reference. Both hash-tracked by `update-skills`. Generation and execution agent prompts defer onboarding requests to the new SKILL.
- **Visible default profile format & customization guide** (spec 031) — `profiles/_default.yaml` and `CUSTOMIZATION.md` are now created by `spectra init` and bundled as embedded resources. Profile format is visible/editable instead of hardcoded. New `ProfileFormatLoader.LoadEmbeddedDefaultYaml()` and `LoadEmbeddedCustomizationGuide()` methods.
- **Customizable root prompt templates** (spec 030) — `.spectra/prompts/` directory with 5 markdown templates (behavior-analysis, test-generation, criteria-extraction, critic-verification, test-update) controlling all AI operations. Templates use `{{placeholder}}`, `{{#if}}`, `{{#each}}` syntax. New `analysis.categories` config section with 6 default categories. New `spectra prompts list/show/reset/validate` CLI commands. New `spectra-prompts` SKILL (11th bundled SKILL).
- `ProfileFormatLoader.LoadEmbeddedUsageGuide()` for resolving the bundled `USAGE.md` content.
- Bumped Spectre.Console 0.54.0 → 0.55.0, GitHub.Copilot.SDK 0.2.0 → 0.2.1, Markdig 1.1.1 → 1.1.2 (Dependabot PRs #10, #11, #12).

## [1.35.0] - 2026-04-10

### Added
- `spectra-update` SKILL (10th bundled SKILL) for test update workflow via Copilot Chat
- Agent delegation tables updated for update command routing
- `UpdateResult` extended with `totalTests`, `testsFlagged`, `flaggedTests`, `duration`, `success` fields

## [1.34.6] - 2026-04-09

### Fixed
- Dashboard test file path resolution & version bump

## [1.34.0] - 2026-04-08

### Fixed
- Criteria coverage, index generation, dashboard SKILL & CI pragma fixes

## [1.33.0] - 2026-04-07

### Fixed
- Criteria generation, polling, progress caching & CI build fixes

## [1.32.0] - 2026-04-06

### Changed
- Refined SPECTRA agents/skills CLI workflows

## [1.31.0] - 2026-04-05

### Added
- Coverage semantics fix & criteria-generation pipeline (spec 028)
- `TestCaseParser` now propagates `Criteria` field from frontmatter to `TestCase`
- Criteria loading wired into `GenerateHandler` for per-doc `.criteria.yaml` context

## [1.30.0] - 2026-04-04

### Added
- Docs index SKILL integration, progress page, coverage fix & terminology rename (spec 024)
- `spectra-docs` SKILL (9th bundled SKILL) with structured tool-call-sequence
- `--skip-criteria` flag for docs index command

### Fixed
- Dashboard coverage null-crash fix with zero-state defaults

## Historical Specs (pre-1.30 versioning)

Spec entries that predate the semver `[N.N.N]` release format. Listed newest-first by spec number.

- **039-unify-critic-providers** — critic provider list aligned with generator (canonical 5: github-models, azure-openai, azure-anthropic, openai, anthropic). `github` → `github-models` legacy alias with stderr warning; `google` is now hard error. New `DefaultProvider` constant; case-insensitive resolution.
- **038-testimize-integration** — optional Testimize.MCP.Server integration for algorithmic test data optimization (BVA/EP/pairwise/ABC). Disabled by default. New `testimize` config section, `TestimizeMcpClient`, two AI tools, `spectra testimize check` command. Graceful degradation everywhere.
- **037-istqb-test-techniques** — ISTQB black-box techniques (EP, BVA, DT, ST, EG, UC) added to all 5 prompt templates. New `IdentifiedBehavior.Technique` field, `BehaviorAnalysisResult.TechniqueBreakdown` map, `AcceptanceCriterion.TechniqueHint`. Technique breakdown rendered in analysis presenter and progress page.
- **034-github-pages-docs** — GitHub Pages docs site (Just the Docs theme) at `automatetheplanet.github.io/Spectra/`. Auto-deploys on push to main via `.github/workflows/docs.yml`.
- **033-from-description-chat-flow** — doc-aware `--from-description` flow. `UserDescribedGenerator.BuildPrompt()` testable; best-effort loads matching docs (cap 3×8000 chars) + criteria; resulting tests get `source_refs`/`criteria` (verdict stays `manual`). Intent routing in SKILL/agent.
- **027-skill-agent-dedup** — agents delegate CLI tasks to SKILL files (execution agent ~400 → 120 lines, generation agent ~219 → 81). Standardized "Step N" format and `--no-interaction --output-format json --verbosity quiet` flags.
- **026-criteria-folder-coverage-fix** — renamed `docs/requirements/` → `docs/criteria/` with auto-migration in `AnalyzeHandler`. Skip `_index.*`/`.criteria.yaml`/`_criteria_index.yaml` from criteria extraction. Dashboard uses `AcceptanceCriteriaCoverageAnalyzer`.
- **025-universal-skill-progress** — shared `ProgressManager` + `ProgressPhases`. All 9 SKILL-wrapped commands write `.spectra-result.json`; 6 long-running ones write `.spectra-progress.html` with phase stepper. Renamed `Requirements` → `AcceptanceCriteria`.
- **023-criteria-extraction-overhaul** — "requirements" → "acceptance criteria" rename. Per-document iterative extraction → individual `.criteria.yaml` + `_criteria_index.yaml`. SHA-256 incremental. Import from YAML/CSV/JSON with Jira/ADO column auto-detection, AI splitting, RFC 2119 normalization. `--merge`/`--replace`/`--list-criteria` modes. `spectra-criteria` SKILL.
- **023-copilot-chat-integration** — full VS Code Copilot Chat integration. `--suite` flag, `--analyze-only` two-step flow, automatic batch generation (groups of 30), `.spectra-result.json` lifecycle, `BehaviorAnalyzer` timeout 30s → 2min, 7 bundled SKILLs.
- **022-bundled-skills** — bundled SKILL files + 2 agent prompts created by `spectra init` in `.github/skills/` and `.github/agents/`. SHA-256 hash tracking via `SkillsManifest`. New `spectra update-skills` command, `--skip-skills` flag.
- **021-generation-session** — four-phase generation flow (Analysis → Generation → Suggestions → User-Described). `.spectra/session.json` (1h TTL). New `UserDescribedGenerator`, `DuplicateDetector` (Levenshtein), `SuggestionPresenter`. CLI: `--from-suggestions`, `--from-description`, `--context`, `--auto-complete`.
- **020-cli-non-interactive** — global `--output-format human|json` and `--no-interaction` on all commands. Typed `Results/` models per command, `JsonResultWriter`. Standardized exit codes (0/1/2/3).
- **017-mcp-tool-resilience** — MCP `run_id`/`test_handle` auto-resolve when only one active run/test exists. New `list_active_runs`, `cancel_all_active_runs` tools. Enhanced `get_run_history` with status filter + summary counts.
- **015-auto-requirements-extraction** — AI extraction of testable requirements via Copilot SDK. `RequirementsWriter` (YAML merge, duplicate detection, sequential `REQ-NNN`). CLI: `spectra ai analyze --extract-requirements`.
- **014-open-source-ready** — README redesign, CI pipeline, NuGet publish pipeline, GitHub issue/PR templates, Dependabot.
- **013-cli-ux-improvements** — `NextStepHints` after every command. Init prompts for automation dirs + critic model. New `spectra config add/remove/list-automation-dir` subcommands. Interactive generation continuation menu.
- **012-dashboard-branding** — dashboard branding (company name, logo, favicon, light/dark theme, CSS variable overrides). `BrandingInjector` + `SampleDataFactory`. `dashboard --preview` mode.
- **011-coverage-overhaul** — unified three-type coverage (Documentation, Requirements, Automation). New analyzers/services/models. CLI `--auto-link` writes `automated_by` back into test files.
- **010-smart-test-selection** — cross-suite test search via `find_test_cases` MCP tool. `start_execution_run` accepts `test_ids` and `selection` modes. New `get_test_execution_history`, `list_saved_selections` tools.
- **010-document-index** — persistent `docs/_index.md` with per-doc metadata + SHA-256 incremental updates. `spectra docs index [--force]`. Auto-refresh before `ai generate`. `GetDocumentMapTool` prefers index when available.
- **009-copilot-sdk-consolidation** — unified all AI under GitHub Copilot SDK as the sole runtime. Removed legacy per-provider agent/critic implementations (OpenAiAgent, AnthropicAgent, GitHubModelsAgent, MockAgent, GoogleCritic, OpenAiCritic, AnthropicCritic, GitHubCritic).
- **008-grounding-verification** — dual-model critic flow (generator + verifier), three verdicts (grounded/partial/hallucinated), grounding metadata in YAML frontmatter, configurable critic provider, `--skip-critic` flag.
- **007-execution-agent-mcp-tools** — added MCP tools for execution agents.
- **006-conversational-generation** — two-mode generation (Direct/Interactive), test updates with classification (UP_TO_DATE, OUTDATED, ORPHANED, REDUNDANT), Spectre.Console UX.
- **004-test-generation-profile** — profile support for test generation settings.

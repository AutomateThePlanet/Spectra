# Tasks: Multiple documentation folders

**Input**: Design documents from `specs/106-multiple-doc-folders/`
**Prerequisites**: plan.md, spec.md, research.md, data-model.md, contracts/cli.md, quickstart.md

**Tests**: Included. The constitution requires tests for public APIs and critical paths, and FR-023 (byte-identical single-root
output) can only be held with tests written before the behaviour changes.

**Format**: `[ID] [P?] [Story] Description`. [P] means the task can run in parallel (different files, no unfinished dependency).

## Phase 1: Setup

- [X] T001 Confirm the baseline: run `dotnet build` and `dotnet test` on `106-multiple-doc-folders` (branched from main `1eec907`) and record the pass count in this file's Notes. Every later phase must keep it green.

---

## Phase 2: Foundational (blocks every story)

**Purpose**: The config key, the one root resolver, and single-root parity guards, all in place before any behaviour changes.

- [X] T002 Add the single-root parity guard to `tests/Spectra.CLI.Tests/Golden/GoldenOutputTests.cs` (or a new `tests/Spectra.CLI.Tests/Golden/SingleRootParityTests.cs`). For the `tests/TestFixtures/docs`, `with_archived` and `large_single_suite` fixtures, build the doc index, extract criteria with a fixed input, and set a source baseline. For the `docs` fixture, also snapshot one `compile-critic-prompt` output and one test file written by `ingest-tests` from a fixed input, since FR-023 covers tests and prompts too. Assert byte-for-byte equality with snapshots committed under `tests/Spectra.CLI.Tests/Golden/106/` and captured now from the unchanged code (mask timestamps with `GoldenMasks`). The existing golden suites (`Golden/099`, `Golden/104`, `GoldenOutputTests`) are part of the same guard and must pass with no snapshot change. Add one more fixture case: a single `docs/` root containing both `docs-auth/` and, on a second index, a new `auth/`. Snapshot the second index now; it must stay identical, with suite `auth`, no `prefix_of` and no new warning (the look-alike case from data-model.md).
- [X] T003 [P] Add `LocalDirs` (`[JsonPropertyName("local_dirs")] IReadOnlyList<string>? LocalDirs`, default null) to `src/Spectra.Core/Models/Config/SourceConfig.cs`. Leave `src/Spectra.CLI/Templates/spectra.config.json` without the key (FR-004).
- [X] T004 Create `src/Spectra.Core/Source/DocRootSet.cs` with `DocRoot` (Configured, RelativePrefix, FullPath, Leaf, Exists, Order) and `DocRootSet.Create(string repoRoot, SourceConfig? config)` per data-model.md. Rules: non-empty `LocalDirs` wins; otherwise `LocalDir` (blank → `docs/`); normalise `\`→`/`, strip leading `./`, trim `/`; `.`/empty means the repo root (RelativePrefix "" and Leaf null). Leaf is the last segment sanitised to `DocSuiteEntry.IdRegex`. De-duplicate by full path with `SourceRefResolver.PathComparer` (first wins, add a note). Expose `Roots`, `Primary`, `UsesList`, `Missing`, `Notes`, `FullPaths` and `ContainingRoot(fullPath)` (most specific by longest full path). RelativePrefix for a single default root MUST equal today's `SuiteResolver.NormalizeLocalDirPrefix` output.
- [X] T005 [P] Add `tests/Spectra.Core.Tests/Source/DocRootSetTests.cs`. Cover: absent/empty `local_dirs` falls back to `local_dir`; blank `local_dir` gives `docs/`; normalisation variants (`docs`, `docs/`, `./docs`, `docs\`) give one root; case rule per OS; `.` root; nested roots plus `ContainingRoot` picks the most specific; `Missing`; Leaf sanitising (e.g. `product/My Specs/` gives a valid ID); order kept.
- [X] T006 Add the ignored-`local_dir` warning to `src/Spectra.Core/Config/ConfigLoader.cs` `LoadForReadAsync`, using the raw `JsonObject`. Condition: `source.local_dir` key present, `source.local_dirs` a non-empty array, and the normalised `local_dir` not among the normalised entries. Message as in data-model.md. Add a test in `tests/Spectra.CLI.Tests/Commands/ConfigRuleMatrixTests.cs` (or `tests/Spectra.Core.Tests/Config/`) covering warn and no-warn cases, and confirm the init template still loads with zero warnings.

**Checkpoint**: The root set exists, but nothing uses it yet; T002 snapshots pass.

---

## Phase 3: User Story 1 - Index documentation from several folders (P1) 🎯 MVP

**Goal**: `spectra docs index` covers every configured root, each document once, with suites from the containing root and the owner-keeps-the-name clash rule.

**Independent Test**: A two-root workspace indexes every document once with suites assigned; `compile-analysis-prompt --suite <second-root suite>` works; T002 is still green.

### Tests for User Story 1

- [X] T007 [P] [US1] Add `tests/Spectra.CLI.Tests/Source/SourceDiscoveryMultiRootTests.cs`. Cover: two roots discover the union; nested roots (`product/`, `product/specs/`) yield each file once; include/exclude patterns apply to repo-relative paths in every root; a missing root is skipped; with a `.` root, the tests folder, criteria folder, doc-index folder, `.spectra/` and `.execution/` are not discovered; a single default root returns exactly today's list in the same order. For SC-005, assert that two nested roots holding N files yield exactly N entries, and that `DocumentIndexService` reads and checksums each document once (count the reads through a test seam or a file-access counter).
- [X] T008 [P] [US1] Extend `tests/Spectra.CLI.Tests/Source/SuiteResolverTests.cs`. Cover: default suite from the containing root; `_root` for docs directly in any root (shared, never prefixed); a clash with **no previous manifest** gives the plain name to the first listed root and `<leaf>-<name>` to the others, plus one note; a clash where the previous manifest owns `auth` with `path: docs/auth` keeps `auth` on `docs/` even when `docs/` is listed **second**, and prefixes only the other root; kept prefixes: with a previous manifest holding `auth` ← `docs/auth` and `specs-auth` ← `product/specs/auth`, removing `docs/` (or its `auth/`) keeps `specs-auth` (not `auth`), plus one kept-prefix note; adding a third root `team/` with `auth/` afterwards gives `team/` the plain `auth` while `specs-auth` stays; every worked case in the data-model.md table; prefixed names that still clash merge, plus a note; a leafless `.` root that isn't the owner merges into the owner's suite; frontmatter and `group_overrides` are never prefixed and never trigger a prefix; a single root with frontmatter `auth` plus folder `auth/` is unchanged (merged, no note). Marker: prefixed IDs come back with `PrefixOf` set and plain IDs with it null; an old entry `docs-auth` **without** `PrefixOf` (single root `docs/` with a real `docs/docs-auth/` folder) is never sticky, so a new `docs/auth/` gets `auth`. Pins don't confer ownership: old `auth` holds `docs/auth/*` plus a pinned `api/overview.md` (which sorts first, so the manifest `path` is `api`); adding `team/auth/` listed first leaves `auth` on `docs/` and gives `team/` `team-auth`. A leafless `.` root merged into `docs/`'s `auth` doesn't take the name when `.` is listed first. Notes once: resolving again with `previousAssignment` equal to the last result produces no notes; one document newly joining a prefixed suite produces that suite's note again.

### Implementation for User Story 1

- [X] T009 [US1] Change `src/Spectra.CLI/Source/SourceDiscovery.cs` to walk `DocRootSet.Roots` in order (existing roots only). Yield each full path once (`PathComparer` set), keep the hidden-folder skip and repo-relative pattern matching, and skip SPECTRA output folders that fall under a root (tests dir, criteria dir, doc-index dir). The constructor takes the config (as now) plus the repo root, or a prebuilt `DocRootSet`. Update the constructions in `DocumentIndexService.cs`, `DocumentMapBuilder.cs` and `SourceDocumentLoader.cs`. Check that `DocumentMapBuilder` and `DataCollector` already exclude generated index files via `GeneratedIndexMatcher`, so moving the filter changes nothing for single-root workspaces (T002).
- [X] T010 [US1] Add `PrefixOf` (`[JsonPropertyName("prefix_of")] string?`, default null) to `src/Spectra.Core/Models/Index/DocSuiteEntry.cs`; confirm the manifest writer skips it when null (`IndexWriter` uses `WhenWritingNull`) and the reader tolerates its absence. Change `src/Spectra.CLI/Source/SuiteResolver.cs` to `Resolve(documents, sourceConfig, DocRootSet roots, IReadOnlyDictionary<string,string> previousAssignment, IReadOnlyDictionary<string,string?> previousPrefixOf)` (document path → suite ID from the previous per-suite files; suite ID → `PrefixOf` from the previous manifest). Ownership comes from `previousAssignment` of unpinned documents only, never from `DocSuiteEntry.Path` (data-model.md), and return each final suite's `PrefixOf` alongside the assignments. Compute the directory default against `roots.ContainingRoot` (fall back to the primary prefix for docs outside every root, to keep today's behaviour), apply the owner/prefix/merge rule from data-model.md, and add `Notes` to `ResolutionResult`. Remove `NormalizeLocalDirPrefix` in favour of `DocRoot.RelativePrefix`.
- [X] T011 [US1] Update the `SuiteResolver` callers in `src/Spectra.CLI/Source/DocumentIndexService.cs` (line ~247) and `src/Spectra.CLI/Index/LegacyIndexMigrator.cs` (line ~90) to build one `DocRootSet` and pass it, together with `previousAssignment` (from the previous per-suite index files, which the incremental path already reads at ~207) and `previousPrefixOf` (from the previous manifest's groups). In `EnsureNewLayoutAsync`, read both **even when `forceRebuild` is true** (force still skips reuse of entries and checksums); the legacy migrator passes empty maps. Set `DocSuiteEntry.PrefixOf` from the resolver's result when building manifest groups (~468). Add `ResolutionResult.Notes` and `DocRootSet.Notes` to the existing `NewLayoutResult.ResolutionWarnings` list (`DocumentIndexService.cs` ~489; no new channel), so `src/Spectra.CLI/Commands/Docs/DocsIndexHandler.cs` prints them (JSON: the existing `warnings` array; human: stderr summary).
- [X] T012 [US1] Point the legacy single-file index path at the primary root in `src/Spectra.CLI/Source/DocumentIndexService.cs` (`ResolveIndexPath`, line ~96) and `src/Spectra.CLI/Index/LegacyIndexMigrator.cs` (line ~271) (FR-013).
- [X] T013 [US1] Add tests in `tests/Spectra.CLI.Tests/Commands/DocsIndexCommandTests.cs` for suite stability: index with `docs/` only (suite `auth`), then write `local_dirs: ["docs/", "product/specs/"]` straight into the test's config file (not through `add-doc-dir`, which US3 builds) with its own `auth/` and re-index → `auth` unchanged (same group file, same documents) and new `specs-auth` with `"prefix_of": "auth"` in the manifest, plus one clash note; then re-index with no change → same IDs and no notes; then `--force` → same IDs; then reorder `local_dirs` → same IDs; then remove `docs/` from `local_dirs` (and set `local_dir` to `product/specs/`, as `remove-doc-dir` would) and re-index → `specs-auth` keeps its name and its group file, the `auth` group file is pruned, and one kept-prefix note is reported; then pin each document under `product/specs/auth/` to `auth` with `group_overrides` → the documents move to `auth` and `specs-auth` is pruned. Also index a nested suite (`docs/auth/login/x.md` only, so the manifest `path` is `docs/auth/login`) and confirm ownership still goes to `docs/`. Confirm that group files for suites that disappear (e.g. `specs-auth` after pinning its documents elsewhere) are pruned exactly as for a deleted folder today, in `src/Spectra.CLI/Source/DocumentIndexService.cs`.
- [X] T014 [US1] Add an end-to-end test in `tests/Spectra.Integration.Tests/EndToEndScenarios.cs` (or a new `MultiRootScenarios.cs`). Two roots: `docs index` → manifest lists both roots' docs once → `compile-analysis-prompt --suite billing` (a suite only in the second root) succeeds.
- [X] T015 [P] [US1] Add criteria tests for a document in the second root (FR-012), next to the existing ones in `tests/Spectra.CLI.Tests/Commands/Docs/` (`DocsChangedTests.cs`, `DocsApplyMoveTests.cs`, `DocsRetireTests.cs`) and `tests/Spectra.CLI.Tests/Commands/Criteria/` (`IngestCriteriaStorageTests.cs`). With `local_dirs: ["docs/", "product/specs/"]`: `docs changed` lists a new `product/specs/billing/invoices.md`; `compile-extraction-prompt` and `ingest-criteria --doc product/specs/billing/invoices.md` write its criteria file into the one `docs/criteria/` store; `docs apply-move` from `docs/` to `product/specs/` keeps the criterion IDs; `docs retire` on a second-root doc works; `docs migrate-criteria` migrates a legacy criteria entry for a second-root doc into its per-document file. Fix any code path these tests show still assumes the single root (expected: none beyond discovery, since criteria use repo-relative paths).

**Checkpoint**: Indexing over several roots works; T002 is green.

---

## Phase 4: User Story 2 - Tests citing documents from any folder stay connected (P1)

**Goal**: Every `source_refs` consumer resolves documents in any root, with first-root precedence and notes for ambiguous bare refs.

**Independent Test**: A test citing a second-root document gets its section in the critic prompt, shows up in `update-triage` after an edit, and is relinked after a git rename.

### Tests for User Story 2

- [X] T016 [P] [US2] Extend `tests/Spectra.Core.Tests/Coverage/SourceRefResolverTests.cs`. Cover: a repo-relative ref into the second root resolves; a bare ref present in exactly one root resolves; a bare ref in two roots resolves to the first configured root and records one `SourceRefAmbiguity` listing both; a repo-relative hit beats a root hit silently (today's precedence); refs outside every allowed root are still `OutsideAllowedRoots`; `Locations` yields one `SourceDirRelative` per root with the root set; `ContainingSourceDir` picks the most specific root. Update existing tests to the list constructor.
- [X] T017 [P] [US2] Add rename tests in `tests/Spectra.CLI.Tests/Baseline/` (next to the existing `RenameResolver` tests). A bare ref under root 2 renamed within root 2 is rewritten relative to root 2; a document moved from root 1 to root 2 is rewritten relative to root 2 for a bare ref, and stays repo-relative for a repo-relative ref (FR-017).

### Implementation for User Story 2

- [X] T018 [US2] Change `src/Spectra.Core/Coverage/SourceRefResolver.cs` to `(string repoRoot, IReadOnlyList<string> sourceDirs)`. Allowed roots become the repo root plus every dir. `ResolveOne` tries the repo-relative candidate, then each root in order, recording an ambiguity when the repo candidate is missing and two or more roots match. Add `SourceDir` to `RefLocation`, `Ambiguities` to `SourceRefResolution`, and `ContainingSourceDir(fullPath)`. Remove `SourceDir` and `IsUnderSourceDir`, and update the doc comments (Spec 080 A2 now covers each root).
- [X] T019 [US2] Update `src/Spectra.CLI/Baseline/RenameResolver.cs` `NewRef`: for `SourceDirRelative`, rewrite relative to `ContainingSourceDir(targetFull)` when the target is under a root; otherwise use repo-relative.
- [X] T020 [US2] Pass `DocRootSet.FullPaths` in `src/Spectra.CLI/Baseline/BaselineContext.cs` (line ~101), and add resolver ambiguities to `BaselineContext.Notes` so `update-triage`, `source-baseline` and `relink-sources` report them.
- [X] T021 [P] [US2] Change `src/Spectra.CLI/Source/SourceRefDocumentLoader.cs` and `src/Spectra.CLI/Source/CriticSourceLoader.cs` to take `IReadOnlyList<string> sourceDirs`. The critic loader reports ambiguities through its existing `note` callback; the document loader returns them, or writes them to stderr.
- [X] T022 [US2] Update the callers in `src/Spectra.CLI/Commands/Generate/CompileCriticPromptCommand.cs` (~246), `CompileRepairPromptCommand.cs` (~172) and `CompileRepairBatchCommand.cs` (~145) to build a `DocRootSet` once per command and pass its roots. Ambiguity notes go to stderr or JSON `warnings`, never mixed into JSON stdout.
- [X] T023 [P] [US2] Update `src/Spectra.CLI/Commands/Docs/DocsTopologyHandler.cs` (~35) to use the root set, and add ambiguities to its `warnings`.
- [X] T024 [P] [US2] Update `src/Spectra.CLI/Commands/Update/UpdateHandler.cs` (~279 and ~598, `LoadSourceDocumentsAsync`) to pass the root set to the resolver.
- [X] T025 [US2] Add an end-to-end test in `tests/Spectra.Integration.Tests/` (with T014's scenario): a test citing `product/specs/billing/invoices.md#Refunds` → `compile-critic-prompt` includes the section → `source-baseline --init` → edit the section → `update-triage` buckets the test → `git mv` plus commit → `relink-sources` proposes the new path (skip the git part when git is unavailable, like the existing git tests).

**Checkpoint**: Verification and update loops reach every root; T002 is green.

---

## Phase 5: User Story 3 - Configure and inspect the folders (P2)

**Goal**: `spectra config` shows every root, and three commands manage the list.

**Independent Test**: add, list, then remove a folder; only `source.local_dirs` changes (plus `local_dir` when the removed folder was the one it named); removing the last root exits 1.

- [X] T026 [P] [US3] Add `tests/Spectra.CLI.Tests/Commands/ConfigDocDirTests.cs` (modelled on `ConfigAutomationDirTests.cs`). Cover every row of contracts/cli.md: first add on a single-root workspace writes `[local_dir, new]`; append; duplicate after normalisation; a missing folder warns; remove one of two; removing the folder `local_dir` names sets `local_dir` to the new first entry, and a following `ConfigLoader` load reports no ignored-`local_dir` warning (FR-021); remove the last exits 1; remove unknown; list in human and JSON form (`doc_dirs`, `source`); no config file exits 1.
- [X] T027 [US3] Implement `AddDocDirAsync`, `RemoveDocDirAsync` and `ListDocDirsAsync` in `src/Spectra.CLI/Commands/Config/ConfigHandler.cs`, mirroring the automation-dir handlers (JsonNode rewrite, same messages style), with normalisation via `DocRootSet`. `RemoveDocDirAsync` also rewrites `source.local_dir` to the new first entry when the removed entry equals it after normalisation; no other key changes. Register `add-doc-dir`, `remove-doc-dir` and `list-doc-dirs` in `src/Spectra.CLI/Commands/Config/ConfigCommand.cs`.
- [X] T028 [US3] Change the "Directory" display in `src/Spectra.CLI/Commands/Config/ConfigHandler.cs` (~290) to one line per root with exists marking, only when `local_dirs` is in use. Without it, the output must stay identical to today's line (check T002 / existing config tests). `spectra config` has no JSON form; the JSON listing is `list-doc-dirs` (T027, FR-020).
- [X] T029 [P] [US3] Update the `--help` golden snapshots affected by the new subcommands (`tests/Spectra.CLI.Tests/Golden/`). Only the expected lines may change.

**Checkpoint**: The config UX is complete.

---

## Phase 6: User Story 4 - Mistakes are reported, not fatal (P2)

**Goal**: Missing, duplicate and nested roots, and suite clashes, each produce one clear message and never a failure.

**Independent Test**: one existing root, one missing root, and one nested root: index → one missing-root warning, nested docs once, exit 0.

- [X] T030 [P] [US4] Add `tests/Spectra.CLI.Tests/Commands/Docs/MultiRootReportingTests.cs`. Cover: a missing root warns exactly once per run (human stderr and JSON `warnings`); no root exists matches today's missing-`local_dir` result; a duplicate entry gives one note; single-root workspaces with a missing `local_dir` print no new warning (parity, R8); JSON stdout parses as one document.
- [X] T031 [US4] Emit `DocRootSet.Missing` and duplicate notes once per command (only when `UsesList`) from the commands that build a root set: `DocsIndexHandler.cs`, `InitHandler.cs`, the compile-critic/repair commands, `BaselineContext` consumers, `DocsTopologyHandler.cs`, `UpdateHandler.cs`. Add a small helper on `DocRootSet` (e.g. `Warnings`) so each command forwards one list instead of formatting messages itself.

**Checkpoint**: Every story is complete.

---

## Phase 7: Polish and cross-cutting

- [X] T032 Update `src/Spectra.CLI/Commands/Init/InitHandler.cs` (~152) to index when any root exists, use `DocRootSet.Primary` for the created folder, and never rewrite `local_dirs` on re-init (FR-022). Add a case to `tests/Spectra.CLI.Tests/Commands/InitCommandTests.cs`.
- [X] T033 [P] Replace the hard-coded `docs` folder in `src/Spectra.CLI/Dashboard/DataCollector.cs` (~683) with the root set, keeping its exclude-pattern and generated-index logic (FR-023a). Add a dashboard test with `local_dir: "documentation/"` and with two roots.
- [X] T034 [P] Update the user docs: `docs/configuration.md` (the `local_dirs` key, precedence, clash rule, pinning with `group_overrides`), `docs/cli-reference.md` (the three commands), `docs/document-index.md` (one index for all roots, suite naming across roots, the `prefix_of` manifest field and why prefixed names stay put). Don't use internal spec numbers in user docs.
- [X] T035 [P] Update the bundled skill and agent text under `src/Spectra.CLI/Skills/Content/` that says documentation lives only in `docs/` (grep `local_dir`, `docs/` folder wording) to mention configured documentation folders. Run `spectra update-skills` golden tests if any snapshot the content.
- [X] T036 Add a 106 row to the CLAUDE.md "Recent Changes" table and a CHANGELOG.md entry (Unreleased): `source.local_dirs`, the `config *-doc-dir` commands, suite clash naming, and the dashboard fix.
- [X] T037 Run `dotnet build` (0 warnings) and `dotnet test`. Confirm T002 is green and the count is at least T001's plus the new tests. Then walk through `quickstart.md` steps 1–10 in a scratch workspace and record the results in Notes. Also index the `legacy_index_541docs` fixture once as one root and once split across two roots, and record both times in Notes. This is informational only; the SC-005 guarantee itself is the read count asserted in T007.

---

## Dependencies and execution order

- **Setup (T001)** comes first.
- **Foundational (T002–T006)** blocks every story. T002 must be captured **before** T009/T010/T018 change behaviour.
- **US1 (T007–T015)** depends on Foundational. T015 needs T009 (discovery over every root). No US1 task depends on US3: tests write `local_dirs` into the config directly.
- **US2 (T016–T025)** depends on Foundational. It is independent of US1 except T025, which reuses T014's fixture. T018 (the resolver signature) must land before T019–T024.
- **US3 (T026–T029)** depends on T004 only.
- **US4 (T030–T031)** depends on T004, and on T011 for index warnings.
- **Polish (T032–T037)** after the stories; T034–T035 can start once the behaviour is settled (after T010/T018).

### Within stories

Write the tests first (expect them to fail), then implement. Core changes (T018) come before CLI callers (T019–T024).

## Parallel examples

```text
# Foundational
T003 SourceConfig.LocalDirs   ||  T005 DocRootSetTests (against the T004 API)

# US1
T007 SourceDiscoveryMultiRootTests  ||  T008 SuiteResolverTests
T015 criteria tests (after T009)    ||  T013 DocsIndexCommandTests

# US2, after T018
T021 loaders  ||  T023 topology  ||  T024 legacy update

# Stories, after Foundational
US1 (discovery/suites)  ||  US3 (config commands)
```

## Implementation strategy

1. **MVP**: Setup + Foundational + US1. Documents from several folders are indexed and analysable. Stop and check T002 and T014.
2. **US2**: needed before teams rely on generated tests from the extra folders (verification and update loops).
3. **US3 + US4**: convenience and reporting, which can ship together.
4. **Polish**: init, dashboard, docs, skills, changelog, quickstart.

## Notes

- Single-root parity (FR-023) is the release gate: any diff in T002 is a bug, not a snapshot update.
- New warnings appear only when `local_dirs` is in use (research R8).
- Commit after each task or logical group; `106-*` stays a local branch until asked (project workflow).

### Implementation results

- **T001 baseline** (main `1eec907` + spec files): build 0 errors; Core 1244, CLI 2780 (+2 skipped), Execution 228,
  Integration 8. After US1: CLI 2820 passed, 2 skipped. Final full run: build 0 errors, 0 compiler warnings (the 12 build warnings are NuGet advisories NU1902/NU1903 on `SixLabors.ImageSharp` 3.1.12 in `Spectra.Execution`, unrelated to this spec); Core 1275, CLI 2851 (+2 skipped), Execution 228, Integration 8. In that run `ClaudeMdGuardTests` failed (CLAUDE.md at 152 lines; fixed by merging the duplicate `091` row into `090–091` and folding the doc-dir commands into the `config` line) and `TitleCoveragePerformanceTests` timed out while a timing benchmark ran beside it; both pass when re-run.
- **T002 parity records** (`Golden/106/`, 19 files) were captured from unchanged HEAD in a temporary worktree and pass
  byte for byte after every change; `.gitattributes` marks `Golden/106/** -text` like 099.
- **Test placement**: T008 is a new `SuiteResolverMultiRootTests.cs` (the existing file stays single-root); T014's
  analysis-prompt check is in `Commands/Docs/DocsIndexMultiRootTests.cs`, and T025 is
  `Commands/Git/MultiRootUpdateLoopTests.cs` (critic prompt → baseline → triage LOAD; git rename → relink), both in
  `Spectra.CLI.Tests` because the CLI test workspace runs the real root command in-process; the Integration project has
  no such fixture.
- **SC-005** is asserted as manifest/checksum counts equal to the document count (each file read once) in
  `SourceDiscoveryMultiRootTests.cs`.
- **Vanished suites**: no code prunes group files today, so a suite that loses all documents is absent from the
  manifest but its `groups/<id>.index.md` stays on disk (unchanged behaviour); tests assert manifest absence.
- **Behaviour notes**: the docs index JSON result gained an optional `warnings` array (omitted when empty); with one
  folder it appears only for invalid frontmatter `suite:` values, which were printed but not in the JSON before. The
  output-folder skip (`test-cases/`, `docs/criteria/`, `docs/_index/`) now applies to every root; with the default
  `docs/` those folders hold no `.md`, so single-root discovery is unchanged. A leading `**/` in include/exclude
  patterns now also matches top-level files (needed for a `.` root; `docs/` files always had a slash).
- **T029**: no `--help` golden lists the `config` subcommands; nothing to update. The two skill-text edits (T035)
  changed the install hashes in `Golden/104/` (re-recorded with `SPECTRA_GOLDEN_RECORD_104=1`; hash lines only).
- **T030/T031**: every command that builds a root set forwards `DocRootSet.Warnings` (docs index, topology, compile
  critic/repair prompts and batch, baseline/triage/relink notes, legacy `ai update`). Init always writes the template
  config, so it never has `local_dirs` to warn about. Human-mode output can't be captured in-process (the progress
  console binds at process start), so the reporting tests use JSON; human mode was checked by hand (one `⚠` line).
- **T037 quickstart** (scratch git workspace, built CLI): 1 index ok; 2 add + list show both folders; 3 one clash note,
  suites `auth`/`billing`/`specs-auth`, `prefix_of: auth` only on `specs-auth`, re-index prints no note; 4 `--force`
  and reordered folders keep `auth` → `docs/auth`, `specs-auth` → `product/specs/auth`; 5 pinning `sso.md` to `auth`
  leaves suites `auth`, `billing`; 6 critic prompt contains the Refunds section, no warning; 7 bare ref resolves to
  the first listed folder with the ambiguity warning; 8 baseline created, relink proposes `invoicing.md#Refunds`;
  9 one missing-folder warning plus the `docs-billing` note, exit 0; 10 removing `docs/` moved `local_dir` to
  `product/specs/` (no ignored-`local_dir` warning), removing the last folder exits 1.
- **T037 timing** (informational): the `legacy_index_541docs` fixture holds only a legacy `_index.md`, so 541
  synthetic documents (12 folders, ~110 words each) were indexed with `--force`: one root 3.4 s, split across two
  roots 3.5 s (warm runs, measured while the test suite ran).

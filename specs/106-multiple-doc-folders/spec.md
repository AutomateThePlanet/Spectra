# Feature Specification: Multiple documentation folders

**Feature Branch**: `106-multiple-doc-folders`
**Created**: 2026-12-17
**Status**: Draft
**Input**: User description: "Multiple documentation folders. Today SPECTRA reads source docs from exactly one folder, `source.local_dir` (default `docs/`), and about ten code paths assume that single root. Teams keep product docs in several folders of the same repo (for example `docs/` plus `product/specs/` or per-component doc folders) and cannot point SPECTRA at all of them. Add a list form, `source.local_dirs`, so a workspace can name several doc roots; the existing single `local_dir` keeps working unchanged. Every code path that uses the single root must handle the set of roots. Overlapping or nested roots must not index a document twice; a missing root is reported, not fatal. Existing workspaces with only `local_dir` must produce byte-identical index, criteria and baseline outputs."

## Context

SPECTRA treats one folder, `source.local_dir`, as the home of all source documentation. That one setting decides:

- which documents are discovered and indexed (`spectra docs index`, `init`);
- which doc suite each document belongs to (the first folder beneath `local_dir`, unless frontmatter or `group_overrides` say otherwise);
- how a test's `source_refs` are resolved: repo-relative first, then relative to `local_dir` for legacy bare refs such as `checkout.md`. The same resolution feeds the critic and repair prompts, the source-change baseline, `update-triage`, `relink-sources`, rename detection and `docs topology`;
- where the legacy single-file `_index.md` lives (for migration);
- what `spectra config` shows as the documentation directory.

A workspace whose documentation lives in several folders today must either move the files, or set `local_dir` to the repository root and filter with `include_patterns`. That means walking the whole repository, getting suite names from top-level folders, and excluding SPECTRA's own outputs by hand.

**Terminology**: a *root* and a *documentation folder* are the same thing in this spec: one folder SPECTRA reads source documents from. The configuration key is `local_dirs`; the CLI commands and their JSON output call the same entries *doc dirs* (`add-doc-dir`, `doc_dirs`).

## Clarifications

### Session 2026-12-17

- Q: Two roots produce the same default suite name (`docs/auth/`, `product/specs/auth/`). What happens? → A: Each clashing suite is prefixed with its root's folder name (`docs-auth`, `specs-auth`). If the names still clash after prefixing, those documents merge into one suite.
- Q: Should an existing suite be renamed when a newly added folder clashes with it? → A: No. Existing suites keep their names; only the suite from the newly clashing folder gets the prefix. Example: `docs/auth/` already gives `auth`; adding `product/specs/auth/` gives `specs-auth`, and `auth` stays `auth`. (This refines the previous answer: one folder keeps the plain name, and the others are prefixed.)
- Q: When the folder holding the plain name goes away (removed from the roots, or its `auth/` deleted), does the prefixed suite `specs-auth` take the plain name `auth`? → A: No. A prefixed suite keeps its name too, so nothing that refers to `specs-auth` breaks. The plain name is free for a folder that had no suite for it before. A user who wants `auth` back pins it with `group_overrides`.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Index documentation from several folders (Priority: P1)

A QA lead's product documentation lives in `docs/` (user guides) and `product/specs/` (feature specs). They list both folders in the configuration, run `spectra docs index`, and every document from both folders appears in one documentation index. Each document gets a doc suite and can be used for analysis, generation and coverage, just as if all the files lived in one folder.

**Why this priority**: Without discovery and indexing over several folders, nothing else in this feature has documents to work with. This alone removes the need to move files or index the whole repository.

**Independent Test**: In a workspace with documents in two folders, configure both, index, and check that the manifest lists every document from both folders exactly once with a suite assigned. `spectra ai compile-analysis-prompt --suite <suite from the second folder>` then works.

**Acceptance Scenarios**:

1. **Given** `source.local_dirs` is `["docs/", "product/specs/"]` and both folders hold Markdown files, **When** the user runs `spectra docs index`, **Then** the index contains every matching document from both folders, each once, each with its repo-relative path.
2. **Given** `product/specs/billing/invoices.md` exists, **When** the index is built, **Then** that document belongs to suite `billing` (the first folder beneath the root that contains it), unless its frontmatter or `group_overrides` name another suite.
3. **Given** a document sits directly in a root (for example `product/specs/overview.md`), **When** the index is built, **Then** it belongs to the root fallback suite `_root`, as documents directly in `local_dir` do today.
4. **Given** the same `include_patterns`, `exclude_patterns` and `max_file_size_kb` as today, **When** the index is built, **Then** those rules apply to the documents of every root.
5. **Given** a workspace that sets only `local_dir` (or neither key), **When** the user indexes, generates, extracts criteria or builds a baseline, **Then** every file written is byte-identical to what the current release writes.

---

### User Story 2 - Tests citing documents from any folder stay connected (Priority: P1)

Tests generated from documents in the second folder cite those documents in `source_refs`. Everything that follows a test back to its documentation works for every folder: the critic and repair prompts load the cited sections, the source-change baseline tracks them, `update-triage` sees their edits, `relink-sources` and rename detection follow their moves, and `docs topology` counts their owners.

**Why this priority**: Indexing documents is only useful if the verification and update loops reach them. A test whose source doc is "not found" can't be verified or kept current, so this is as important as Story 1.

**Independent Test**: Generate a test whose `source_refs` point at a document in the second root. Then compile its critic prompt (the cited section is included), set a baseline, edit the document (`update-triage` reports the change), and rename it under git (`relink-sources` proposes the new path).

**Acceptance Scenarios**:

1. **Given** a test cites `product/specs/billing/invoices.md#refunds`, **When** the user compiles its critic or repair prompt, **Then** the cited section is loaded, with no missing-document warning.
2. **Given** a source baseline that includes that test, **When** the cited section changes, **Then** `spectra ai update-triage` puts the test in the bucket it would use for a document in `docs/`.
3. **Given** the cited document is renamed in git, **When** the user runs `spectra ai relink-sources`, **Then** the rename is proposed and the rewritten ref keeps the form the original ref used (repo-relative stays repo-relative; a bare ref stays relative to the root that holds the new location).
4. **Given** an older test with a bare ref `invoices.md` that exists in exactly one root, **When** the ref is resolved, **Then** it resolves to that file.
5. **Given** a bare ref that exists in more than one root, **When** the ref is resolved, **Then** it resolves to the file in the earliest root in the configured order, and the command reports the ambiguity as a note naming every candidate.
6. **Given** tests citing documents in several roots, **When** the user runs `spectra docs topology`, **Then** documents from every root are counted against their git owners.

---

### User Story 3 - Configure and inspect the folders (Priority: P2)

A user can see which documentation folders a workspace uses, and add or remove one without hand-editing JSON.

**Why this priority**: Hand-editing works, so this is convenience. It matters because a wrong or missing folder silently shrinks what SPECTRA sees.

**Independent Test**: Run `spectra config` and check that every configured root is listed with whether it exists. Add a root with the add command, list it, remove it, and confirm the configuration file changes only in that key (plus `local_dir` when the removed folder was the one it named).

**Acceptance Scenarios**:

1. **Given** two roots are configured, **When** the user runs `spectra config` or `spectra config list-doc-dirs` (human or JSON output), **Then** both roots are shown in configured order, and a missing root is marked as missing.
2. **Given** a workspace that uses only `local_dir`, **When** the user adds a second documentation folder through the CLI, **Then** the configuration ends up with `local_dirs` holding the existing folder first and then the new one, and no other setting changes. The file is rewritten the same way the automation-folder commands rewrite it.
3. **Given** a root is listed, **When** the user removes it through the CLI, **Then** it disappears from `local_dirs`; if it was also the folder `local_dir` names, `local_dir` is set to the new first folder, so no "ignored `local_dir`" warning appears afterwards. Removing the last root is refused with a clear message.

---

### User Story 4 - Mistakes are reported, not fatal (Priority: P2)

A configured folder that doesn't exist and suite names that clash between folders are each reported clearly: a missing folder once per command run, a clash in the run where it first appears. Overlapping folders aren't an error: each document is simply indexed once. Work goes on with what can be used.

**Why this priority**: Several folders bring mistakes that a single folder couldn't have. Users need to find them without SPECTRA stopping work over a typo.

**Independent Test**: Configure one existing root, one missing root and one root nested inside the first. Index and check the result: one warning for the missing root, nested documents indexed once, and a successful exit.

**Acceptance Scenarios**:

1. **Given** `local_dirs` lists a root that does not exist, **When** any command that reads documentation runs, **Then** it warns once that the root is missing and carries on with the other roots. (A workspace using only `local_dir` behaves exactly as today: no new warning.)
2. **Given** no configured root exists, **When** the user indexes, **Then** the result matches what happens today when `local_dir` is missing.
3. **Given** `product/` and `product/specs/` are both listed, **When** the index is built, **Then** each document under `product/specs/` is indexed once, and its default suite comes from the most specific root that contains it.
4. **Given** the index already has suite `auth` from `docs/auth/`, **When** the user adds root `product/specs/` (which also has `auth/`) and re-indexes, **Then** `docs/auth/` keeps suite `auth` unchanged, the new folder's documents get suite `specs-auth`, and the command reports the new prefixed suite. Indexing again without changes reports nothing.
5. **Given** no existing index entry owns the clashing name (for example a first index with both roots configured), **When** the index is built, **Then** the root listed first keeps the plain name and the later roots' suites are prefixed.
6. **Given** two prefixed names still clash (for example `team-a/docs/auth/` and `team-b/docs/auth/` both become `docs-auth`), **When** the index is built, **Then** those documents are merged into one `docs-auth` suite, and the command reports the merge.
7. **Given** a suite already exists (plain or prefixed), **When** roots are reordered, added or removed, or the index is rebuilt with `--force`, **Then** the suite keeps its name as long as its folder is still configured and still has documents for it.
8. **Given** `docs/auth/` holds `auth` and `product/specs/auth/` holds `specs-auth`, **When** `docs/` is removed from the roots (or `docs/auth/` is deleted) and the user re-indexes, **Then** `specs-auth` keeps its name, `auth` disappears because it has no documents, and the command notes that `specs-auth` kept its name and can be renamed by pinning.
9. **Given** a document's suite is set by frontmatter or `group_overrides`, **When** the index is built, **Then** that suite name is used as written and never gets a prefix.

---

### Edge Cases

- **Root written in different forms**: `docs`, `docs/`, `./docs` and `docs\` name the same root and count once. On Windows and macOS, names that differ only in case count as one root; on Linux they are different roots, matching the existing path rule.
- **The same root listed twice**: counted once, with a note.
- **A root that is the repository root (`.`)**: allowed. SPECTRA's own output folders (the doc index, criteria, `test-cases/`, `.spectra/`, `.execution/`) and hidden folders are never discovered as source documents, as hidden folders are skipped today.
- **Index and criteria locations**: `docs/_index` and `docs/criteria` (or their configured paths) stay one index and one criteria store for all roots, wherever the roots are.
- **Legacy single-file `_index.md`**: migration looks for it in the first root only, where it lives today.
- **Order of roots**: the order decides exactly two things: which root a bare ref resolves to when it matches several roots, and which root keeps a clashing suite name when no existing index entry owns it (a first index, or after the index is deleted). Once a suite is in the index, reordering roots never changes its ID (US4 scenario 7). Entry order in the index, criteria and baseline files stays path-sorted, independent of root order.
- **A root outside the repository** (for example `../product-docs/docs`): each listed root is accepted on the same terms `local_dir` is accepted today (Spec 080 A2 lets ref resolution use a source folder outside the repository). This feature adds no new outside-repository support.
- **Moving a document between roots**: handled as a rename by `relink-sources`, `docs apply-move` and the baseline, like a move within one folder.
- **Both keys set**: when `local_dirs` is present and non-empty, it is the full list of roots and `local_dir` is ignored. If `local_dir` is also written explicitly and isn't in the list, a warning says it is being ignored.
- **`local_dirs` present but empty**: treated as absent, so `local_dir` (or its default) applies.
- **Adding a root never renames an existing suite**: the folder that owns a suite name in the current index keeps it, so `--suite auth`, `--doc-suite auth` and anything else that refers to an existing doc suite keeps working. Only the newly clashing folder's suite is prefixed.
- **Index deleted or never built**: there is no previous owner, so the root listed first keeps the plain name. That is the same result as adding the folders one at a time with `add-doc-dir`, which appends. Kept prefixes also come from the index, so deleting the index (not `--force`, which still reads it) can change which folder holds a plain name; `group_overrides` pins are the way to fix a name independently of the index.
- **The owning folder is removed from the roots or loses its documents**: the plain name's suite disappears (it has no documents), but no other suite is renamed: a prefixed suite such as `specs-auth` keeps its name, with a note. The plain name is free for a folder that had no suite for it in the existing index, for example a folder added later. To move a prefixed suite back to the plain name, pin its documents with `group_overrides`.
- **Root fallback suite**: documents placed directly in different roots all belong to `_root`, which is shared and never prefixed. It is the fallback, not a folder-named suite.
- **A root that is the repository root (`.`) has no folder name, so it can't be prefixed**: if it owns the clashing name, it keeps it; if it doesn't, its documents merge into the owner's suite, and the command reports the merge.

## Requirements *(mandatory)*

### Functional Requirements

**Configuration**

- **FR-001**: The `source` section MUST accept an optional `local_dirs` key holding an ordered list of documentation folders.
- **FR-002**: When `local_dirs` is absent or empty, SPECTRA MUST behave exactly as today, using `local_dir` (default `docs/`) as the single root.
- **FR-003**: When `local_dirs` is present and non-empty, its entries MUST be the complete, ordered set of documentation roots, and `local_dir` MUST be ignored. If `local_dir` is also written explicitly and isn't one of the roots, a warning MUST say so.
- **FR-004**: The embedded init template MUST keep `local_dir` and MUST NOT require `local_dirs`. No configuration section or key becomes required. Configuration rules MUST be checked against the init template.
- **FR-005**: Root entries MUST be normalised (separators, trailing slash, leading `./`) and de-duplicated using the existing path comparison rule before use.

**Discovery and suites**

- **FR-006**: Discovery MUST cover every configured root that exists and apply the existing include patterns, exclude patterns, size limit and hidden-folder rule to each root.
- **FR-007**: Each document MUST be discovered and indexed at most once, even when roots are nested or overlap.
- **FR-008**: Suite assignment MUST keep its priority order: frontmatter suite, then `group_overrides`, then the directory default. The directory default MUST be the first folder beneath the most specific root that contains the document, or `_root` when the document sits directly in that root.
- **FR-009**: When directory-default suite names from different roots clash, at most one root MUST hold the plain name. The holder is the clashing root that had documents in that suite in the existing index, counting only documents whose suite isn't set by frontmatter or `group_overrides` in this run: a document pinned in from another folder never makes its folder the holder. If several clashing roots qualify, a root with a folder name wins over the repository root `.`, then the first listed. A clashing root that had such documents in suite `<root folder name>-<suite>` in the existing index, where that entry is marked as created by this prefix rule, MUST keep that prefixed name and does not compete for the plain name. Only the marker counts: a real folder whose name merely looks prefixed (`docs/docs-auth/`) is never treated as a kept prefix. When no root holds the plain name in the existing index, the owner is the first-listed clashing root among those without a kept prefixed name. Both rules MUST be applied the same way with `--force`. Taken together, a suite ID already in the index keeps its name while its root still has documents for it. Every other clashing root's documents MUST be placed in a suite named `<root folder name>-<suite>`, where the root folder name is the last segment of the containing root's path (`docs/` → `docs`, `product/specs/` → `specs`), sanitised to the suite-ID rules. No existing suite is renamed. If a prefixed name equals any other suite name (another prefixed name, or a pinned one), those documents MUST be merged into one suite with that name. Each new prefixed suite, each new cross-root merge (a prefixed name meeting another suite name, or a nameless `.` root merging into the owner's suite) and each prefixed suite that keeps its name after the plain name's folder goes away MUST be reported, one note per affected suite, in the run where it first happens; later runs with the same result print nothing. Merges inside one root (frontmatter `auth` plus folder `auth/`) are not reported, as today. Suites set by frontmatter or `group_overrides` MUST NOT be prefixed and MUST NOT trigger a prefix: only a directory-default name that comes from two or more roots counts as a clash. That keeps single-root behaviour unchanged, since a frontmatter suite matching a folder name merges today.
- **FR-009a**: Suite names without a clash MUST stay unprefixed, except a suite that keeps a prefixed name it already had in the existing index (FR-009). A single-root workspace therefore never sees a prefix.
- **FR-010**: SPECTRA's own outputs (doc index folder, criteria folder, tests folder, `.spectra/`, `.execution/`) MUST never be discovered as source documents, whatever roots are configured.

**One index, one criteria store**

- **FR-011**: The documentation index MUST remain one index (manifest, checksums, per-suite files) covering every root. A suite created by the prefix rule MUST be marked as such in the manifest, so the kept-prefix rule (FR-009) can recognise it. The marker MUST be absent for every other suite, so a single-root index is unchanged (FR-023).
- **FR-012**: Criteria extraction (`docs changed`, `compile-extraction-prompt`, `ingest-criteria`, `docs apply-move`, `docs retire`, `docs migrate-criteria`) MUST accept documents from any root and keep one criteria store.
- **FR-013**: The legacy single-file index migration MUST look only in the first root.

**Source references**

- **FR-014**: Resolving a test's `source_refs` MUST accept a document in any root: fully qualified, repo-relative, or a legacy bare ref relative to a root.
- **FR-015**: A ref that exists at its repo-relative path MUST resolve there before any root is tried, with no note, as today. Only when it doesn't, a bare ref that matches files in more than one root MUST resolve to the earliest root in configured order, and the command MUST report the ambiguity as a note naming every candidate.
- **FR-016**: The source-change baseline, `update-triage`, `update-ack`, `source-baseline`, `relink-sources`, git rename detection and `docs topology` MUST treat documents in every root the same as documents in the single root today.
- **FR-017**: When a rename rewrites a ref, the ref MUST keep its original form: repo-relative stays repo-relative, and a bare ref is rewritten relative to the root that contains the new location.
- **FR-018**: The critic, repair and batch-repair prompts, and the legacy `ai update` classifier, MUST load cited documents from any root.

**Reporting and setup**

- **FR-019**: When `local_dirs` is in use, a listed root that doesn't exist MUST produce exactly one warning per command run and MUST NOT stop the command. In JSON mode the warning MUST go into the result's warnings, and stdout MUST hold only the JSON document. When only `local_dir` is configured, a missing folder MUST behave exactly as today, with no new warning (FR-023).
- **FR-020**: `spectra config` MUST show every root in configured order, with whether it exists. That command has no JSON form today and this feature adds none; the machine-readable list is `spectra config list-doc-dirs --output-format json` (FR-021).
- **FR-021**: The CLI MUST offer commands to add, remove and list documentation folders, mirroring the existing automation-folder commands. They MUST change only `source.local_dirs` (moving the current `local_dir` into the list the first time a second folder is added) and MUST refuse to remove the last root. One exception: when the removed folder is the one `local_dir` names, `local_dir` MUST be set to the new first folder, so a CLI change never leaves behind the ignored-`local_dir` warning of FR-003.
- **FR-022**: `spectra init` MUST keep creating and indexing the single default folder for a new workspace. When re-run on a workspace that already has `local_dirs`, it MUST index every existing root and never rewrite the list.

**Compatibility and guidance**

- **FR-023**: For a workspace that sets only `local_dir` (or neither key), every file SPECTRA writes (index, criteria, baseline, tests, prompts) MUST be byte-identical to the current release's output for the same input.
- **FR-023a**: The dashboard's documentation coverage MUST read documents from the configured roots. Today it always reads `docs/` and ignores `local_dir`.
- **FR-024**: The user documentation, the configuration reference and the bundled skills/agents that mention the documentation folder MUST describe multiple folders, and must not suggest that `docs/` is the only place documentation can live.

### Key Entities

- **Documentation root**: a folder SPECTRA reads source documents from. It has a configured spelling, a normalised full path, a position in the configured order, and an "exists" state. A workspace has one or more.
- **Root set**: the ordered, de-duplicated list of documentation roots resolved from `local_dirs`, or from `local_dir` when `local_dirs` is absent or empty. All features read roots from this one source.
- **Containing root**: for a given document, the most specific root whose folder contains it. Its default suite is computed from this root.
- **Prefixed suite**: a doc suite whose ID the clash rule built as `<root folder name>-<suite>`. The index records the plain name it came from, which is how the suite keeps its name on later runs.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A workspace with documentation in three separate folders can index, generate, verify and update tests from all three without moving a file or editing an include pattern. 100% of the documents that match the patterns appear in the index exactly once.
- **SC-002**: For every existing test fixture workspace that uses only `local_dir`, the index, criteria, baseline, written test files and compiled prompts are byte-identical before and after the change (0 differing bytes).
- **SC-003**: Every command that resolves `source_refs` reports zero "missing document" results for refs that point at existing documents in any configured root.
- **SC-004**: With `local_dirs` in use, a missing or duplicated root produces exactly one clear message per command run, a nested root indexes each document once, and none of them causes a non-zero exit on its own.
- **SC-005**: Indexing several roots reads and checksums each document exactly once: two roots holding N documents in total do the same per-document work as one root holding the same N documents, and nested roots add none.
- **SC-006**: A user can find out which folders a workspace reads documentation from with a single command.

## Assumptions

- Roots are folders, not glob patterns. Finer selection stays with `include_patterns` and `exclude_patterns`, which apply to all roots alike.
- `include_patterns` and `exclude_patterns` stay matched against repo-relative paths, as today, so existing patterns keep their meaning.
- One doc index and one criteria store serve all roots. Per-root indexes are out of scope.
- Remote documentation sources (`source.mode` other than `local`, Copilot spaces) are out of scope and unchanged.
- Roots outside the repository: see Edge Cases.
- The add/remove/list commands follow the naming and output style of `spectra config add-automation-dir` / `remove-automation-dir` / `list-automation-dirs`.
- Git stays optional. Every behaviour except rename detection and `docs topology` works without git, as today.

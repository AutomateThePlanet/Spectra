# Research: Multiple documentation folders (Spec 106)

All findings below are from `main` at `1eec907` (release 2.9.0). There were no open `NEEDS CLARIFICATION` items after the spec
session; this file records the design decisions and the code facts they rest on.

## R1. Where the single root is used today

| Place | Use of `source.local_dir` | Change |
|-------|---------------------------|--------|
| `Spectra.Core/Models/Config/SourceConfig.cs` | `LocalDir` (default `docs/`) | add `LocalDirs` |
| `Spectra.CLI/Source/SourceDiscovery.cs:33` | walks one folder | walk every root, dedupe |
| `Spectra.CLI/Source/SuiteResolver.cs:41,82` | directory default beneath one prefix | containing root + clash rule |
| `Spectra.Core/Coverage/SourceRefResolver.cs` | one `_sourceDir` (allowed root + bare-ref fallback) | list of roots |
| `Spectra.CLI/Baseline/BaselineContext.cs:101` | builds resolver | pass roots |
| `Spectra.CLI/Baseline/RenameResolver.cs:128` | `IsUnderSourceDir`/`SourceDir` for ref rewrite | containing root of the target |
| `Spectra.CLI/Commands/Docs/DocsTopologyHandler.cs:35` | builds resolver | pass roots |
| `Spectra.CLI/Source/SourceRefDocumentLoader.cs`, `CriticSourceLoader.cs` | `sourceDir` string | roots list |
| `CompileCriticPromptCommand.cs:246`, `CompileRepairPromptCommand.cs:172`, `CompileRepairBatchCommand.cs:145` | pass `LocalDir ?? "docs"` | pass roots |
| `Spectra.CLI/Commands/Update/UpdateHandler.cs:279,598` | legacy `ai update` resolver | pass roots |
| `Spectra.CLI/Source/DocumentIndexService.cs:96`, `Index/LegacyIndexMigrator.cs:271` | legacy `_index.md` path under the root | first root |
| `Spectra.CLI/Commands/Init/InitHandler.cs:152` | indexes when the root exists | any root exists |
| `Spectra.CLI/Commands/Config/ConfigHandler.cs:290` | shows one directory | show every root |
| `Spectra.CLI/Dashboard/DataCollector.cs:683` | **hard-codes `docs`** and ignores `local_dir` (existing bug) | use roots |

Consumers of discovery that need no change of their own, because they go through `SourceDiscovery`: `DocumentIndexService.DiscoverFiles`,
`DocumentMapBuilder`, `SourceDocumentLoader`. Criteria commands (`docs changed`, `ingest-criteria`, `apply-move`, `retire`)
take repo-relative document paths and never read `LocalDir`. They work on any root once discovery and the index include it.

## R2. One root set, resolved in one place

- **Decision**: Add a small Core type, `DocRootSet` (namespace `Spectra.Core.Source`), built once from `(repoRoot, SourceConfig)`. It
  holds the ordered, normalised, de-duplicated roots, and answers `ContainingRoot(fullPath)` (most specific root), `Primary`
  (the first root) and `Missing` (configured roots that do not exist). Every place in R1 asks this type instead of reading
  `LocalDir`.
- **Rationale**: Fourteen call sites each turn `LocalDir` into a path in their own way (`?? "docs"`, `?? "docs/"`,
  `TrimEnd`, `IsNullOrWhiteSpace`). One resolver removes those differences and makes the "local_dirs wins over local_dir" rule
  exist exactly once. This is the third (and more) use, so it clears the constitution's abstraction bar (V).
- **Alternatives considered**: (a) Keep `LocalDir` and add a loop at each site. That duplicates the precedence and
  normalisation rules fourteen times, rejected. (b) Rewrite `LocalDirs` into `LocalDir` at load time. That can't represent
  several roots, rejected.

## R3. Config shape and precedence

- **Decision**: `source.local_dirs: string[]` is optional. When it is present and non-empty it is the full root list; otherwise the
  single `local_dir` (default `docs/`) is. The init template keeps `local_dir` and gains no new key. `ConfigLoader.LoadForReadAsync`
  already has the raw `JsonObject`. It adds a warning when `source.local_dir` is written explicitly, `local_dirs` is non-empty,
  and the `local_dir` value is not among the normalised roots.
- **Rationale**: Spec 083 rule: no section or key is ever required, and rules are checked against the init template. A typed
  default (`LocalDir = "docs/"`) can't show whether the user wrote the key, so the explicit-key check has to use the raw
  JSON, which the loader already parses.
- **Alternatives considered**: Merging both keys (union) makes it ambiguous which root comes first for bare-ref precedence,
  rejected. Deprecating `local_dir` would churn every existing workspace and the template, rejected.

## R4. Normalisation and de-duplication

- **Decision**: Normalise `\` → `/`, strip a leading `./`, trim trailing `/`, resolve to a full path under the repo root, and
  de-duplicate with `SourceRefResolver.PathComparer` (ordinal on Linux, ignore-case elsewhere: the Spec 102 rule). `.` or an
  empty-after-trim entry means the repository root. A duplicate produces one note.
- **Rationale**: Reuse the one path-equality rule SPECTRA already has.

## R5. Discovery over several roots

- **Decision**: `SourceDiscovery` walks each existing root in order, skipping hidden folders as today. It yields a file only the first
  time its full path is seen (so nested or overlapping roots yield each file once). It applies include/exclude patterns to the
  **repo-relative** path, unchanged. It also skips SPECTRA's output folders when they lie under a root: the doc index folder,
  the criteria folder, the tests folder, `.spectra/` and `.execution/`. The last two are hidden and already skipped.
- **Rationale**: Patterns already match repo-relative paths, so existing patterns keep their meaning. The output-folder skip
  only matters when a root contains them (e.g. a `.` root). With the default `docs/` root, the tests folder is not under it,
  and the index folder is already filtered in `DocumentIndexService.DiscoverFiles`. Single-root output is therefore
  unchanged (FR-023). Moving the index-folder filter into discovery is equivalent for existing workspaces, because every
  consumer then sees the same filtered set. Today `DocumentMapBuilder` and `SourceDocumentLoader` don't filter
  `docs/_index/groups/*.index.md` themselves; check whether they rely on `GeneratedIndexMatcher` downstream before moving it
  (verified in tasks). If they don't, filtering earlier changes their output and must be recorded as a fix, not a regression.
- **Order**: the index already sorts entries by path (`DocumentIndexService` sorts ordinally), so entry order doesn't depend on
  root order. Root order still matters for bare-ref precedence (R7) and for the clash owner when no previous manifest entry
  owns the name (R6).
- **Work per document**: each file is yielded once, so it is read and checksummed once however many roots reach it (SC-005).

## R6. Suite resolution and the clash rule

- **Decision** (from the clarification, refined for single-root parity):
  1. Frontmatter suite, then `group_overrides`: pinned, never prefixed (unchanged).
  2. Directory default: first segment beneath the **containing root** (most specific), or `_root` when the doc sits directly
     in it.
  3. Clash: a directory-default name, other than `_root`, produced by **two or more distinct roots**.
  4. Owner: at most one clashing root holds the plain name. It is the clashing root that had **unpinned documents in that
     suite in the previous index**, read from the previous per-suite index files (document path → suite). If several do, a
     root with a leaf wins over the leafless `.` root (which can only have joined by merging), then configured order.
     Using the manifest's `DocSuiteEntry.Path` instead was rejected: `DerivePath` sets it to the directory of the suite's
     first document in path order, which can be a document pinned in from another folder (`api/overview.md` pinned to
     `auth` makes it `api`), and that would hand the name to the wrong folder.
     **Kept prefixes**: a root that had unpinned documents in `<leaf>-<name>` in the previous index keeps it, and doesn't
     compete for the plain name, even when the plain name's holder is gone (clarification 3: prefixed suites are never
     renamed back). The entry must carry the new optional marker `prefix_of: <name>`, written only when the prefix rule built the ID. Recognising a
     kept prefix from the ID and folder alone was rejected: in a single-root workspace a real folder `docs/docs-auth/` would
     look like a kept prefix and capture a later `docs/auth/`, breaking single-root parity. The manifest writer already skips
     null fields (`IndexWriter`, `WhenWritingNull`), so the marker never appears in a single-root index. When nobody
     held the plain name, the earliest remaining contender in configured order takes it. `DocumentIndexService`
     already reads the previous manifest and per-suite files for incremental indexing. With `--force` it skips that read
     today, so it must still read the manifest's markers and the per-suite files' document lists for ownership, while
     re-extracting content as before.
  5. Every other clashing root's documents get `<leaf>-<name>`, where `<leaf>` is the containing root's last path segment,
     sanitised to `DocSuiteEntry.IdRegex`. A non-owner root with no leaf (the repository root `.`) can't be prefixed, so its
     documents merge into the owner's suite.
  6. Merge: documents whose final IDs are equal share one suite. That is how grouping already works, so "merge" needs no
     extra code, only a note.
  7. Notes describe changes, so each prints only in the run where it first applies: a prefixed suite (`suite 'auth' also
     found in product/specs/; its documents are in suite specs-auth (auth stays with docs/)`) or a cross-root merge when
     one of its documents is new or changed suite since the previous index; a kept prefix (`suite specs-auth keeps its name;
     'auth' no longer has documents. Pin with group_overrides to rename it`) in the run where the plain suite empties.
     "Changed suite" compares with the previous per-suite index files, which incremental indexing already reads (and which
     `--force` must also read for this). Merges inside one root (frontmatter `auth` plus folder `auth/`) never get a note,
     so single-root warnings stay as today. Notes are returned on `ResolutionResult` and surfaced by `docs index` (and
     `init`) as warnings.
- **Rationale**: Pinned names never trigger a prefix, so a single-root workspace (where frontmatter `auth` and folder `auth/`
  already merge) is unaffected. `_root` is the fallback, not a folder name, so prefixing it would only scatter root-level docs.
- **Effect on existing doc-suite references**: none. Test suite `auth` relies on an exact doc-suite match in `DocSuiteSelector`
  (`docSuite ?? suite`), and the owner rule keeps `auth` where it was, so nothing that refers to an existing doc suite
  breaks. The new folder's suite (`specs-auth`) is new, so no reference to it exists yet, and once it exists the kept-prefix
  rule stops it changing. No selector change is needed.
- **Why ownership comes from the previous manifest and not only root order**: root order alone would rename an existing
  suite in a case like this: `specs/auth/` gives `auth` (and `docs/`, listed first, has no `auth/`), then someone creates
  `docs/auth/`. Order alone would give `auth` to `docs/` and rename the existing suite to `specs-auth`. The previous index
  already records which suite each document was in, so ownership costs no new state. Root order is only the fallback when there is
  no previous index, which gives the same result as adding the folders one by one with `add-doc-dir`, since it appends.
- **Determinism**: the suite IDs are a function of the configured roots, the documents and the previous index (manifest and per-suite files), all of
  which are committed files. That is the same inputs the incremental indexer already uses.
- **Alternatives considered**: (a) Prefixing every clashing root (the first answer) renames existing suites, rejected by the
  user as unnecessary risk. (b) Root order only: see above. (c) Refusing would block work, rejected. (d) Handing the plain
  name to a prefixed suite when its holder disappears (`specs-auth` → `auth`) renames an existing suite and breaks
  `--doc-suite specs-auth`; rejected by the user in favour of kept prefixes. Getting the plain name back is an explicit
  `group_overrides` pin.

## R7. Source-ref resolution with several roots

- **Decision**: `SourceRefResolver` takes `IReadOnlyList<string>` roots (the `DocRootSet` full paths). Allowed roots are the repo
  root plus every doc root. Resolution order: fully qualified, then repo-relative, then each root in configured order (legacy
  bare refs). When the repo-relative candidate doesn't exist and two or more roots have the file, the first wins and the
  resolution records an `Ambiguity(ref, candidates)`. `RefLocation` gains the root it was interpreted against
  (`SourceDirRelative` candidates are produced once per root). `IsUnderSourceDir`/`SourceDir` become `ContainingSourceDir(fullPath)`,
  which `RenameResolver.NewRef` uses so a bare ref is rewritten relative to the root that holds the new location (FR-017).
- **Rationale**: Keeps today's precedence (repo-relative wins silently over a root match) and adds only the multi-root
  ambiguity, which is new information the user needs (FR-015).
- **Surfacing**: commands that already print resolver notes (baseline `Notes`, critic loader `note` callback, topology warnings)
  add ambiguity notes. Others print them to stderr (JSON stays clean, constitution III).
- **Alternatives considered**: Erroring on ambiguity would break legacy suites that happen to have duplicates, rejected.

## R8. Missing roots

- **Decision**: `DocRootSet.Missing` lists configured roots that don't exist. Each command that builds the set reports
  `documentation folder '<x>' does not exist; skipped` once, via its existing warnings channel (JSON `warnings`, or stderr), and
  carries on. When no root exists, behaviour equals today's missing `local_dir` (discovery yields nothing).
- **Single-root parity**: today a missing `local_dir` produces no warning. To keep byte-identical stdout/JSON for single-root
  workspaces, the missing-root warning is emitted **only when `local_dirs` is in use**.

## R9. Config commands

- **Decision**: Add `spectra config add-doc-dir <path>`, `remove-doc-dir <path>` and `list-doc-dirs`. They mirror the automation-dir
  handlers and their `JsonNode` rewrite. The first `add-doc-dir` on a single-root workspace writes `local_dirs: [<current local_dir>,
  <path>]` and leaves `local_dir` as is (ignored, and equal to the first entry, so no warning). Removing the last entry is refused
  with exit 1. `spectra config` shows every root with an exists flag. Its JSON output (if the command has one) gains a
  `doc_dirs` array; check the current JSON shape in tasks.
- **Rationale**: Constitution IV (CLI-first). Same UX as the existing directory-list commands. New CLI commands need the
  justification recorded in the plan's Constitution Check.

## R10. Out of scope and unchanged

- Remote sources (`mode` ≠ `local`), per-root indexes or criteria stores, and glob roots.
- Roots outside the repository: accepted exactly as `local_dir` is today (Spec 080 A2 makes the source folder an allowed root
  even outside the repo). Discovery would produce `../…` relative paths for those, as it does today. No new guarantees.

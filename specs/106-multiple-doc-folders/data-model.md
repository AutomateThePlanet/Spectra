# Data Model: Multiple documentation folders (Spec 106)

## Configuration: `source` section

| Key | Type | Default | Notes |
|-----|------|---------|-------|
| `local_dir` | string | `docs/` | Unchanged. The single root when `local_dirs` is absent or empty. Stays in the init template. |
| `local_dirs` | string[] | absent | **New**, optional. When non-empty, it is the complete ordered root list and `local_dir` is ignored. |
| `include_patterns` / `exclude_patterns` | string[] | unchanged | Still matched against repo-relative paths; apply to every root. |
| `max_file_size_kb`, `group_overrides`, `doc_index_dir`, `doc_index` | | unchanged | `doc_index_dir` is still one index for all roots. |

Validation (warnings, never errors):

- `local_dir` written explicitly + `local_dirs` non-empty + `local_dir` not among the normalised roots → `source.local_dir ('<x>') is ignored because source.local_dirs is set`.
- An entry that repeats another after normalisation → `documentation folder '<x>' is listed more than once`.
- An entry that doesn't exist (only when `local_dirs` is in use) → `documentation folder '<x>' does not exist; skipped`.

## DocRootSet (new, `Spectra.Core.Source`)

Built once per command from `(repoRoot, SourceConfig)`.

| Member | Meaning |
|--------|---------|
| `Roots` | Ordered `DocRoot` list after normalisation and de-duplication (first occurrence wins). Never empty: falls back to `local_dir` / `docs/`. |
| `Primary` | `Roots[0]`. The legacy `_index.md` location and `init`'s folder. |
| `UsesList` | true when the roots came from a non-empty `local_dirs`. Gates the multi-root-only warnings (single-root parity). |
| `Missing` | Roots whose folder doesn't exist. |
| `Notes` | Duplicate-entry and ignored-`local_dir` notes. |
| `ContainingRoot(fullPath)` | The most specific root whose folder contains the path, or null. |
| `FullPaths` | `Roots.Select(r => r.FullPath)`, the input to `SourceRefResolver`. |

## DocRoot

| Field | Meaning |
|-------|---------|
| `Configured` | The entry as written (for messages and `spectra config`). |
| `RelativePrefix` | Repo-relative, `/`-separated, with a trailing `/`; empty for the repo root. Today's `NormalizeLocalDirPrefix` output. |
| `FullPath` | Absolute path. |
| `Leaf` | Last path segment sanitised to `DocSuiteEntry.IdRegex`; null for the repo root. The clash prefix. |
| `Exists` | Whether the folder exists. |
| `Order` | Position in `Roots`, used for bare-ref precedence. |

## Suite resolution (changed: `SuiteResolver`)

Input per document: `RelativePath`, `FrontmatterSuite` (unchanged) and the containing `DocRoot` (new; from `DocRootSet.ContainingRoot`).
Input once, both from the previous index and both read even with `--force` (empty when there is no index):

- `previousAssignment`: document path → suite ID, from the previous per-suite index files (incremental indexing already
  reads them). This decides who held a suite name and which notes are new.
- `previousPrefixOf`: suite ID → `PrefixOf`, from the previous manifest's `DocSuiteEntry` list.

The manifest's `DocSuiteEntry.Path` is **not** used to decide ownership. It is the directory of the suite's first document in
path order (`DerivePath`), which can be a document pinned in from another folder, so it doesn't reliably say which folder
held the name.

```text
pinned          = frontmatter suite (valid) ?? group_overrides[path]
default         = first segment beneath containing root, or "_root"
roots(name)     = { containing roots producing default == name }
hadIn(r, id)    = some document in r that is NOT pinned in this run had previousAssignment == id
pick(set)       = roots with a Leaf before the leafless root (it can only have joined by merging), then lowest Order
held(name)      = pick({ r ∈ roots(name) : hadIn(r, name) }), or null if empty      // keeps the plain name
sticky(r, name) = r != held(name) && r.Leaf != null
                  && previousPrefixOf[$"{r.Leaf}-{name}"] == name    // that suite was created by the prefix rule
                  && hadIn(r, $"{r.Leaf}-{name}")                    // ...and this root had documents in it
contenders(name)= roots(name) minus every r with sticky(r, name)
owner(name)     = held(name) ?? the root in contenders(name) with the lowest Order
final           = pinned
                  ?? (default == "_root"           ? "_root"
                      : sticky(root, default)      ? $"{root.Leaf}-{default}"
                      : root == owner(default)     ? default
                      : root.Leaf != null          ? $"{root.Leaf}-{default}"
                      : default)                   // leafless non-owner merges into the owner's suite
```

Pinned documents never count towards holding a name: pinning `api/overview.md` into `auth` doesn't make `api/` the holder,
and doesn't stop `docs/` from being it.

Two consequences: a suite ID that is in the old index and still has documents from the same root keeps that ID, whether
it is plain or prefixed. And the plain name goes to a new holder only when nobody held it before: on a first index (lowest
`Order`), or for a folder that had no suite for that name in the old index.

**Single-root parity**: with one root, `held` or "lowest Order" always picks that root, and `sticky` is always false because
no entry in a single-root index ever has `PrefixOf` (the field is written only by the prefix rule, which needs two roots).
A real folder whose name happens to look prefixed (`docs/docs-auth/`) has no marker, so creating `docs/auth/` later still
gives `auth`, as today. A workspace that went from two roots back to one keeps its marked prefixed suites, which is the
kept-prefix rule working as intended (spec US4 scenario 8).

Worked cases (`docs/` and `product/specs/` both have `auth/`):

| Old index | Change | Result |
|-----------|--------|--------|
| none | first index, `docs/` listed first | `docs/` → `auth`, `product/specs/` → `specs-auth` (marked `prefix_of: auth`) |
| `auth` ← `docs/auth` | add `product/specs/` (listed first or second) | `auth` stays on `docs/`; `product/specs/` → `specs-auth` (marked) |
| `auth` ← `docs/auth`, `specs-auth` ← `product/specs/auth` (marked) | remove `docs/`, or delete `docs/auth/` | `specs-auth` keeps its name; `auth` has no documents and its group file is pruned |
| as above | then add a third root `team/` with `auth/` | `team/` → `auth` (nobody holds it; `specs-auth` is sticky, so `team/` is the only contender) |
| single root `docs/` with `docs-auth` ← `docs/docs-auth` (no marker) | create `docs/auth/` | `docs/auth/` → `auth`, unchanged from today |
| `auth` ← `docs/auth/*` plus `api/overview.md` pinned to `auth` | add `team/` with `auth/`, listed first | `docs/` still holds `auth` (the pinned document doesn't count); `team/` → `team-auth` |

## DocSuiteEntry (changed: one optional field)

| Field | JSON | Meaning |
|-------|------|---------|
| `PrefixOf` | `prefix_of`, optional | The plain name this suite's ID was derived from by the prefix rule (`specs-auth` → `auth`). Set when at least one of the suite's documents got its ID from the prefix branch of `final` (including kept prefixes and a prefixed name that merges with a pinned one). Null otherwise. |

The manifest writer already uses `JsonIgnoreCondition.WhenWritingNull` (`IndexWriter`), so the field is absent from every
entry that isn't prefixed. A single-root index never contains it and stays byte-identical. The manifest reader ignores it
when absent, so older indexes load unchanged.

## Notes

`ResolutionResult` gains `Notes`. A note describes a change, so it is printed in the run where the change happens, not on
every run:

| Note | Printed when |
|------|--------------|
| Prefixed suite (`suite 'auth' also found in product/specs/; its documents are in suite specs-auth (auth stays with docs/)`) | at least one document of the prefixed suite is new to the index or had a different suite in `previousAssignment` |
| Cross-root merge (a prefixed name equal to another suite, or a leafless `.` root merging into the owner's suite) | at least one merged document is new or had a different suite. Merges inside one root (frontmatter `auth` plus folder `auth/`) never get a note: that is today's behaviour |
| Kept prefix (`suite specs-auth keeps its name; 'auth' no longer has documents. Pin with group_overrides to rename it`) | a prefixed suite `<leaf>-<name>` is sticky in this run, the old index had the plain suite `<name>`, and this run leaves `<name>` with no documents. The next run has no `<name>` entry, so the note doesn't repeat. Deleting a folder with no prefixed counterpart prints nothing new |

Grouping by `final` is unchanged, so merges need no extra structure.

## Source-ref resolution (changed: `SourceRefResolver`)

- Constructor: `(string repoRoot, IReadOnlyList<string> sourceDirs)`; at least one dir.
- Allowed roots: repo root ∪ every source dir.
- `RefLocation(FullPath, Kind, SourceDir?)`: `SourceDir` is set for `SourceDirRelative` (one location per root that yields a distinct path).
- Order: fully qualified, then repo-relative, then each root in configured order. A repo-relative hit wins without a note.
- `SourceRefResolution` gains `Ambiguities: IReadOnlyList<SourceRefAmbiguity(Ref, ChosenFullPath, Candidates)>`, recorded only when
  the repo-relative candidate doesn't exist and two or more roots contain the file.
- `IsUnderSourceDir(path)` / `SourceDir` → `ContainingSourceDir(path)` (most specific root, or null).

## State transitions

None. Roots are configuration read fresh by every command (constitution III). The criteria and baseline file formats don't
change. The index manifest gains one optional field, `prefix_of`, written only for prefixed suites (see DocSuiteEntry);
the rest of the index format is unchanged.

# Implementation Plan: Multiple documentation folders

**Branch**: `106-multiple-doc-folders` | **Date**: 2026-12-17 | **Spec**: [spec.md](spec.md)
**Input**: Feature specification from `specs/106-multiple-doc-folders/spec.md`

## Summary

Let a workspace name several documentation folders with an optional `source.local_dirs` list, keeping `local_dir` unchanged for
everyone else. A new Core type, `DocRootSet`, resolves the ordered, normalised roots once (list wins over the single key). Every
place that read `LocalDir` (fourteen sites: discovery, suite resolution, source-ref resolution and its loaders, baseline,
rename detection, topology, legacy update, init, index migration, config display, and the dashboard, which hard-coded
`docs`) asks it instead. On a suite clash across roots, the folder that owns the name in the existing index keeps it (the first listed root when
none does); only the other folders' suites become `<root leaf>-<suite>`, and still-equal names merge. Existing suites are never
renamed, prefixed ones included: a prefixed suite keeps its name even after the plain name's folder goes away.
Single-root workspaces must stay byte-identical. Three `spectra config *-doc-dir` commands mirror the automation-dir ones.

## Technical Context

**Language/Version**: C# 12, .NET 8+
**Primary Dependencies**: System.CommandLine, Spectre.Console, System.Text.Json, YamlDotNet (no new dependency)
**Storage**: Files only: `spectra.config.json`, `docs/_index/`, `docs/criteria/`, `_source-baseline.json`. Formats unchanged except one optional manifest field, `prefix_of`, written only for prefixed suites
**Testing**: xUnit: `Spectra.Core.Tests` (DocRootSet, SourceRefResolver), `Spectra.CLI.Tests` (discovery, SuiteResolver, commands), `Spectra.Integration.Tests` (end-to-end multi-root and single-root parity)
**Target Platform**: Windows, macOS, Linux CLI (path comparison: ordinal on Linux, ignore-case elsewhere)
**Project Type**: CLI + shared library
**Performance Goals**: Each document read and checksummed exactly once however many roots reach it (SC-005), so N documents across several roots cost the same per-document work as N in one root
**Constraints**: Byte-identical outputs without `local_dirs` (FR-023); JSON stdout stays only the JSON document; `TreatWarningsAsErrors`
**Scale/Scope**: About 14 call sites, 3 new commands, docs and skill text; one optional manifest field (`prefix_of`), absent from single-root indexes

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

| Principle | Check | Result |
|-----------|-------|--------|
| I. GitHub as source of truth | Docs still live in the repo; config in `spectra.config.json`; the index stays committed | ✅ |
| II. Deterministic execution | Not touched. Index order is still path-sorted and independent of root order; bare-ref precedence is the configured order (deterministic) | ✅ |
| III. Orchestrator-agnostic | Every command re-derives roots from config; new warnings go to JSON `warnings` or stderr, never mixed into JSON stdout | ✅ |
| IV. CLI-first | Roots are managed by `config add-doc-dir / remove-doc-dir / list-doc-dirs`; no agent writes config | ✅ (new commands justified below) |
| V. Simplicity | One new type (`DocRootSet`), justified by 14 call sites; no shim keeping the old single-string resolver API, callers change directly; no new dependency | ✅ |
| Quality gates | `spectra validate` unaffected | ✅ |

**New CLI commands (Code Review Requirements)**: three `config` subcommands. Justification: hand-editing a list key is
error-prone, and the existing `*-automation-dir` trio sets the pattern users already know (spec User Story 3).

*Post-design re-check*: the design adds no new file and no new dependency. The only persistent addition is the optional
`prefix_of` field on prefixed suite entries, which keeps prefixed suite IDs stable (spec clarification 3) and is never
written for single-root workspaces. ✅

## Project Structure

### Documentation (this feature)

```text
specs/106-multiple-doc-folders/
├── spec.md
├── plan.md              # this file
├── research.md          # R1–R10: call-site map and decisions
├── data-model.md        # config keys, DocRootSet, suite rule, resolver changes
├── quickstart.md        # manual end-to-end check
├── contracts/cli.md     # config shape, new commands, changed output
├── checklists/requirements.md
└── tasks.md             # /speckit.tasks
```

### Source Code (repository root)

```text
src/Spectra.Core/
  Models/Config/SourceConfig.cs        # + LocalDirs
  Models/Index/DocSuiteEntry.cs        # + PrefixOf (`prefix_of`, optional)
  Config/ConfigLoader.cs               # + ignored-local_dir warning (raw JSON)
  Source/DocRootSet.cs                 # NEW: roots, Primary, Missing, ContainingRoot, Leaf
  Coverage/SourceRefResolver.cs        # list of roots, ambiguities, ContainingSourceDir
src/Spectra.CLI/
  Source/SourceDiscovery.cs            # walk every root once; skip SPECTRA outputs under a root
  Source/SuiteResolver.cs              # containing root + clash/prefix/merge + Notes
  Source/DocumentIndexService.cs       # surface notes; legacy path from Primary; previous-manifest suite owners (also with --force)
  Source/SourceRefDocumentLoader.cs, Source/CriticSourceLoader.cs   # roots list
  Index/LegacyIndexMigrator.cs         # Primary root
  Baseline/BaselineContext.cs, Baseline/RenameResolver.cs           # roots; rewrite against containing root
  Commands/Docs/DocsTopologyHandler.cs, Commands/Docs/DocsIndexHandler.cs
  Commands/Generate/CompileCriticPromptCommand.cs, CompileRepairPromptCommand.cs, CompileRepairBatchCommand.cs
  Commands/Update/UpdateHandler.cs
  Commands/Init/InitHandler.cs
  Commands/Config/ConfigCommand.cs, ConfigHandler.cs                # display + 3 commands
  Dashboard/DataCollector.cs           # roots instead of hard-coded docs
  Skills/Content/**                    # wording about the docs folder
docs/configuration.md, docs/cli-reference.md, docs/document-index.md, CHANGELOG.md, CLAUDE.md
tests/
  Spectra.Core.Tests/                  # DocRootSet, SourceRefResolver multi-root, ConfigLoader warning
  Spectra.CLI.Tests/                   # SourceDiscovery, SuiteResolver, config commands, loaders, RenameResolver
  Spectra.Integration.Tests/           # multi-root index → critic → baseline → relink; single-root byte parity
```

**Structure Decision**: Existing two-library layout. `DocRootSet` goes in `Spectra.Core` because `SourceRefResolver` (Core) and
the CLI both need it.

## Implementation phases

1. **Foundation**: `SourceConfig.LocalDirs`, `DocRootSet`, the ConfigLoader warning, and single-root parity tests captured
   **before** any behaviour change (golden index, criteria and baseline from the existing fixtures).
2. **US1, discovery and suites**: `SourceDiscovery` over roots; `SuiteResolver` containing root plus the clash rule; index notes.
3. **US2, refs**: `SourceRefResolver` list and ambiguities; loaders, baseline, rename, topology, legacy update, critic/repair commands.
4. **US3, config UX**: `spectra config` display and the three commands.
5. **US4, reporting**: missing and duplicate roots (multi-root only), ambiguity surfacing.
6. **Polish**: init, dashboard, docs and skills, CHANGELOG/CLAUDE.md, quickstart run.

## Risks

| Risk | Mitigation |
|------|------------|
| A single-root output changes by accident (ordering, warnings, path forms) | Golden-output tests written first (phase 1), run against every fixture |
| A suite ID flips between runs, which would break `--suite` / `--doc-suite` references | Owner and kept prefixes taken from the previous index: which suite each unpinned document was in, plus the `prefix_of` marker (also with `--force`); `prefix_of` marks prefixed suites so a folder named like `docs-auth` is never mistaken for one; tests for add, reorder, `--force`, the owner disappearing, pinned documents and the single-root look-alike |
| `SourceRefResolver` signature change touches many tests | Mechanical update: wrap the single dir in a one-element list |
| Moving output-folder filtering into discovery changes what `DocumentMapBuilder` / `SourceDocumentLoader` see | Both already filter generated index files (`GeneratedIndexMatcher`); verify with the golden tests |

## Complexity Tracking

No constitution violations.

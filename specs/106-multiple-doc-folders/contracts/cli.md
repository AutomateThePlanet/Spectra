# CLI contract: Multiple documentation folders (Spec 106)

## Configuration

```json
{
  "source": {
    "mode": "local",
    "local_dirs": ["docs/", "product/specs/"],
    "include_patterns": ["**/*.md"],
    "exclude_patterns": ["**/CHANGELOG.md"]
  }
}
```

`local_dir` alone (the init template) keeps meaning exactly what it means today.

## New commands

### `spectra config add-doc-dir <path>`

| Case | Effect | Exit |
|------|--------|------|
| no `local_dirs`, path ≠ current root | writes `local_dirs: [<local_dir or "docs/">, <path>]` | 0 |
| `local_dirs` present, path new | appends `<path>` | 0 |
| path already a root (after normalisation) | message `'<path>' is already a documentation folder`; no write | 0 |
| path doesn't exist | adds it and warns that it doesn't exist yet | 0 |
| no `spectra.config.json` | `No spectra.config.json found. Run 'spectra init' first.` | 1 |

### `spectra config remove-doc-dir <path>`

| Case | Effect | Exit |
|------|--------|------|
| path is one of ≥2 roots | removes it from `local_dirs` | 0 |
| path is one of ≥2 roots and equals `local_dir` (after normalisation) | removes it, and sets `local_dir` to the new first entry (the only other key ever touched) | 0 |
| path is the only root | refused: `cannot remove the last documentation folder` | 1 |
| path not a root | warning `'<path>' is not a documentation folder` | 0 |

### `spectra config list-doc-dirs`

Human: one line per root in order, `✓`/`✗` for exists. JSON (`--output-format json`):

```json
{ "doc_dirs": [ { "path": "docs/", "exists": true }, { "path": "product/specs/", "exists": false } ], "source": "local_dirs" }
```

`source` is `local_dirs` or `local_dir`, saying which key produced the list.

## Changed output

| Command | Change |
|---------|--------|
| `spectra config` (show all, human only; `--raw` still echoes the file) | With `local_dirs` in use, the "Directory" line becomes one line per root, marking missing ones. Without it, the line is unchanged. The JSON list is `list-doc-dirs`. |
| `spectra docs index`, `spectra init` | Warnings gain clash notes (e.g. `suite 'auth' also found in product/specs/; its documents are in suite specs-auth (auth stays with docs/)`), cross-root merge notes and kept-prefix notes, each only in the run where it first applies, plus missing-root and duplicate-root notes (multi-root only, every run). JSON: in the existing `warnings` array. |
| Doc index manifest (`docs/_index/`) | A prefixed suite entry gains `"prefix_of": "<plain name>"`. No other entry gets the field, so single-root manifests are unchanged. |
| Commands that resolve `source_refs` (`compile-critic-prompt`, `compile-repair-prompt`, `compile-repair-batch`, `update-triage`, `source-baseline`, `relink-sources`, `docs topology`, `ai update`) | Ambiguous bare-ref notes: `source ref '<ref>' matches <n> documentation folders; using <chosen> (also: <others>)`. They go in JSON `warnings` where the command has one, otherwise stderr. |

## Exit codes

Unchanged. No condition in this feature turns a success into a failure, apart from `remove-doc-dir` refusing to remove the last root.

## Single-root guarantee

For a workspace without `local_dirs`, every command's stdout, JSON and written files are byte-identical to 2.9.0.

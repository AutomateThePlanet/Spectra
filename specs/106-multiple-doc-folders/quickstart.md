# Quickstart: Multiple documentation folders (Spec 106)

A manual check of the finished feature, in a scratch workspace.

```powershell
mkdir mdf-demo; cd mdf-demo; git init
dotnet run --project C:\Repos\ATP\Spectra\src\Spectra.CLI -- init --skip-skills
mkdir docs\auth, product\specs\auth, product\specs\billing
Set-Content docs\auth\login.md "# Login`n## Sign in`nUsers sign in with email."
Set-Content product\specs\auth\sso.md "# SSO`n## Okta`nSSO via Okta."
Set-Content product\specs\billing\invoices.md "# Invoices`n## Refunds`nRefunds within 30 days."
git add -A; git commit -m "init"   # step 8 needs tracked files and history for git mv and relink-sources
```

1. **Single root unchanged.** Run `spectra docs index` and keep a copy of `docs/_index/`. It must match a 2.9.0 build's output byte for byte.
2. **Add a folder.** Run `spectra config add-doc-dir product/specs/`. `spectra config list-doc-dirs` should show `docs/` and `product/specs/`.
3. **Index both.** Run `spectra docs index`. Expect a note that `auth` is also found in `product/specs/` and its documents are in
   `specs-auth`. `spectra docs list-suites` should show `auth` (still `docs/auth/`, unchanged from step 1), `specs-auth` and `billing`.
   The manifest entry for `specs-auth` has `"prefix_of": "auth"`; no other entry has the field. Running `spectra docs index`
   again prints no clash note.
4. **Existing suite keeps its name.** Run `spectra docs index --force`, then reorder `local_dirs` so `product/specs/` comes first
   and re-index. `auth` still belongs to `docs/auth/` and `specs-auth` to `product/specs/auth/` both times.
5. **Pin a name.** Add `"group_overrides": { "product/specs/auth/sso.md": "auth" }` and re-index. `sso.md` joins suite `auth`
   (pinned names are used as written), and `specs-auth` disappears because it has no documents left.
6. **Refs.** Write a test in `test-cases/billing/` citing `product/specs/billing/invoices.md#Refunds`. Then
   `spectra ai compile-critic-prompt --suite billing --test <id>` should include the Refunds section with no missing-doc warning.
7. **Bare ref ambiguity.** Copy `product/specs/billing/invoices.md` to `docs/billing/invoices.md` and cite the root-relative ref
   `billing/invoices.md`. The critic prompt resolves it to the copy in whichever root is listed first, and warns that the other
   root also has it.
8. **Baseline and rename.** `spectra ai source-baseline --init --suite billing`, then `git mv` the invoices doc to
   `product/specs/billing/invoicing.md` and commit. `spectra ai relink-sources --suite billing` proposes the new path.
9. **Missing folder.** `spectra config add-doc-dir nope/`, then `spectra docs index` warns once that `nope/` doesn't exist and exits 0.
   It also notes that `docs/billing/` (the copy from step 7) is in suite `docs-billing`, because `billing` already belongs to
   `product/specs/`.
10. **Last folder.** Remove roots until one is left. Removing `docs/` also moves `local_dir` to the new first folder, so no
    "ignored `local_dir`" warning appears afterwards. `spectra config remove-doc-dir <last>` should exit 1.

# TODO

## Implementation plan: `--clean` / `--optimize`
Spec: `docs/superpowers/specs/2026-06-13-path-edit-commands-design.md`

- [x] Split `Program.cs` into `Program.cs`, `PathInspector.cs`, `PathTransformer.cs`, `PathStore.cs`, `Renderer.cs`.
- [x] `PathStore`: read User/Machine PATH, write User PATH, timestamped backups.
- [x] `PathTransformer.Clean`: drop empty/invalid/missing/duplicate (seed Machine entries as seen).
- [x] `PathTransformer.Optimize`: clean, then system-dirs-first + group-by-root stable sort.
- [x] Arg parsing: `--clean`, `--optimize`, `--apply`, `--help`; unknown flag → usage, exit 2.
- [x] `Renderer`: diff-style dry-run view + resulting PATH string.
- [x] `--apply`: backup, write User PATH, print restore + "restart shells" note.
- [x] Scope indication in list view (`[system]`/`[user]`/`[both]`/`[session]`).
- [x] Expand `%VAR%` references during normalization (fixes `%USERPROFILE%\...`).
- [x] Verify against crafted PATH and real env (dry-run only).

## Deferred (post-v1)
- [ ] **Preserve unexpanded registry values on apply.** v1 reads/writes the User
  PATH via `Environment.GetEnvironmentVariable/SetEnvironmentVariable(..., User)`,
  which expands `%VAR%` references and rewrites the value as plain `REG_SZ`. A
  later version should read/write the raw `REG_EXPAND_SZ` value from
  `HKCU\Environment` directly to keep `%VAR%` indirection intact. (Confirmed real:
  the live User PATH is `REG_EXPAND_SZ` and contains `%USERPROFILE%` references.)
- [ ] Optional `--machine` target (requires elevation) for cleaning the system PATH.

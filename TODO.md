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

## Done
- [x] **`--machine` / `--user` targets.** Spec:
  `docs/superpowers/specs/2026-06-13-machine-path-support-design.md`. Machine apply
  requires elevation (refuses with retry instructions); previews work unelevated.
- [x] **Lossless apply.** Reads the raw registry value (`DoNotExpandEnvironmentNames`)
  and writes back as `REG_EXPAND_SZ`, preserving `%VAR%` references and value type
  for both User and Machine. (Closes the prior v1 `REG_SZ` caveat.)
- [x] `--remove <path>` and interactive `--prune` (Spectre.Console). Spec:
  `docs/superpowers/specs/2026-06-13-remove-prune-design.md`.

## Notes
- [x] End-to-end `--apply` verified against a throwaway HKCU key via the
  `LISTPATH_TEST_HKCU_SUBKEY` test seam: writes `REG_EXPAND_SZ`, preserves `%VAR%`,
  removes dup/missing/empty, backs up the raw previous value, and leaves the real
  PATH untouched.

- [x] Broadcast `WM_SETTINGCHANGE` after apply so newly-launched processes pick up
  the change without a reboot. (PathStore.BroadcastEnvironmentChange.)
- [x] Scope tagging by occurrence count, not set membership: surplus (shell-
  injected) duplicates now tag `[session]` instead of being mislabeled
  `[system]`/`[user]`. (PathStore.TagScopes.)

## Roadmap
- [ ] Automated test project (xUnit) around the pure transforms.
- [ ] Preference to keep `%VAR%` vs literal form when both exist as duplicates.

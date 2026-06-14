# listpath — `--remove` and `--prune` (surgical pruning)

**Date:** 2026-06-13
**Type:** Feature addition. Adds the project's first NuGet dependency
(Spectre.Console), scoped to the interactive picker only.

## Purpose
Remove specific PATH entries that `--clean`/`--optimize` won't touch (valid,
non-duplicate entries you simply don't want — e.g. redundant 32-bit tools). Two
front-ends over one core: a scriptable `--remove`, and an interactive `--prune`.

## CLI surface
- `listpath --remove <path>` — repeatable; remove the named entries (dry-run).
- `listpath --remove <path> ... --apply` — persist.
- `listpath --prune` — interactive checkbox picker, then confirm + apply.
- Combine with `--user` (default) or `--machine` to choose the target.
- `--clean` / `--optimize` / `--remove` / `--prune` are mutually exclusive
  (extends the existing one-command rule; conflict → exit 2).

## `--remove <path>` (scriptable)
- Matches against the **target** PATH (User default, or Machine) by **normalized
  key**: case-, trailing-slash-, and `%VAR%`-insensitive (reuses
  `PathInspector.TryNormalize`). So a path copied from the list view or
  `docs/path-pruning-candidates.md` matches regardless of form.
- Removes **all** occurrences of each matched key in the target.
- Surgical: removes only the named entries; leaves order, `%VAR%`, and any
  existing duplicates untouched (unlike `--clean`).
- Each `--remove` value that matches nothing in the target prints a warning and is
  skipped; matched ones still proceed:
  `not in User PATH (it may be system- or session-scoped): <path>`.
  If nothing matched at all → "nothing to do", exit 0.
- Dry-run by default (shows the diff + resulting PATH string); `--apply` persists.

## `--prune` (interactive)
- Uses Spectre.Console `MultiSelectionPrompt<T>`: arrow keys to move, space to
  toggle, enter to confirm. Items are the **target's own entries only** (User or
  Machine) — never the merged process list — so you can only select things that
  are actually removable.
- Each item shows index, the raw entry text, and its status (e.g. `missing`,
  `duplicate`) for context.
- After selection, show the standard diff preview, then a Spectre
  `ConfirmationPrompt`: "Apply removing N entries to <target>?" Default No.
- On confirm → apply (backup, lossless write, elevation check, broadcast).
- Requires an interactive console. If stdin is redirected / not interactive, error
  and point to `--remove` (exit 2). Spectre's `AnsiConsole.Profile.Capabilities`
  / `Console.IsInputRedirected` gates this before prompting.

## Shared behavior (same as clean/optimize)
- Reads the **raw** target registry value; keeps `%VAR%`; writes back
  `REG_EXPAND_SZ`; backs up to `%USERPROFILE%\.listpath-backups\`; broadcasts
  `WM_SETTINGCHANGE`.
- `--machine` apply requires elevation; refuses with retry instructions (exit 3)
  when not elevated. Previews work unelevated.

## Structure
- `listpath.csproj` — add `<PackageReference Include="Spectre.Console" />`.
- `PathTransformer.Remove(entries, keysToRemove)` → `TransformResult` — pure,
  mirrors `Clean`; keeps entries whose normalized key is not in the set.
- `Program` — parse `--remove` (collect values) and `--prune`; the `--prune`
  interactive loop lives here (Spectre prompts), normalizing selections to keys
  then calling `Remove`. `--remove` flow mirrors the existing transform dispatch.
- `Renderer` — unchanged for list/diff. Spectre is used only inside the `--prune`
  interactive flow (kept out of the pure/rendering code paths).

## Testing
- `PathTransformer.Remove` is pure → crafted-input checks (remove by key, multiple
  keys, no-match, multiple occurrences).
- `--remove` end-to-end via the `LISTPATH_TEST_HKCU_SUBKEY` throwaway-key seam
  (same as apply verification). `--prune` interactive flow verified manually;
  the non-interactive guard is checked by piping input.

## Out of scope (future)
- Arrow-key-only is v1; richer TUI (filtering, grouping by scope) later.
- Full Spectre adoption for list/diff rendering (kept manual for now).
- Selecting by list index number (rejected: indices shift between runs/shells).

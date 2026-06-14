# listpath — `--clean` and `--optimize` commands

**Date:** 2026-06-13
**Type:** Feature addition to the existing .NET 11 console app. File split.

## Purpose
Add commands that modify the PATH: `--clean` removes junk, `--optimize`
reorders by best practices. Both are dry-run by default and only persist with
an explicit `--apply`.

## The merged-PATH trap (key constraint)
List mode reads the **process** PATH = Machine PATH + User PATH merged.
`--apply` may only write the **User** PATH (Machine requires admin). Therefore
`--clean`/`--optimize` operate on the **User** PATH only, while seeding the
Machine PATH entries as "already seen" so a User entry that duplicates a Machine
directory is still removed.

## Scope indication (list view)
Each entry in the default list shows a colored scope tag:
- `[system]` magenta — backed by the Machine PATH
- `[user]` cyan — backed by the User PATH
- `[both]` blue — backed by both
- `[session]` gray — injected into the live process (no backing registry entry,
  or a surplus occurrence beyond what the registry holds)

Tags are computed by **occurrence counting**, not set membership: the Machine and
User PATHs each supply a fixed count per normalized key; entries are walked in
order and each registry-backed occurrence is consumed. A surplus occurrence (more
than the registry supplies) is tagged `[session]`. This correctly handles a path
that the registry holds once but the shell injects again at startup (e.g. pwsh
prepending `$PSHOME` over the Machine entry): the first occurrence is `[system]`,
the extra one is `[session]` and is the one flagged as a duplicate.

A legend is printed above the summary.

## Environment-variable expansion
Normalization expands `%VAR%` references (via `Environment.ExpandEnvironmentVariables`)
before resolving, because `Path.GetFullPath` does not. This keeps existence and
duplicate checks correct for entries like `%USERPROFILE%\go\bin`. The original
raw text (with `%VAR%`) is preserved for display and in the resulting PATH string.

## CLI surface
- `listpath` — unchanged: analyze + colored list of the merged process PATH.
- `listpath --clean` — preview a cleaned User PATH.
- `listpath --optimize` — preview a cleaned + reordered User PATH.
- `--apply` — combined with clean/optimize, persist the result to User PATH.
- `listpath --help` — usage, including the `%VAR%` expansion caveat.

Unknown flags → error + usage, exit 2.

## `--clean`
Operating on User PATH entries, remove in one pass:
- empty / blank segments
- entries with invalid path characters
- entries whose folder is missing (not a directory)
- duplicates (keep first occurrence; smart-normalized: full-path, case- and
  trailing-slash-insensitive). Machine entries are pre-seeded as seen.

## `--optimize`
Everything `--clean` does, then reorder survivors:
1. **System dirs first** — entries matching known system roots
   (`%SystemRoot%\System32`, `%SystemRoot%`, `%SystemRoot%\System32\WindowsPowerShell\v1.0`,
   `%SystemRoot%\System32\Wbem`) float to the top in that canonical order.
2. **Group related tools** — each remaining entry gets a group key derived from
   its recognizable root (e.g. `…\Python314\*`→"Python", `…\CUDA\*`→"CUDA",
   `…\Microsoft Visual Studio\*`→"Visual Studio"; fallback = first path segment
   under the drive or the Program Files child). Stable-sort so groups cluster
   while preserving each group's first-appearance order. Deterministic.

## Output (dry-run)
Diff-style preview:
- kept entries plain (green ✅)
- removed entries red with reason (`-- removed: missing | duplicate of #n | empty | invalid`)
- for optimize, list the resulting order
- summary line of counts
- the literal resulting PATH string
- footer: `Run with --apply to write this to your User PATH.`

## `--apply`
1. Save current User PATH to `%USERPROFILE%\.listpath-backups\User-PATH-YYYYMMDD-HHMMSS.txt`.
2. Print exact restore instructions referencing that file.
3. `Environment.SetEnvironmentVariable("PATH", newValue, EnvironmentVariableTarget.User)`.
4. Print note: open shells won't see the change until restarted.

**v1 caveat:** reading via `Environment.GetEnvironmentVariable(..., User)` returns
the *expanded* value, so writing back expands any `%VAR%` references stored in the
registry. Acceptable for v1; tracked in TODO.md for a later REG_EXPAND_SZ-preserving
read/write.

## Structure (file split)
- `Program.cs` — arg parsing → command dispatch.
- `PathInspector.cs` — existing `Analyze` (unchanged) + `EntryStatus`/`PathEntry`.
- `PathTransformer.cs` — pure `Clean` / `Optimize` (entries + seen-keys in,
  entries out; no I/O).
- `PathStore.cs` — read User/Machine PATH, write User PATH, write backup.
- `Renderer.cs` — list view + diff view + colors.

## Testing
`PathTransformer` is pure and driven by crafted entry lists. Manual verification
against a crafted PATH and the real environment (dry-run only).

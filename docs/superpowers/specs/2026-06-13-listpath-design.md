# listpath — Smart PATH Inspector

**Date:** 2026-06-13
**Type:** .NET 11 console app (C#), single `Program.cs`. No test project.

## Purpose
List the components of the current process `PATH`, highlighting problems so the
user can spot a broken or messy PATH at a glance.

## Behavior
- Read `PATH` from the current process environment.
- Split on `;`, preserving order.
- For each entry, compute a status and print it with a color + emoji marker.
- Print a summary footer with counts.

## Per-entry status (priority order)
| Condition | Color | Marker |
|---|---|---|
| Empty/blank segment | red | 🚫 `(empty entry)` |
| Contains invalid path characters | red | ⛔ |
| Folder does not exist | red | ❌ |
| Exists but is a file, not a directory | red | 📄 |
| Duplicate of an earlier entry | yellow | ⚠️ |
| OK | green | ✅ |

Duplicate and an error marker are not mutually exclusive — an entry can show
both (e.g. a missing folder that also duplicates an earlier one).

## Duplicate detection
Smart normalization: resolve to full path, compare case-insensitively, ignore
trailing slashes. First occurrence prints normally; later occurrences get the
yellow ⚠️ duplicate flag referencing the first occurrence's index.

## Structure
- `PathEntry` — index, raw text, normalized key, status flags.
- `Analyze(rawPath)` → `List<PathEntry>` — pure, no console I/O.
- `Render(entries)` — color/emoji output.
- Colors auto-disabled when output is redirected or `NO_COLOR` is set.

## Output example
```
 1. ✅ C:\Windows\System32
 2. ❌ C:\Tools\gone           (missing)
 3. ⚠️  c:\windows\system32\    (duplicate of #1)

Summary: 3 entries — 1 ok, 1 missing, 1 duplicate
```

# PATH pruning candidates

A reminder of which `PATH` entries to consider removing, captured 2026-06-13.
"(x86)" alone is **not** a reason to remove — what matters is whether the tool is
used and whether a 64-bit copy already shadows it. Removing from `PATH` ≠
uninstalling; the files stay, the tool just stops auto-resolving.

Verified with `Get-Command <tool> -All`: `go` and `pwsh` both resolve to their
64-bit copies first, so the x86 ones are dead weight.

| x86 entry | Scope | Verdict |
|---|---|---|
| `…(x86)\Go\bin` | `[system]` | **Redundant** — shadowed by 64-bit Go. Drop (and consider uninstalling 32-bit Go). |
| `…(x86)\PowerShell\7` | `[system]` | **Redundant** — 64-bit pwsh wins; 32-bit pwsh is niche (32-bit module/COM). Drop unless knowingly needed. |
| `…(x86)\dotnet-core-uninstall` | `[system]` | **Low value** — occasional maintenance tool; run by full path when needed. |
| `…(x86)\NVIDIA…\PhysX\Common` | `[system]` | **0 executables** — DLL folder for games, adds no commands. Harmless; remove only to tidy. |
| `…(x86)\Pulumi` | `[system]` | **Keep** if you use Pulumi (only copy). |
| `…(x86)\Nmap` | `[user]` | **Keep** if you use nmap (only copy). |
| `…(x86)\Midnight Commander` | `[user]` | **Keep** if you use mc (only copy). |
| `…(x86)\Windows Kits\10\Windows Performance Toolkit` | `[system]` | **Keep** if you do perf tracing (wpa/xperf); else low value. |
| `…(x86)\…BuildTools\…\MSBuild\…\Bin` | `[user]` | **Judgment** — outside a VS dev shell this *is* your `msbuild`. Keep if you call it directly; drop if you only use `dotnet build`. |
| `…(x86)\…\NETFX 4.8 Tools\x64` | `[session]` | **Can't remove via listpath** — injected by the VS dev shell, not in the registry PATH. |

## How to act on these
- `[user]` entries: edit without admin.
- `[system]` entries: need an **elevated** shell.
- `[session]` entries: not in the registry — change whatever launches the shell.
- `--optimize` will NOT remove these (they aren't duplicates or missing). This is a
  deliberate, selective prune — see the planned `--remove` feature
  (`docs/superpowers/specs/2026-06-13-remove-prune-design.md`).

## Top picks to drop
1. `C:\Program Files (x86)\Go\bin` — redundant.
2. `C:\Program Files (x86)\PowerShell\7` — redundant.
3. `C:\Program Files (x86)\dotnet-core-uninstall` — low value.

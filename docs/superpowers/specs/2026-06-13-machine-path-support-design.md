# listpath — `--machine` / `--user` targets and lossless apply

**Date:** 2026-06-13
**Type:** Feature addition to the existing .NET 11 console app.

## Purpose
Let `--clean` / `--optimize` operate on the **Machine** (system) PATH as well as
the User PATH, with an explicit `--user` flag for symmetry. Fold in lossless,
`%VAR%`-preserving apply for both targets (closes the prior v1 caveat).

## Target selection
- `--user` (default) — operate on the User PATH.
- `--machine` — operate on the Machine (system) PATH.
- `--user --machine` together → error (exit 2).

## Elevation
- Reading either PATH needs no admin; dry-run previews always work unelevated.
- Writing the Machine PATH requires admin. Detect via
  `WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(Administrator)`.
- `--machine --apply` without admin → refuse **before writing**, print the exact
  retry: re-run the same command in an elevated terminal, plus a copy-paste
  `Start-Process <exe> -Verb RunAs -ArgumentList ...` one-liner. No silent
  self-elevation.

## Duplicate baseline
- User clean seeds Machine keys as "already seen" (unchanged).
- Machine clean seeds **nothing** — dedup within Machine only. A Machine entry is
  never dropped merely because the User PATH also contains it.

## Lossless apply (`%VAR%` / REG_EXPAND_SZ preservation)
Replaces the previous expand-and-write-REG_SZ behavior for both targets.
- **Read raw**: registry value with `DoNotExpandEnvironmentNames`, so each entry's
  text keeps its `%VAR%` form.
  - User: `HKCU\Environment`, value `Path`.
  - Machine: `HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Environment`, value `Path`.
- **Normalize on expanded form** for existence/dedup (via
  `Environment.ExpandEnvironmentVariables`), but keep raw text for output and for
  the value written back.
- **Write raw**: `RegistryKey.SetValue(name, value, RegistryValueKind.ExpandString)`,
  preserving `%VAR%` references and the `REG_EXPAND_SZ` value type.
- After a Machine write, broadcast `WM_SETTINGCHANGE` is out of scope; rely on the
  existing "open shells won't see the change until restarted" note.

Note: list mode still reads the merged, already-expanded **process** PATH; only
transform/apply switch to the raw per-target registry values.

## Backups
Backup before any apply: `%USERPROFILE%\.listpath-backups\{User|Machine}-PATH-YYYYMMDD-HHMMSS.txt`
holding the raw previous value. Restore command printed; for Machine it notes the
restore must run elevated and writes back as `REG_EXPAND_SZ`.

## Structure (contained changes)
- `PathStore` — introduce a `PathTarget` (User/Machine) abstraction; raw-registry
  read/write per target; admin detection; target-named backups.
- `Program` — parse `--user` / `--machine`; pick target + seed set; pre-flight the
  elevation check for Machine apply.
- `Renderer` — parameterize the "User PATH" wording by target label; Machine
  restore note mentions elevation.
- `PathTransformer` — unchanged.

## Testing
- Pure transforms already covered by crafted inputs.
- Manual: `--machine --clean` / `--machine --optimize` dry-run against the real
  system PATH (read-only, unelevated). Verify the non-elevated `--machine --apply`
  refusal path. Round-trip raw-registry read/write verified against a temp value
  with restore, as before. Do not apply to the real Machine PATH during testing.

# --remove / --prune Pruning Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add surgical PATH pruning — a scriptable `listpath --remove <path>` and an interactive `listpath --prune` — sharing the existing lossless apply path.

**Architecture:** A new pure `PathTransformer.Remove` filters out a chosen set of entries. `Program` gains two dispatch paths: `--remove` (collect path values, normalize-match against the target, dry-run + `--apply`) and `--prune` (Spectre.Console `MultiSelectionPrompt` over the target's entries, then confirm + apply). Everything reuses `PathStore` (raw read, lossless `REG_EXPAND_SZ` write, backup, elevation, broadcast) and `Renderer.RenderDiff`.

**Tech Stack:** C# / .NET 11 (`net11.0-windows`), Spectre.Console (new dependency, used only by the `--prune` picker), Windows registry APIs.

**Spec:** `docs/superpowers/specs/2026-06-13-remove-prune-design.md`

**Verification note:** This project has no xUnit project (consistent with its history); behavior is verified by running the built exe against a throwaway `HKCU` key via the `LISTPATH_TEST_HKCU_SUBKEY` seam, which never touches the real PATH. The built exe is at
`E:\listpath\bin\x64\Debug\net11.0-windows\listpath.exe`. **Never** test `--apply` against the real `HKCU\Environment` value.

---

## File structure

| File | Change | Responsibility |
|------|--------|----------------|
| `listpath.csproj` | Modify | Add the Spectre.Console package reference. |
| `PathTransformer.cs` | Modify | Add the pure `Remove(entries, toRemove)`. |
| `Program.cs` | Modify | Parse `--remove`/`--prune`; add `RemoveCommand`, `PruneCommand`, shared `ApplyResult`; index-based arg loop; help text. |
| `Renderer.cs` | Modify | Add `RenderRemoveNotFound`; generalize `RenderNeedsElevation` to take a command line. |
| `README.md`, `TODO.md` | Modify | Document the commands. |

---

## Task 1: Add the Spectre.Console dependency

**Files:**
- Modify: `listpath.csproj`

- [ ] **Step 1: Add the package**

Run from `E:\listpath`:
```
dotnet add package Spectre.Console
```
Expected: the csproj gains `<PackageReference Include="Spectre.Console" Version="..." />` and restore succeeds.

- [ ] **Step 2: Build to confirm restore**

Run: `dotnet build -v q --nologo`
Expected: `Build succeeded.` with 0 errors.

- [ ] **Step 3: Commit**

```
git add listpath.csproj
git commit -m "Add Spectre.Console dependency (for the --prune picker)"
```

---

## Task 2: `PathTransformer.Remove` + scriptable `--remove` (dry-run)

**Files:**
- Modify: `PathTransformer.cs`
- Modify: `Program.cs`
- Modify: `Renderer.cs`

- [ ] **Step 1: Add the pure `Remove` transform**

In `PathTransformer.cs`, add this method to the `PathTransformer` class, right after `Clean`:

```csharp
    /// <summary>
    /// Surgical removal: keeps every entry except the specific instances in
    /// <paramref name="toRemove"/>. Order, %VAR% text, and any existing
    /// duplicates among the survivors are preserved.
    /// </summary>
    public static TransformResult Remove(IReadOnlyList<PathEntry> entries, IReadOnlySet<PathEntry> toRemove)
    {
        var kept = entries.Where(e => !toRemove.Contains(e)).ToList();
        var removed = entries.Where(e => toRemove.Contains(e)).ToList();
        return new TransformResult(kept, removed);
    }
```

- [ ] **Step 2: Add the "not found" warning to `Renderer`**

In `Renderer.cs`, add next to `RenderError`:

```csharp
    public static void RenderRemoveNotFound(string targetLabel, string path) =>
        WriteLine($"warning: not in {targetLabel} (it may be system- or session-scoped): {path}", ConsoleColor.Yellow);
```

- [ ] **Step 3: Convert the arg loop to index-based and parse `--remove`/`--prune`**

In `Program.cs`, replace the entire `Run` method (lines `public static int Run` … through its closing `}`) with:

```csharp
    public static int Run(string[] args)
    {
        var apply = false;
        var target = PathTarget.User;
        var targetSet = false;
        string? command = null;
        var removePaths = new List<string>();

        const string conflict = "specify only one of --clean, --optimize, --remove, or --prune.";

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg.ToLowerInvariant())
            {
                case "--help" or "-h" or "-?":
                    PrintHelp();
                    return 0;
                case "--apply":
                    apply = true;
                    break;
                case "--user" or "--machine" when targetSet:
                    Renderer.RenderError("specify only one of --user or --machine.");
                    return 2;
                case "--user":
                    target = PathTarget.User; targetSet = true;
                    break;
                case "--machine":
                    target = PathTarget.Machine; targetSet = true;
                    break;
                case "--remove":
                    if (command is not (null or "--remove")) { Renderer.RenderError(conflict); return 2; }
                    if (i + 1 >= args.Length) { Renderer.RenderError("--remove requires a path value."); return 2; }
                    command = "--remove";
                    removePaths.Add(args[++i]);
                    break;
                case "--clean" or "--optimize" or "--prune" when command is null:
                    command = arg.ToLowerInvariant();
                    break;
                case "--clean" or "--optimize" or "--prune":
                    Renderer.RenderError(conflict);
                    return 2;
                default:
                    Renderer.RenderError($"unknown argument '{arg}'. Try --help.");
                    return 2;
            }
        }

        if (command is null)
        {
            if (apply || targetSet)
            {
                Renderer.RenderError("--apply / --user / --machine require a command (--clean, --optimize, --remove, --prune).");
                return 2;
            }
            return ListCommand();
        }

        return command switch
        {
            "--remove" => RemoveCommand(target, apply, removePaths),
            "--prune"  => PruneCommand(target),
            _          => TransformCommand(command, target, apply),
        };
    }
```

- [ ] **Step 4: Add `RemoveCommand` and the shared `ApplyResult` helper**

In `Program.cs`, add these methods inside `class Cli` (e.g. after `TransformCommand`):

```csharp
    static int RemoveCommand(PathTarget target, bool apply, List<string> removePaths)
    {
        var label = PathStore.Label(target);
        var rawPath = PathStore.ReadRaw(target);
        var entries = PathInspector.Analyze(rawPath);   // no seed; surgical

        var present = new HashSet<string>(
            entries.Where(e => e.NormalizedKey is not null).Select(e => e.NormalizedKey!),
            StringComparer.OrdinalIgnoreCase);

        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in removePaths)
        {
            if (PathInspector.TryNormalize(p, out var key, out _) && present.Contains(key))
                keys.Add(key);
            else
                Renderer.RenderRemoveNotFound(label, p);
        }

        var toRemove = entries.Where(e => e.NormalizedKey is { } k && keys.Contains(k)).ToHashSet();
        if (toRemove.Count == 0)
        {
            Renderer.RenderNothingToDo(label);
            return 0;
        }

        var result = PathTransformer.Remove(entries, toRemove);
        Renderer.RenderDiff("remove", label, result, reordered: false);

        if (!apply)
        {
            Renderer.RenderApplyHint(label);
            return 0;
        }

        if (target == PathTarget.Machine && !PathStore.IsElevated())
        {
            var cmd = $"{Environment.ProcessPath} --machine " +
                      string.Join(' ', removePaths.Select(p => $"--remove \"{p}\"")) + " --apply";
            Renderer.RenderNeedsElevation(cmd);
            return 3;
        }

        return ApplyResult(target, rawPath, result, label, "remove");
    }

    static int ApplyResult(PathTarget target, string rawPath, TransformResult result, string label, string verb)
    {
        try
        {
            var backup = PathStore.Apply(target, rawPath, result.ToPathString());
            Renderer.RenderApplied(verb, label, backup, target == PathTarget.Machine);
            return 0;
        }
        catch (Exception ex)
        {
            Renderer.RenderError($"failed to write {label}: {ex.Message}");
            return 1;
        }
    }
```

- [ ] **Step 5: Generalize `RenderNeedsElevation`**

In `Renderer.cs`, replace the existing `RenderNeedsElevation` method with:

```csharp
    public static void RenderNeedsElevation(string commandLine)
    {
        WriteLine("error: writing the system (Machine) PATH requires administrator rights.", ConsoleColor.Red);
        Console.WriteLine("Re-run your command from an elevated terminal, e.g.:");
        Console.WriteLine($"  {commandLine}");
    }
```

- [ ] **Step 6: Update the existing `TransformCommand` caller to the new signature**

In `Program.cs` `TransformCommand`, replace the elevation block:

```csharp
        // Writing the Machine PATH needs admin; refuse cleanly before touching it.
        if (target == PathTarget.Machine && !PathStore.IsElevated())
        {
            Renderer.RenderNeedsElevation(Environment.ProcessPath ?? "listpath", command);
            return 3;
        }
```

with:

```csharp
        // Writing the Machine PATH needs admin; refuse cleanly before touching it.
        if (target == PathTarget.Machine && !PathStore.IsElevated())
        {
            Renderer.RenderNeedsElevation($"{Environment.ProcessPath} --machine {command} --apply");
            return 3;
        }
```

- [ ] **Step 7: Build**

Run: `dotnet build -v q --nologo`
Expected: `Build succeeded.` 0 errors.

- [ ] **Step 8: Verify `--remove` dry-run against a throwaway key**

Run in PowerShell:
```powershell
$exe = 'E:\listpath\bin\x64\Debug\net11.0-windows\listpath.exe'
$reg = [Microsoft.Win32.Registry]::CurrentUser
New-Item -ItemType Directory -Force "$env:TEMP\lp_a","$env:TEMP\lp_b" | Out-Null
$tk = $reg.CreateSubKey('Software\listpath-test')
$tk.SetValue('Path', "$env:TEMP\lp_a;$env:TEMP\lp_b", [Microsoft.Win32.RegistryValueKind]::ExpandString); $tk.Close()
$env:LISTPATH_TEST_HKCU_SUBKEY = 'Software\listpath-test'
& $exe --remove "$env:TEMP\lp_a"
"--- unmatched warning ---"
& $exe --remove "C:\Does\Not\Exist"
$env:LISTPATH_TEST_HKCU_SUBKEY = ''
```
Expected: first run shows a diff that **keeps `lp_b`**, **removes `lp_a`**, prints the resulting PATH string and "Run with --apply…"; second run prints `warning: not in User PATH …: C:\Does\Not\Exist` then "User PATH is already clean — nothing to do."

- [ ] **Step 9: Commit**

```
git add PathTransformer.cs Program.cs Renderer.cs
git commit -m "Add --remove (surgical, dry-run) and PathTransformer.Remove"
```

---

## Task 3: `--remove --apply` end-to-end (lossless)

**Files:**
- Modify: `Program.cs` (refactor `TransformCommand` to share `ApplyResult` — optional cleanup; the apply path already works via Task 2)

- [ ] **Step 1: Refactor `TransformCommand` to use `ApplyResult` (DRY)**

In `Program.cs` `TransformCommand`, replace the final `try { … } catch { … }` block:

```csharp
        try
        {
            var backup = PathStore.Apply(target, rawPath, result.ToPathString());
            Renderer.RenderApplied(command.TrimStart('-'), label, backup, target == PathTarget.Machine);
            return 0;
        }
        catch (Exception ex)
        {
            Renderer.RenderError($"failed to write {label}: {ex.Message}");
            return 1;
        }
```

with:

```csharp
        return ApplyResult(target, rawPath, result, label, command.TrimStart('-'));
```

- [ ] **Step 2: Build**

Run: `dotnet build -v q --nologo`
Expected: `Build succeeded.`

- [ ] **Step 3: Verify `--remove --apply` against a throwaway key (lossless, %VAR% preserved, real PATH untouched)**

Run in PowerShell:
```powershell
$exe = 'E:\listpath\bin\x64\Debug\net11.0-windows\listpath.exe'
$reg = [Microsoft.Win32.Registry]::CurrentUser
$opt = [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames
$realBefore = $reg.OpenSubKey('Environment').GetValue('Path','',$opt)
New-Item -ItemType Directory -Force "$env:TEMP\lp_a","$env:TEMP\lp_b" | Out-Null
$tk = $reg.CreateSubKey('Software\listpath-test')
$tk.SetValue('Path', "%TEMP%\lp_a;%TEMP%\lp_b", [Microsoft.Win32.RegistryValueKind]::ExpandString); $tk.Close()
$env:LISTPATH_TEST_HKCU_SUBKEY = 'Software\listpath-test'
& $exe --remove "$env:TEMP\lp_a" --apply | Select-Object -Last 3
$env:LISTPATH_TEST_HKCU_SUBKEY = ''
$ak = $reg.OpenSubKey('Software\listpath-test')
"written: $($ak.GetValue('Path','',$opt))   kind: $($ak.GetValueKind('Path'))"
"real PATH untouched: $(($reg.OpenSubKey('Environment').GetValue('Path','',$opt)) -eq $realBefore)"
# cleanup (no Remove-Item; use .NET)
$reg.DeleteSubKeyTree('Software\listpath-test')
foreach ($d in @("$env:TEMP\lp_a","$env:TEMP\lp_b",(Join-Path $env:USERPROFILE '.listpath-backups'))) { if ([IO.Directory]::Exists($d)) { [IO.Directory]::Delete($d,$true) } }
```
Expected: written value is `%TEMP%\lp_b` (lp_a removed, **`%TEMP%` preserved**), kind `ExpandString`, and `real PATH untouched: True`.

- [ ] **Step 4: Commit**

```
git add Program.cs
git commit -m "Share lossless apply path between transform and --remove"
```

---

## Task 4: Interactive `--prune` (Spectre.Console)

**Files:**
- Modify: `Program.cs`

- [ ] **Step 1: Add the Spectre using directive**

At the top of `Program.cs`, add:

```csharp
using Spectre.Console;
```

- [ ] **Step 2: Add `PruneCommand`**

In `Program.cs`, add inside `class Cli`:

```csharp
    static int PruneCommand(PathTarget target)
    {
        if (Console.IsInputRedirected)
        {
            Renderer.RenderError("--prune needs an interactive console. Use --remove <path> instead.");
            return 2;
        }

        var label = PathStore.Label(target);
        var rawPath = PathStore.ReadRaw(target);
        var entries = PathInspector.Analyze(rawPath);
        if (entries.Count == 0)
        {
            Renderer.RenderNothingToDo(label);
            return 0;
        }

        var prompt = new MultiSelectionPrompt<PathEntry>()
            .Title($"Select entries to remove from your [yellow]{Markup.Escape(label)}[/]:")
            .NotRequired()
            .PageSize(20)
            .MoreChoicesText("[grey](move up/down for more)[/]")
            .InstructionsText("[grey](space toggles, enter confirms, nothing selected = cancel)[/]")
            .UseConverter(e => Markup.Escape($"{e.Index,3}. {e.Raw.Trim()}{StatusHint(e)}"));
        foreach (var e in entries) prompt.AddChoice(e);

        var chosen = AnsiConsole.Prompt(prompt);
        if (chosen.Count == 0)
        {
            Console.WriteLine("Nothing selected — no changes.");
            return 0;
        }

        var toRemove = chosen.ToHashSet();
        var result = PathTransformer.Remove(entries, toRemove);
        Renderer.RenderDiff("remove", label, result, reordered: false);

        var n = result.Removed.Count;
        if (!AnsiConsole.Confirm($"Apply removing {n} entr{(n == 1 ? "y" : "ies")} to your {label}?", defaultValue: false))
        {
            Console.WriteLine("Cancelled — no changes.");
            return 0;
        }

        if (target == PathTarget.Machine && !PathStore.IsElevated())
        {
            Renderer.RenderNeedsElevation($"{Environment.ProcessPath} --machine --prune");
            return 3;
        }

        return ApplyResult(target, rawPath, result, label, "prune");
    }

    static string StatusHint(PathEntry e)
    {
        if (e.Status.HasFlag(EntryStatus.Empty)) return "  (empty)";
        if (e.Status.HasFlag(EntryStatus.InvalidChars)) return "  (invalid)";
        if (e.Status.HasFlag(EntryStatus.Missing)) return "  (missing)";
        if (e.Status.HasFlag(EntryStatus.NotADirectory)) return "  (not a folder)";
        if (e.Status.HasFlag(EntryStatus.Duplicate)) return "  (duplicate)";
        return "";
    }
```

- [ ] **Step 3: Build**

Run: `dotnet build -v q --nologo`
Expected: `Build succeeded.`

- [ ] **Step 4: Verify the non-interactive guard**

Run in PowerShell (pipes empty input so stdin is redirected):
```powershell
$exe = 'E:\listpath\bin\x64\Debug\net11.0-windows\listpath.exe'
'' | & $exe --prune
"exit=$LASTEXITCODE"
```
Expected: `error: --prune needs an interactive console. Use --remove <path> instead.` and `exit=2`.

- [ ] **Step 5: Manual interactive check**

In a real terminal (not redirected), seed a throwaway key and run:
```powershell
$reg = [Microsoft.Win32.Registry]::CurrentUser
New-Item -ItemType Directory -Force "$env:TEMP\lp_a","$env:TEMP\lp_b" | Out-Null
$tk = $reg.CreateSubKey('Software\listpath-test')
$tk.SetValue('Path', "%TEMP%\lp_a;%TEMP%\lp_b", [Microsoft.Win32.RegistryValueKind]::ExpandString); $tk.Close()
$env:LISTPATH_TEST_HKCU_SUBKEY = 'Software\listpath-test'
& 'E:\listpath\bin\x64\Debug\net11.0-windows\listpath.exe' --prune
$env:LISTPATH_TEST_HKCU_SUBKEY = ''
$reg.DeleteSubKeyTree('Software\listpath-test')
foreach ($d in @("$env:TEMP\lp_a","$env:TEMP\lp_b",(Join-Path $env:USERPROFILE '.listpath-backups'))) { if ([IO.Directory]::Exists($d)) { [IO.Directory]::Delete($d,$true) } }
```
Expected: an arrow-key checkbox list of the two entries; toggling one and confirming "No" makes no change; confirming "Yes" writes the reduced value to the throwaway key. (Real PATH is never the target because of the seam.)

- [ ] **Step 6: Commit**

```
git add Program.cs
git commit -m "Add interactive --prune picker (Spectre.Console)"
```

---

## Task 5: Help text and docs

**Files:**
- Modify: `Program.cs` (`PrintHelp`)
- Modify: `README.md`
- Modify: `TODO.md`

- [ ] **Step 1: Update `PrintHelp`**

In `Program.cs`, replace the `PrintHelp` body's usage block so it includes the new commands. Insert these lines after the `--optimize` usage line and before `--apply`:

```
              listpath --remove <path>   Preview removing the named entry/entries
                                         (repeatable). Surgical: only what you name.
              listpath --prune           Interactively pick entries to remove.
```

And update the opening comment block at the top of `Program.cs` to mention `--remove`/`--prune` (cosmetic).

- [ ] **Step 2: Update the README**

In `README.md`, under the `## Usage` code block add the two commands, and add a short subsection after `### Lossless apply` (before `## Troubleshooting`):

```markdown
### Pruning specific entries
`--clean`/`--optimize` only touch duplicates, missing, and invalid entries. To
remove a *valid* entry you simply don't want (e.g. a redundant 32-bit tool):

- `listpath --remove "<path>"` — repeatable, matched by normalized key (case /
  trailing-slash / %VAR% insensitive), dry-run by default, `--apply` to persist.
- `listpath --prune` — interactive checkbox picker over the target's entries.

Both are surgical (they touch only what you select) and share the same backup +
lossless apply + elevation rules. Use `--machine` to target the system PATH.
See `docs/path-pruning-candidates.md` for saved cleanup candidates.
```

- [ ] **Step 3: Update TODO**

In `TODO.md`, under `## Done` add:
```markdown
- [x] `--remove <path>` and interactive `--prune` (Spectre.Console). Spec:
  `docs/superpowers/specs/2026-06-13-remove-prune-design.md`.
```

- [ ] **Step 4: Build and check help + conflict errors**

Run:
```powershell
$exe = 'E:\listpath\bin\x64\Debug\net11.0-windows\listpath.exe'
dotnet build -v q --nologo | Select-Object -Last 3
& $exe --help
& $exe --clean --prune; "exit=$LASTEXITCODE"
```
Expected: help lists `--remove` and `--prune`; `--clean --prune` prints the conflict error and `exit=2`.

- [ ] **Step 5: Commit**

```
git add Program.cs README.md TODO.md
git commit -m "Document --remove/--prune in help and README"
```

---

## Self-review notes (for the implementer)

- **Spec coverage:** `--remove` (Task 2/3), `--prune` (Task 4), normalized matching (Task 2 `TryNormalize`), surgical semantics (`Remove` keeps everything else), unmatched warning (Task 2), mutually-exclusive commands + non-interactive guard (Task 2/4), Spectre scoped to the picker (Task 4 only), shared lossless apply/elevation (Task 3 + `ApplyResult`).
- **Type consistency:** `PathTransformer.Remove(IReadOnlyList<PathEntry>, IReadOnlySet<PathEntry>)`; `ApplyResult(PathTarget, string, TransformResult, string, string)`; `Renderer.RenderNeedsElevation(string)` (single arg now — Task 2 Step 6 updates the old two-arg call); `RenderRemoveNotFound(string, string)`.
- **`TransformResult`** already exists with `Kept`, `Removed`, `ToPathString()` — reused unchanged.

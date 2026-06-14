// listpath — inspect and tidy the Windows PATH.
//   listpath                          list the PATH, flagging problems and scope
//   listpath [--user|--machine] --clean      preview a cleaned PATH (dry-run)
//   listpath [--user|--machine] --optimize   preview a cleaned + reordered PATH
//   listpath [--user|--machine] --remove <path>  preview removing a named entry (repeatable)
//   listpath [--user|--machine] --prune      interactively pick entries to remove
//   listpath ... --apply              persist the change (Machine needs admin)
//   listpath --help

using Spectre.Console;

return Cli.Run(args);

static class Cli
{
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

    static int ListCommand()
    {
        var entries = PathInspector.Analyze(PathStore.ProcessPath);
        PathStore.TagScopes(entries, PathStore.MachinePath, PathStore.UserPath);
        Renderer.RenderList(entries);

        return entries.Any(IsProblem) ? 1 : 0;
    }

    static int TransformCommand(string command, PathTarget target, bool apply)
    {
        var label = PathStore.Label(target);

        // Read the RAW registry value so %VAR% references survive into the output
        // and any write-back. User clean seeds Machine keys (so a User dup of a
        // system dir is caught); Machine clean dedups within itself only.
        var rawPath = PathStore.ReadRaw(target);
        var seed = target == PathTarget.User
            ? PathInspector.NormalizedKeys(PathStore.MachinePath)
            : Enumerable.Empty<string>();

        var entries = PathInspector.Analyze(rawPath, seed);

        var reordered = command == "--optimize";
        var result = reordered
            ? PathTransformer.Optimize(entries)
            : PathTransformer.Clean(entries);

        var changed = result.Removed.Count > 0
            || !string.Equals(result.ToPathString(), rawPath.Trim(), StringComparison.Ordinal);

        if (!changed)
        {
            Renderer.RenderNothingToDo(label);
            return 0;
        }

        Renderer.RenderDiff(command.TrimStart('-'), label, result, reordered);

        if (!apply)
        {
            Renderer.RenderApplyHint(label);
            return 0;
        }

        // Writing the Machine PATH needs admin; refuse cleanly before touching it.
        if (target == PathTarget.Machine && !PathStore.IsElevated())
        {
            Renderer.RenderNeedsElevation($"{Environment.ProcessPath} --machine {command} --apply");
            return 3;
        }

        return ApplyResult(target, rawPath, result, label, command.TrimStart('-'));
    }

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
            if (!PathInspector.TryNormalize(p, out var key, out _))
                Renderer.RenderError($"could not parse path: {p}");
            else if (present.Contains(key))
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

    static bool IsProblem(PathEntry e) =>
        e.Status.HasFlag(EntryStatus.Missing)
        || e.Status.HasFlag(EntryStatus.NotADirectory)
        || e.Status.HasFlag(EntryStatus.Empty)
        || e.Status.HasFlag(EntryStatus.InvalidChars);

    static void PrintHelp()
    {
        Console.WriteLine("""
            listpath — inspect and tidy the Windows PATH.

            Usage:
              listpath                 List PATH components, flagging problems and
                                       showing each entry's scope (system/user/both).
              listpath --clean         Preview a cleaned PATH: drops empty, invalid,
                                       missing, and duplicate entries.
              listpath --optimize      Preview a cleaned + reordered PATH
                                       (system dirs first, related tools grouped).
              listpath --remove <path>   Preview removing the named entry/entries
                                         (repeatable). Surgical: only what you name.
              listpath --prune           Interactively pick entries to remove.
              listpath --apply         With --clean/--optimize, persist the result
                                       after writing a timestamped backup.

            Target (default --user):
              --user                   Operate on the User PATH (no admin needed).
              --machine                Operate on the system PATH. Previews work
                                       unelevated; --apply requires an admin shell.

              listpath --help          Show this help.

            Notes:
              * Apply preserves %VAR% references and the REG_EXPAND_SZ value type.
              * Open shells won't see an applied change until restarted.
              * Set NO_COLOR or redirect output to disable colors.
            """);
    }
}

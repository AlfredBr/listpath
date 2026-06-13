// listpath — inspect and tidy the Windows PATH.
//   listpath              list the PATH, flagging problems and showing scope
//   listpath --clean      preview a cleaned User PATH (dry-run)
//   listpath --optimize   preview a cleaned + reordered User PATH (dry-run)
//   listpath --clean --apply / --optimize --apply   persist to the User PATH
//   listpath --help

return Cli.Run(args);

static class Cli
{
    public static int Run(string[] args)
    {
        var apply = false;
        string? command = null;

        foreach (var arg in args)
        {
            switch (arg.ToLowerInvariant())
            {
                case "--help" or "-h" or "-?":
                    PrintHelp();
                    return 0;
                case "--apply":
                    apply = true;
                    break;
                case "--clean" or "--optimize" when command is null:
                    command = arg.ToLowerInvariant();
                    break;
                case "--clean" or "--optimize":
                    Renderer.RenderError("specify only one of --clean or --optimize.");
                    return 2;
                default:
                    Renderer.RenderError($"unknown argument '{arg}'. Try --help.");
                    return 2;
            }
        }

        if (command is null)
        {
            if (apply)
            {
                Renderer.RenderError("--apply requires --clean or --optimize.");
                return 2;
            }
            return ListCommand();
        }

        return TransformCommand(command, apply);
    }

    static int ListCommand()
    {
        var entries = PathInspector.Analyze(PathStore.ProcessPath);
        PathStore.TagScopes(entries, PathStore.MachinePath, PathStore.UserPath);
        Renderer.RenderList(entries);

        return entries.Any(IsProblem) ? 1 : 0;
    }

    static int TransformCommand(string command, bool apply)
    {
        var userPath = PathStore.UserPath;

        // Analyze the User PATH, seeding Machine entries so User dups of system
        // dirs are caught. Only the User PATH is ever modified.
        var machineKeys = PathInspector.NormalizedKeys(PathStore.MachinePath);
        var entries = PathInspector.Analyze(userPath, machineKeys);

        var result = command == "--optimize"
            ? PathTransformer.Optimize(entries)
            : PathTransformer.Clean(entries);

        var reordered = command == "--optimize";
        var changed = result.Removed.Count > 0
            || !string.Equals(result.ToPathString(), userPath.Trim(), StringComparison.Ordinal);

        if (!changed)
        {
            Renderer.RenderNothingToDo("User PATH");
            return 0;
        }

        Renderer.RenderDiff(command.TrimStart('-'), result, reordered);

        if (!apply)
        {
            Console.WriteLine();
            Console.WriteLine($"Run with --apply to write this to your User PATH.");
            return 0;
        }

        try
        {
            var backup = PathStore.ApplyUserPath(userPath, result.ToPathString());
            Renderer.RenderApplied(command.TrimStart('-'), backup);
            return 0;
        }
        catch (Exception ex)
        {
            Renderer.RenderError($"failed to write User PATH: {ex.Message}");
            return 1;
        }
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
              listpath --clean         Preview a cleaned User PATH: drops empty,
                                       invalid, missing, and duplicate entries.
              listpath --optimize      Preview a cleaned + reordered User PATH
                                       (system dirs first, related tools grouped).
              listpath --clean --apply
              listpath --optimize --apply
                                       Persist the result to the User PATH after
                                       writing a timestamped backup.
              listpath --help          Show this help.

            Notes:
              * Only the User PATH is modified; the Machine PATH (admin) is left as-is.
              * Open shells won't see an applied change until restarted.
              * Applying expands any %VAR% references stored in the User PATH (v1).
              * Set NO_COLOR or redirect output to disable colors.
            """);
    }
}

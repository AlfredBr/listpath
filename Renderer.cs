using System.Text;

/// <summary>All console output: the list view, the dry-run diff, and colors.</summary>
static class Renderer
{
    static readonly bool Color = UseColor();

    static Renderer() => Console.OutputEncoding = Encoding.UTF8;

    // ---- list view (default command) ----------------------------------------

    public static void RenderList(IReadOnlyList<PathEntry> entries)
    {
        var width = entries.Count.ToString().Length;
        var counts = new Counts();

        foreach (var entry in entries)
        {
            counts.Add(entry);
            var (emoji, note, statusColor) = Describe(entry);
            var text = entry.Status.HasFlag(EntryStatus.Empty) ? "(empty entry)" : entry.Raw;

            Write($"{entry.Index.ToString().PadLeft(width)}. {emoji} ");
            WriteScopeTag(entry.Scope);
            Write(" ");
            WriteLine($"{text}{note}", statusColor);
        }

        Console.WriteLine();
        WriteScopeLegend();
        Console.WriteLine(counts.Summary(entries.Count));
    }

    // ---- diff view (--clean / --optimize dry-run) ---------------------------

    public static void RenderDiff(string command, string targetLabel, TransformResult result, bool reordered)
    {
        Console.WriteLine($"Proposed {targetLabel} after {command}:");
        Console.WriteLine();

        var verb = reordered ? "result (in new order)" : "kept";
        WriteLine($"  {verb}:", ConsoleColor.DarkGray);
        var width = Math.Max(result.Kept.Count, 1).ToString().Length;
        var n = 1;
        foreach (var entry in result.Kept)
            WriteLine($"   {n++.ToString().PadLeft(width)}. ✅ {entry.Raw.Trim()}", ConsoleColor.Green);

        if (result.Removed.Count > 0)
        {
            Console.WriteLine();
            WriteLine("  removed:", ConsoleColor.DarkGray);
            foreach (var entry in result.Removed)
            {
                var (emoji, _, _) = Describe(entry);
                var text = entry.Status.HasFlag(EntryStatus.Empty) ? "(empty entry)" : entry.Raw.Trim();
                WriteLine($"   {emoji} {text}  -- {RemovalReason(entry)}", ConsoleColor.Red);
            }
        }

        Console.WriteLine();
        Console.WriteLine($"Summary: {result.Kept.Count} kept, {result.Removed.Count} removed.");
        Console.WriteLine();
        Console.WriteLine("Resulting PATH string:");
        Console.WriteLine(result.ToPathString());
    }

    public static void RenderApplyHint(string targetLabel) =>
        Console.WriteLine($"{Environment.NewLine}Run with --apply to write this to your {targetLabel}.");

    public static void RenderApplied(string command, string targetLabel, string backupPath, bool machine)
    {
        Console.WriteLine();
        WriteLine($"Applied {command} to your {targetLabel}.", ConsoleColor.Green);
        Console.WriteLine($"Backup of the previous raw value: {backupPath}");
        Console.WriteLine("Restore it with" + (machine ? " (in an elevated shell)" : "") + ":");
        var scope = machine ? "Machine" : "User";
        Console.WriteLine($"  [Environment]::SetEnvironmentVariable('PATH', (Get-Content -Raw '{backupPath}'), '{scope}')");
        WriteLine("Newly-launched programs pick this up; already-open shells need a restart.", ConsoleColor.Yellow);
    }

    public static void RenderNeedsElevation(string exePath, string command)
    {
        WriteLine("error: writing the system (Machine) PATH requires administrator rights.", ConsoleColor.Red);
        Console.WriteLine("Re-run the same command from an elevated terminal:");
        Console.WriteLine($"  {exePath} --machine {command} --apply");
        Console.WriteLine("Or launch it elevated from here:");
        Console.WriteLine($"  Start-Process '{exePath}' -Verb RunAs -ArgumentList '--machine','{command}','--apply'");
    }

    public static void RenderNothingToDo(string scopeLabel) =>
        Console.WriteLine($"{scopeLabel} is already clean — nothing to do.");

    public static void RenderError(string message)
    {
        WriteLine($"error: {message}", ConsoleColor.Red);
    }

    // ---- shared bits ---------------------------------------------------------

    /// <summary>Picks the emoji, trailing note, and status color for an entry.</summary>
    static (string Emoji, string Note, ConsoleColor? Color) Describe(PathEntry entry)
    {
        var dupNote = entry.Status.HasFlag(EntryStatus.Duplicate)
            ? entry.DuplicateOf == 0 ? "  (duplicate of Machine PATH)" : $"  (duplicate of #{entry.DuplicateOf})"
            : string.Empty;

        if (entry.Status.HasFlag(EntryStatus.Empty))
            return ("\U0001F6AB", "", ConsoleColor.Red);
        if (entry.Status.HasFlag(EntryStatus.InvalidChars))
            return ("⛔", "  (invalid path)" + dupNote, ConsoleColor.Red);
        if (entry.Status.HasFlag(EntryStatus.Missing))
            return ("❌", "  (missing)" + dupNote, ConsoleColor.Red);
        if (entry.Status.HasFlag(EntryStatus.NotADirectory))
            return ("\U0001F4C4", "  (not a folder)" + dupNote, ConsoleColor.Red);
        if (entry.Status.HasFlag(EntryStatus.Duplicate))
            return ("⚠️", dupNote, ConsoleColor.Yellow);

        return ("✅", "", null);   // healthy: leave path uncolored so the scope tag stands out
    }

    static string RemovalReason(PathEntry entry)
    {
        if (entry.Status.HasFlag(EntryStatus.Empty)) return "empty";
        if (entry.Status.HasFlag(EntryStatus.InvalidChars)) return "invalid path characters";
        if (entry.Status.HasFlag(EntryStatus.Missing)) return "missing folder";
        if (entry.Status.HasFlag(EntryStatus.NotADirectory)) return "not a folder";
        if (entry.Status.HasFlag(EntryStatus.Duplicate))
            return entry.DuplicateOf == 0 ? "duplicate of Machine PATH" : $"duplicate of #{entry.DuplicateOf}";
        return "ok";
    }

    static void WriteScopeTag(PathScope scope)
    {
        var (label, color) = scope switch
        {
            PathScope.Machine => ("[system] ", ConsoleColor.Magenta),
            PathScope.User    => ("[user]   ", ConsoleColor.Cyan),
            PathScope.Both    => ("[both]   ", ConsoleColor.Blue),
            _                 => ("[session]", ConsoleColor.DarkGray),
        };
        Write(label, color);
    }

    static void WriteScopeLegend()
    {
        Write("Scope:  ");
        Write("[system]", ConsoleColor.Magenta); Write(" machine   ");
        Write("[user]", ConsoleColor.Cyan); Write(" user   ");
        Write("[both]", ConsoleColor.Blue); Write(" both   ");
        Write("[session]", ConsoleColor.DarkGray); WriteLine(" process-only");
    }

    static void Write(string text, ConsoleColor? color = null)
    {
        if (Color && color is { } c)
        {
            Console.ForegroundColor = c;
            Console.Write(text);
            Console.ResetColor();
        }
        else
        {
            Console.Write(text);
        }
    }

    static void WriteLine(string text, ConsoleColor? color = null)
    {
        Write(text, color);
        Console.WriteLine();
    }

    static bool UseColor()
    {
        if (Environment.GetEnvironmentVariable("NO_COLOR") is { Length: > 0 })
            return false;
        return !Console.IsOutputRedirected;
    }

    /// <summary>Running tally for the list-view summary line.</summary>
    sealed class Counts
    {
        int ok, missing, notDir, empty, invalid, duplicate;

        public void Add(PathEntry e)
        {
            if (e.Status == EntryStatus.Ok) ok++;
            if (e.Status.HasFlag(EntryStatus.Missing)) missing++;
            if (e.Status.HasFlag(EntryStatus.NotADirectory)) notDir++;
            if (e.Status.HasFlag(EntryStatus.Empty)) empty++;
            if (e.Status.HasFlag(EntryStatus.InvalidChars)) invalid++;
            if (e.Status.HasFlag(EntryStatus.Duplicate)) duplicate++;
        }

        public string Summary(int total)
        {
            var parts = new List<string>();
            if (ok > 0) parts.Add($"{ok} ok");
            if (missing > 0) parts.Add($"{missing} missing");
            if (notDir > 0) parts.Add($"{notDir} not-a-folder");
            if (empty > 0) parts.Add($"{empty} empty");
            if (invalid > 0) parts.Add($"{invalid} invalid");
            if (duplicate > 0) parts.Add($"{duplicate} duplicate");
            var detail = parts.Count > 0 ? " — " + string.Join(", ", parts) : string.Empty;
            return $"Summary: {total} entr{(total == 1 ? "y" : "ies")}{detail}";
        }
    }
}

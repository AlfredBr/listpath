using System.Text;

// listpath — lists the components of the PATH, flagging missing folders,
// non-directories, empty/invalid entries, and duplicates.

var rawPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
var entries = PathInspector.Analyze(rawPath);
PathInspector.Render(entries);

return entries.Any(e => e.Status.HasFlag(EntryStatus.Missing)
                     || e.Status.HasFlag(EntryStatus.NotADirectory)
                     || e.Status.HasFlag(EntryStatus.Empty)
                     || e.Status.HasFlag(EntryStatus.InvalidChars))
    ? 1
    : 0;

[Flags]
enum EntryStatus
{
    Ok            = 0,
    Empty         = 1 << 0,
    InvalidChars  = 1 << 1,
    Missing       = 1 << 2,
    NotADirectory = 1 << 3,
    Duplicate     = 1 << 4,
}

/// <summary>One component of the PATH and everything we computed about it.</summary>
sealed record PathEntry(int Index, string Raw)
{
    public string? NormalizedKey { get; set; }
    public EntryStatus Status { get; set; } = EntryStatus.Ok;

    /// <summary>1-based index of the first entry this one duplicates, if any.</summary>
    public int DuplicateOf { get; set; }
}

static class PathInspector
{
    /// <summary>
    /// Pure analysis: takes a raw PATH string, returns each component flagged.
    /// No console or environment access, so it is easy to reason about and test.
    /// </summary>
    public static List<PathEntry> Analyze(string rawPath)
    {
        var entries = rawPath
            .Split(Path.PathSeparator)
            .Select((raw, i) => new PathEntry(i + 1, raw))
            .ToList();

        // Maps a normalized path key to the 1-based index that first used it.
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in entries)
        {
            var trimmed = entry.Raw.Trim();

            if (trimmed.Length == 0)
            {
                entry.Status |= EntryStatus.Empty;
                continue;
            }

            string normalized;
            try
            {
                if (trimmed.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                {
                    entry.Status |= EntryStatus.InvalidChars;
                    continue;
                }

                // Resolve to a full path and strip trailing separators so that
                // "C:\Bin", "c:\bin\" and "C:\Bin\\" collapse to one key.
                normalized = Path.GetFullPath(trimmed)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch (Exception)
            {
                entry.Status |= EntryStatus.InvalidChars;
                continue;
            }

            entry.NormalizedKey = normalized;

            if (seen.TryGetValue(normalized, out var firstIndex))
            {
                entry.Status |= EntryStatus.Duplicate;
                entry.DuplicateOf = firstIndex;
            }
            else
            {
                seen[normalized] = entry.Index;
            }

            // Existence checks are independent of duplication.
            if (Directory.Exists(normalized))
            {
                // ok as a directory
            }
            else if (File.Exists(normalized))
            {
                entry.Status |= EntryStatus.NotADirectory;
            }
            else
            {
                entry.Status |= EntryStatus.Missing;
            }
        }

        return entries;
    }

    public static void Render(IReadOnlyList<PathEntry> entries)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var color = UseColor();

        var ok = 0;
        var missing = 0;
        var notDir = 0;
        var empty = 0;
        var invalid = 0;
        var duplicate = 0;

        var width = entries.Count.ToString().Length;

        foreach (var entry in entries)
        {
            var (emoji, note, fg) = Describe(entry);

            if (entry.Status == EntryStatus.Ok) ok++;
            if (entry.Status.HasFlag(EntryStatus.Missing)) missing++;
            if (entry.Status.HasFlag(EntryStatus.NotADirectory)) notDir++;
            if (entry.Status.HasFlag(EntryStatus.Empty)) empty++;
            if (entry.Status.HasFlag(EntryStatus.InvalidChars)) invalid++;
            if (entry.Status.HasFlag(EntryStatus.Duplicate)) duplicate++;

            var index = entry.Index.ToString().PadLeft(width);
            var text = entry.Status.HasFlag(EntryStatus.Empty) ? "(empty entry)" : entry.Raw;
            var line = $"{index}. {emoji} {text}{note}";

            if (color && fg is { } c)
            {
                Console.ForegroundColor = c;
                Console.WriteLine(line);
                Console.ResetColor();
            }
            else
            {
                Console.WriteLine(line);
            }
        }

        Console.WriteLine();
        var parts = new List<string>();
        if (ok > 0) parts.Add($"{ok} ok");
        if (missing > 0) parts.Add($"{missing} missing");
        if (notDir > 0) parts.Add($"{notDir} not-a-folder");
        if (empty > 0) parts.Add($"{empty} empty");
        if (invalid > 0) parts.Add($"{invalid} invalid");
        if (duplicate > 0) parts.Add($"{duplicate} duplicate");
        var detail = parts.Count > 0 ? " — " + string.Join(", ", parts) : string.Empty;
        Console.WriteLine($"Summary: {entries.Count} entr{(entries.Count == 1 ? "y" : "ies")}{detail}");
    }

    /// <summary>Picks the emoji, trailing note, and color for an entry.</summary>
    static (string Emoji, string Note, ConsoleColor? Color) Describe(PathEntry entry)
    {
        // Error states win the color (red); the duplicate note is appended on top.
        var dupNote = entry.Status.HasFlag(EntryStatus.Duplicate)
            ? $"  (duplicate of #{entry.DuplicateOf})"
            : string.Empty;

        if (entry.Status.HasFlag(EntryStatus.Empty))
            return ("🚫", "", ConsoleColor.Red);
        if (entry.Status.HasFlag(EntryStatus.InvalidChars))
            return ("⛔", "  (invalid path)" + dupNote, ConsoleColor.Red);
        if (entry.Status.HasFlag(EntryStatus.Missing))
            return ("❌", "  (missing)" + dupNote, ConsoleColor.Red);
        if (entry.Status.HasFlag(EntryStatus.NotADirectory))
            return ("📄", "  (not a folder)" + dupNote, ConsoleColor.Red);
        if (entry.Status.HasFlag(EntryStatus.Duplicate))
            return ("⚠️", dupNote, ConsoleColor.Yellow);

        return ("✅", "", ConsoleColor.Green);
    }

    static bool UseColor()
    {
        if (Environment.GetEnvironmentVariable("NO_COLOR") is { Length: > 0 })
            return false;
        return !Console.IsOutputRedirected;
    }
}

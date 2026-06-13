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

/// <summary>Which environment scope a PATH component originates from.</summary>
enum PathScope
{
    Unknown,  // present only in the live process (e.g. injected by a shell)
    Machine,  // system PATH
    User,     // user PATH
    Both,     // appears in both system and user PATH
}

/// <summary>One component of the PATH and everything we computed about it.</summary>
sealed record PathEntry(int Index, string Raw)
{
    public string? NormalizedKey { get; set; }
    public EntryStatus Status { get; set; } = EntryStatus.Ok;
    public PathScope Scope { get; set; } = PathScope.Unknown;

    /// <summary>
    /// Index of the first entry this one duplicates: a 1-based index within the
    /// analyzed list, or 0 to mean "already present in the Machine PATH".
    /// </summary>
    public int DuplicateOf { get; set; }

    public bool IsClean => Status == EntryStatus.Ok;
}

static class PathInspector
{
    /// <summary>
    /// Pure analysis: takes a raw PATH string, returns each component flagged.
    /// No console access, so it is easy to reason about and test.
    /// </summary>
    /// <param name="preSeenKeys">
    /// Normalized keys already present elsewhere (e.g. the Machine PATH). An entry
    /// matching one of these is flagged <see cref="EntryStatus.Duplicate"/> with
    /// <see cref="PathEntry.DuplicateOf"/> = 0.
    /// </param>
    public static List<PathEntry> Analyze(string rawPath, IEnumerable<string>? preSeenKeys = null)
    {
        var entries = rawPath
            .Split(Path.PathSeparator)
            .Select((raw, i) => new PathEntry(i + 1, raw))
            .ToList();

        // Maps a normalized path key to the index that first used it (0 = Machine PATH).
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (preSeenKeys is not null)
            foreach (var key in preSeenKeys)
                seen.TryAdd(key, 0);

        foreach (var entry in entries)
        {
            if (!TryNormalize(entry.Raw, out var normalized, out var problem))
            {
                entry.Status |= problem;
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

    /// <summary>
    /// Resolves a raw PATH component to a normalized comparison key: full path,
    /// trailing separators stripped (compared case-insensitively by callers).
    /// Returns false for empty or invalid entries, with the reason in <paramref name="problem"/>.
    /// </summary>
    public static bool TryNormalize(string raw, out string normalized, out EntryStatus problem)
    {
        normalized = string.Empty;
        problem = EntryStatus.Ok;

        var trimmed = raw.Trim();
        if (trimmed.Length == 0)
        {
            problem = EntryStatus.Empty;
            return false;
        }

        try
        {
            if (trimmed.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            {
                problem = EntryStatus.InvalidChars;
                return false;
            }

            // Expand %VAR% references first — Path.GetFullPath does not, and the
            // User PATH can hand us unexpanded values (e.g. %USERPROFILE%\go\bin).
            var expanded = Environment.ExpandEnvironmentVariables(trimmed);
            normalized = Path.GetFullPath(expanded)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return true;
        }
        catch (Exception)
        {
            problem = EntryStatus.InvalidChars;
            return false;
        }
    }

    /// <summary>Normalized keys for every resolvable component of a raw PATH.</summary>
    public static IEnumerable<string> NormalizedKeys(string rawPath) =>
        rawPath.Split(Path.PathSeparator)
            .Select(raw => TryNormalize(raw, out var key, out _) ? key : null)
            .Where(key => key is not null)!
            .Cast<string>();
}

/// <summary>Outcome of a transform: what survived, in order, and what was dropped.</summary>
sealed record TransformResult(List<PathEntry> Kept, List<PathEntry> Removed)
{
    public string ToPathString() =>
        string.Join(Path.PathSeparator, Kept.Select(e => e.Raw.Trim()));
}

/// <summary>
/// Pure PATH transforms over already-analyzed entries. No environment or console
/// access, so behavior is fully determined by the input list.
/// </summary>
static class PathTransformer
{
    /// <summary>Keeps only fully-OK entries; everything flagged is removed.</summary>
    public static TransformResult Clean(IReadOnlyList<PathEntry> entries)
    {
        var kept = entries.Where(e => e.IsClean).ToList();
        var removed = entries.Where(e => !e.IsClean).ToList();
        return new TransformResult(kept, removed);
    }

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

    /// <summary>Cleans, then reorders: system dirs first, then grouped by tool root.</summary>
    public static TransformResult Optimize(IReadOnlyList<PathEntry> entries)
    {
        var cleaned = Clean(entries);

        // First-appearance order of each group key, so groups cluster without
        // reshuffling unrelated entries.
        var groupOrder = new Dictionary<string, int>();
        foreach (var entry in cleaned.Kept)
        {
            var group = GroupKey(entry.NormalizedKey!);
            if (!groupOrder.ContainsKey(group))
                groupOrder[group] = groupOrder.Count;
        }

        var ordered = cleaned.Kept
            .OrderBy(e => SystemRank(e.NormalizedKey!))
            .ThenBy(e => groupOrder[GroupKey(e.NormalizedKey!)])
            .ThenBy(e => e.Index)            // stable within a group
            .ToList();

        return new TransformResult(ordered, cleaned.Removed);
    }

    // Canonical system directories, in the order they should appear up front.
    static readonly string[] SystemDirs =
    {
        Environment.GetFolderPath(Environment.SpecialFolder.System),                       // System32
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),                      // Windows
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "Wbem"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0"),
    };

    static int SystemRank(string normalizedKey)
    {
        for (var i = 0; i < SystemDirs.Length; i++)
            if (string.Equals(normalizedKey, SystemDirs[i].TrimEnd(Path.DirectorySeparatorChar),
                               StringComparison.OrdinalIgnoreCase))
                return i;
        return int.MaxValue;   // not a system dir → sorts after all of them
    }

    // Ordered keyword → label rules. First match wins; keep specific before generic.
    static readonly (string Keyword, string Label)[] GroupRules =
    {
        ("microsoft visual studio", "Visual Studio"),
        ("windows kits", "Windows Kits"),
        ("nvidia gpu computing toolkit", "CUDA"),
        ("\\cuda\\", "CUDA"),
        ("\\python", "Python"),
        ("powershell", "PowerShell"),
        ("\\dotnet", ".NET"),
        ("\\jdk", "Java"),
        ("\\jre", "Java"),
        ("coreutils", "coreutils"),
    };

    /// <summary>Derives a clustering key from a normalized path.</summary>
    public static string GroupKey(string normalizedPath)
    {
        var lower = normalizedPath.ToLowerInvariant();

        foreach (var (keyword, label) in GroupRules)
            if (lower.Contains(keyword))
                return label;

        // Fallback: the child folder under Program Files, else the first segment.
        var segments = normalizedPath.Split(Path.DirectorySeparatorChar,
            StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < segments.Length - 1; i++)
        {
            var seg = segments[i].ToLowerInvariant();
            if (seg is "program files" or "program files (x86)")
                return segments[i + 1];
        }

        return segments.Length > 1 ? segments[1] : normalizedPath;
    }
}

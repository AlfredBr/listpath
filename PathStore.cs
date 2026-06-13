/// <summary>
/// Reads and writes the various PATH scopes, and backs up before changing them.
/// The only component that touches the environment / filesystem for PATH state.
/// </summary>
static class PathStore
{
    public static string ProcessPath =>
        Environment.GetEnvironmentVariable("PATH") ?? string.Empty;

    public static string MachinePath =>
        Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine) ?? string.Empty;

    public static string UserPath =>
        Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? string.Empty;

    /// <summary>
    /// Tags each entry with the scope its normalized key belongs to, by membership
    /// in the Machine and User key sets (rather than fragile positional guessing).
    /// </summary>
    public static void TagScopes(IEnumerable<PathEntry> entries, string machinePath, string userPath)
    {
        var machine = new HashSet<string>(PathInspector.NormalizedKeys(machinePath), StringComparer.OrdinalIgnoreCase);
        var user = new HashSet<string>(PathInspector.NormalizedKeys(userPath), StringComparer.OrdinalIgnoreCase);

        foreach (var entry in entries)
        {
            if (entry.NormalizedKey is not { } key)
                continue;

            var inMachine = machine.Contains(key);
            var inUser = user.Contains(key);
            entry.Scope = (inMachine, inUser) switch
            {
                (true, true)  => PathScope.Both,
                (true, false) => PathScope.Machine,
                (false, true) => PathScope.User,
                _             => PathScope.Unknown,
            };
        }
    }

    /// <summary>
    /// Persists a new User PATH after writing a timestamped backup of the old value.
    /// Returns the backup file path.
    /// </summary>
    public static string ApplyUserPath(string oldValue, string newValue)
    {
        var backup = WriteBackup(oldValue);
        Environment.SetEnvironmentVariable("PATH", newValue, EnvironmentVariableTarget.User);
        return backup;
    }

    static string WriteBackup(string oldValue)
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".listpath-backups");
        Directory.CreateDirectory(dir);

        var file = Path.Combine(dir, $"User-PATH-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        File.WriteAllText(file, oldValue);
        return file;
    }
}

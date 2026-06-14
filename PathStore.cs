using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

/// <summary>Which persistent PATH a transform/apply operates on.</summary>
enum PathTarget { User, Machine }

/// <summary>
/// Reads and writes the various PATH scopes, and backs up before changing them.
/// The only component that touches the environment / registry for PATH state.
///
/// List mode uses the expanded values (<see cref="ProcessPath"/> etc.). Transform
/// and apply use the RAW registry values so %VAR% references and the
/// REG_EXPAND_SZ value type survive a round-trip.
/// </summary>
static class PathStore
{
    const string MachineSubKey =
        @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment";

    // The User PATH lives in HKCU\Environment. Tests may redirect it to a
    // throwaway HKCU subkey via LISTPATH_TEST_HKCU_SUBKEY so apply can be
    // exercised end-to-end without touching the real PATH. Unset in normal use.
    static string UserSubKey =>
        Environment.GetEnvironmentVariable("LISTPATH_TEST_HKCU_SUBKEY") is { Length: > 0 } o
            ? o
            : "Environment";

    // ---- expanded values (list view / scope tagging) ------------------------

    public static string ProcessPath =>
        Environment.GetEnvironmentVariable("PATH") ?? string.Empty;

    public static string MachinePath =>
        Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine) ?? string.Empty;

    public static string UserPath =>
        Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? string.Empty;

    public static string Label(PathTarget target) =>
        target == PathTarget.Machine ? "system (Machine) PATH" : "User PATH";

    public static bool IsElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>
    /// Tags each process-PATH entry with the scope that backs it. The Machine and
    /// User PATHs supply a fixed number of occurrences per normalized key; entries
    /// are walked in order and each registry-backed occurrence is "consumed".
    /// Surplus occurrences (more than the registry accounts for) are session-
    /// injected — e.g. a shell prepending its own dir — and tagged Unknown.
    /// </summary>
    public static void TagScopes(IEnumerable<PathEntry> entries, string machinePath, string userPath)
    {
        var machine = CountKeys(machinePath);
        var user = CountKeys(userPath);
        var consumed = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in entries)
        {
            if (entry.NormalizedKey is not { } key)
                continue;

            var inMachine = machine.GetValueOrDefault(key);
            var inUser = user.GetValueOrDefault(key);
            var used = consumed.GetValueOrDefault(key);

            entry.Scope = used < inMachine + inUser
                ? (inMachine > 0, inUser > 0) switch
                {
                    (true, true)  => PathScope.Both,
                    (true, false) => PathScope.Machine,
                    _             => PathScope.User,
                }
                : PathScope.Unknown;   // surplus occurrence = session-injected

            consumed[key] = used + 1;
        }
    }

    static Dictionary<string, int> CountKeys(string rawPath)
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in PathInspector.NormalizedKeys(rawPath))
            counts[key] = counts.GetValueOrDefault(key) + 1;
        return counts;
    }

    // ---- raw registry access (transform / apply) ----------------------------

    /// <summary>Raw, unexpanded PATH value from the registry (keeps %VAR% intact).</summary>
    public static string ReadRaw(PathTarget target)
    {
        using var key = OpenKey(target, writable: false);
        return key?.GetValue("Path", string.Empty,
            RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? string.Empty;
    }

    /// <summary>
    /// Backs up the old raw value, then writes the new value as REG_EXPAND_SZ so
    /// %VAR% references and the value type are preserved. Returns the backup path.
    /// Writing Machine requires elevation (callers pre-flight this).
    /// </summary>
    public static string Apply(PathTarget target, string oldRaw, string newRaw)
    {
        var backup = WriteBackup(target, oldRaw);
        using var key = OpenKey(target, writable: true)
            ?? throw new InvalidOperationException("Environment registry key not found.");
        key.SetValue("Path", newRaw, RegistryValueKind.ExpandString);
        BroadcastEnvironmentChange();
        return backup;
    }

    const int HwndBroadcast = 0xffff;
    const uint WmSettingChange = 0x001A;
    const uint SmtoAbortIfHung = 0x0002;

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(
        IntPtr hWnd, uint msg, IntPtr wParam, string lParam,
        uint flags, uint timeoutMs, out IntPtr result);

    /// <summary>
    /// Notifies the shell that the environment changed so newly-launched processes
    /// pick up the new PATH without a reboot. Best-effort: already-running shells
    /// keep their cached copy. Failures here must not fail the apply.
    /// </summary>
    static void BroadcastEnvironmentChange()
    {
        try
        {
            SendMessageTimeout((IntPtr)HwndBroadcast, WmSettingChange, IntPtr.Zero,
                "Environment", SmtoAbortIfHung, 5000, out _);
        }
        catch
        {
            // Non-fatal; the value is already written.
        }
    }

    static RegistryKey? OpenKey(PathTarget target, bool writable) => target switch
    {
        PathTarget.User    => Registry.CurrentUser.OpenSubKey(UserSubKey, writable),
        PathTarget.Machine => Registry.LocalMachine.OpenSubKey(MachineSubKey, writable),
        _                  => null,
    };

    static string WriteBackup(PathTarget target, string oldValue)
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".listpath-backups");
        Directory.CreateDirectory(dir);

        var file = Path.Combine(dir, $"{target}-PATH-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        File.WriteAllText(file, oldValue);
        return file;
    }
}

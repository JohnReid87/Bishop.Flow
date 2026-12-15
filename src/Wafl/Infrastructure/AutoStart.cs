using System.Diagnostics.CodeAnalysis;
using System.IO;
using Microsoft.Win32;
using Serilog;

namespace Wafl.Infrastructure;

/// <summary>The current user's Windows Run key, where apps register to start at sign-in.</summary>
internal interface IRunKey
{
    string? Get(string name);

    void Set(string name, string value);

    void Delete(string name);
}

/// <summary>
/// Starts the app when the user signs in, through an entry in the per-user Run key pointing at this
/// exe. Kept in step with the <c>StartWithWindows</c> setting at startup and on every save, so it
/// follows the exe if the install moves, and removed on uninstall (Velopack's uninstall hook).
/// </summary>
internal sealed class AutoStart(IRunKey runKey, string exePath)
{
    /// <summary>The Run key value's name.</summary>
    internal const string ValueName = "Wafl";

    /// <summary>The entry's name when the app was called Bishop Flow; removed so it can't start a stale copy.</summary>
    internal const string LegacyValueName = "Bishop.Flow";

    /// <summary>The Run key entry for the current user and this exe.</summary>
    [ExcludeFromCodeCoverage]
    public static AutoStart ForCurrentUser() =>
        new(new RegistryRunKey(), Environment.ProcessPath ?? throw new InvalidOperationException("No process path"));

    /// <summary>The command the entry holds: the exe's path, quoted.</summary>
    internal string Command => $"\"{exePath}\"";

    /// <summary>Adds, updates or removes the entry to match <paramref name="enabled"/>. Never throws.</summary>
    public void Apply(bool enabled)
    {
        try
        {
            string? current = runKey.Get(ValueName);
            if (enabled && current != Command)
            {
                runKey.Set(ValueName, Command);
                Log.Information("Start with Windows on ({Command})", Command);
            }
            else if (!enabled && current is not null)
            {
                runKey.Delete(ValueName);
                Log.Information("Start with Windows off");
            }

            if (runKey.Get(LegacyValueName) is not null)
            {
                runKey.Delete(LegacyValueName);
                Log.Information("Removed the old Bishop Flow start-up entry");
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Warning(ex, "Could not update the Start with Windows entry");
        }
    }

    [ExcludeFromCodeCoverage]
    private sealed class RegistryRunKey : IRunKey
    {
        private const string Path = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public string? Get(string name)
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(Path);
            return key?.GetValue(name) as string;
        }

        public void Set(string name, string value)
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(Path);
            key.SetValue(name, value);
        }

        public void Delete(string name)
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(Path, writable: true);
            key?.DeleteValue(name, throwOnMissingValue: false);
        }
    }
}

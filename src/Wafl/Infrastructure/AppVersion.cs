using System.Reflection;

namespace Wafl.Infrastructure;

/// <summary>
/// The running build's version, as shown after the app name in the tray menu and logged at startup.
/// pack.ps1 stamps a release's version from its tag (e.g. <c>0.1.1</c>); install.ps1 stamps
/// <c>git describe</c>, so a build past a tag reads e.g. <c>0.1.1-2-g3ad0900</c>.
/// </summary>
internal static class AppVersion
{
    /// <summary>This build's version, e.g. "0.1.1".</summary>
    public static string Current { get; } = Format(
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    /// <summary>
    /// The version for display: the SDK appends "+" and the full commit hash to the informational
    /// version, which is noise next to the app name, so that's dropped.
    /// </summary>
    internal static string Format(string? informationalVersion)
    {
        if (string.IsNullOrWhiteSpace(informationalVersion))
        {
            return "unknown";
        }

        int metadata = informationalVersion.IndexOf('+');
        return metadata < 0 ? informationalVersion : informationalVersion[..metadata];
    }
}

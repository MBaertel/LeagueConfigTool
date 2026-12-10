using System.Globalization;

namespace LeagueCfg.Core;

public static class Display
{
    /// <summary>Profile-internal paths use '/'; show them the Windows way.</summary>
    public static string Path(string relativePath) => relativePath.Replace('/', '\\');

    public static string Time(DateTime utc) =>
        utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}

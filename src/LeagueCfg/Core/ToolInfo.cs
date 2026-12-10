using System.Reflection;

namespace LeagueCfg.Core;

public static class ToolInfo
{
    public static string Version { get; } =
        (typeof(ToolInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
         ?? typeof(ToolInfo).Assembly.GetName().Version?.ToString(3)
         ?? "0.0.0").Split('+')[0];

    public static Version ParsedVersion => System.Version.TryParse(Version.Split('-')[0], out var v) ? v : new Version(0, 0, 0);
}

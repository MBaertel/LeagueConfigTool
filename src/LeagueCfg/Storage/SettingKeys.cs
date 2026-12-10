using System.Globalization;
using LeagueCfg.Core;

namespace LeagueCfg.Storage;

/// <summary>The keys accepted by get/set (SPEC §4). storagePath is handled by the command itself.</summary>
public static class SettingKeys
{
    public const string StoragePath = "storagePath";
    public const string CloudPassword = "cloud.password";

    public sealed record Key(string Name, Func<Settings, string?> Get, Action<Settings, string?> Set, bool Secret = false);

    public static readonly string[] Providers = ["none", "onedrive", "ftps", "sftp"];

    public static readonly IReadOnlyList<Key> All =
    [
        new("leaguePath", s => s.LeaguePath, (s, v) => s.LeaguePath = v),
        new("exportPath", s => s.ExportPath, (s, v) => s.ExportPath = v),
        new("cloud.provider", s => s.Cloud.Provider, (s, v) =>
        {
            var p = (v ?? "none").ToLowerInvariant();
            if (!Providers.Contains(p))
                throw new LeagueCfgException(ExitCode.InvalidArguments, $"cloud.provider must be one of: {string.Join(", ", Providers)}.");
            s.Cloud.Provider = p;
        }),
        new("cloud.path", s => s.Cloud.Path, (s, v) => s.Cloud.Path = v),
        new("cloud.host", s => s.Cloud.Host, (s, v) => s.Cloud.Host = v),
        new("cloud.port", s => s.Cloud.Port?.ToString(CultureInfo.InvariantCulture), (s, v) =>
        {
            if (v == null) { s.Cloud.Port = null; return; }
            if (!int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
                throw new LeagueCfgException(ExitCode.InvalidArguments, "cloud.port must be a number between 1 and 65535.");
            s.Cloud.Port = port;
        }),
        new("cloud.user", s => s.Cloud.User, (s, v) => s.Cloud.User = v),
        new(CloudPassword, s => s.Cloud.Password, (s, v) => s.Cloud.Password = v == null ? null : Secrets.Protect(v), Secret: true),
        new("cloud.sftpHostKey", s => s.Cloud.SftpHostKey, (s, v) => s.Cloud.SftpHostKey = v),
    ];

    public static Key Find(string name) =>
        All.FirstOrDefault(k => string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase))
        ?? throw new LeagueCfgException(ExitCode.InvalidArguments,
            $"Unknown setting \"{name}\". Known settings: {StoragePath}, {string.Join(", ", All.Select(k => k.Name))}.");
}

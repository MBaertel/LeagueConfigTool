using LeagueCfg.Core;

namespace LeagueCfg.Storage;

public sealed class CloudSettings
{
    public string Provider { get; set; } = "none";
    public string? Path { get; set; }
    public string? Host { get; set; }
    public int? Port { get; set; }
    public string? User { get; set; }

    /// <summary>DPAPI-protected, base64.</summary>
    public string? Password { get; set; }

    public string? SftpHostKey { get; set; }
}

/// <summary>settings.json (SPEC §4). storagePath is not stored here; it lives in location.json.</summary>
public sealed class Settings
{
    public string? LeaguePath { get; set; }
    public string? ExportPath { get; set; }
    public CloudSettings Cloud { get; set; } = new();

    public static string Expand(string path) => Environment.ExpandEnvironmentVariables(path);

    public string EffectiveExportPath =>
        string.IsNullOrWhiteSpace(ExportPath)
            ? Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
            : Expand(ExportPath);

    public string? CloudPassword() =>
        string.IsNullOrEmpty(Cloud.Password) ? null : Secrets.Unprotect(Cloud.Password);
}

public sealed class SettingsStore(StoragePaths paths)
{
    public Settings Load()
    {
        if (!File.Exists(paths.SettingsFile)) return new Settings();
        try
        {
            var s = Json.Deserialize<Settings>(File.ReadAllText(paths.SettingsFile)) ?? new Settings();
            s.Cloud ??= new CloudSettings();
            return s;
        }
        catch (System.Text.Json.JsonException ex)
        {
            throw new LeagueCfgException(ExitCode.GeneralError, $"Settings file is damaged: {paths.SettingsFile} ({ex.Message})", ex);
        }
    }

    public void Save(Settings settings) => AtomicFile.WriteAllText(paths.SettingsFile, Json.Serialize(settings));
}

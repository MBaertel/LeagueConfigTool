namespace LeagueCfg.Storage;

/// <summary>Layout of the storage root (SPEC §4).</summary>
public sealed class StoragePaths(string root)
{
    public string Root { get; } = Path.GetFullPath(root);
    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string StateFile => Path.Combine(Root, "state.json");
    public string ProfilesDir => Path.Combine(Root, "profiles");
    public string BackupsDir => Path.Combine(Root, "backups");
    public string LogsDir => Path.Combine(Root, "logs");

    public string ProfileZip(string name) => Path.Combine(ProfilesDir, name + ".zip");

    public string BackupDir(string? profile) => Path.Combine(BackupsDir, profile ?? Core.ProfileName.NoneFolder);
}

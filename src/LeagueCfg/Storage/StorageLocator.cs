using LeagueCfg.Core;

namespace LeagueCfg.Storage;

/// <summary>
/// Finds the storage root via %LOCALAPPDATA%\leaguecfg\location.json, which always exists (SPEC §4).
/// The LEAGUECFG_HOME environment variable overrides the folder that holds location.json (for testing).
/// </summary>
public static class StorageLocator
{
    public const string HomeOverrideVariable = "LEAGUECFG_HOME";

    private sealed class Location
    {
        public string? StorageRoot { get; set; }
    }

    public static string LocationDir
    {
        get
        {
            var overrideDir = Environment.GetEnvironmentVariable(HomeOverrideVariable);
            return string.IsNullOrWhiteSpace(overrideDir)
                ? DefaultRoot
                : Path.GetFullPath(Environment.ExpandEnvironmentVariables(overrideDir));
        }
    }

    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "leaguecfg");

    public static string LocationFile => Path.Combine(LocationDir, "location.json");

    public static StoragePaths Resolve()
    {
        string? root = null;
        try
        {
            if (File.Exists(LocationFile))
                root = Json.Deserialize<Location>(File.ReadAllText(LocationFile))?.StorageRoot;
        }
        catch (System.Text.Json.JsonException)
        {
            root = null; // damaged: fall back to the default and rewrite it
        }

        if (string.IsNullOrWhiteSpace(root))
        {
            root = LocationDir;
            SetRoot(root);
        }
        return new StoragePaths(Environment.ExpandEnvironmentVariables(root));
    }

    public static void SetRoot(string root) =>
        AtomicFile.WriteAllText(LocationFile, Json.Serialize(new Location { StorageRoot = root }));
}

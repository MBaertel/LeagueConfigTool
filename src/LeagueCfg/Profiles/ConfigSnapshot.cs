using LeagueCfg.Core;

namespace LeagueCfg.Profiles;

/// <summary>
/// The files of a Config folder held in memory, keyed by relative path with '/' separators.
/// The whole folder is a few hundred KB, so reading it fully keeps hashing and copying consistent.
/// </summary>
public sealed class ConfigSnapshot
{
    public const string PersistedSettings = "PersistedSettings.json";
    public const string GameCfg = "game.cfg";
    public const string InputIni = "input.ini";

    /// <summary>Suffix of temp files the switch writes next to live files; never part of a snapshot.</summary>
    public const string TempSuffix = ".leaguecfg.tmp";

    private readonly Dictionary<string, byte[]> _files;
    private readonly Dictionary<string, string> _hashes = new(StringComparer.OrdinalIgnoreCase);

    public ConfigSnapshot(IEnumerable<KeyValuePair<string, byte[]>> files)
    {
        _files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in files) _files[NormalizePath(k)] = v;
    }

    public IEnumerable<string> Paths => _files.Keys.Order(StringComparer.OrdinalIgnoreCase);

    public int Count => _files.Count;

    public bool Contains(string path) => _files.ContainsKey(path);

    public byte[] this[string path] => _files[path];

    public string Hash(string path)
    {
        if (!_hashes.TryGetValue(path, out var h))
            _hashes[path] = h = Hashing.Sha256(_files[path]);
        return h;
    }

    public static bool IsPersistedSettings(string path) =>
        string.Equals(path, PersistedSettings, StringComparison.OrdinalIgnoreCase);

    /// <summary>Hashes of every file except PersistedSettings.json, for drift detection (SPEC §6).</summary>
    public Dictionary<string, string> TrackedHashes() =>
        Paths.Where(p => !IsPersistedSettings(p))
             .ToDictionary(p => p, Hash, StringComparer.OrdinalIgnoreCase);

    /// <summary>game.cfg [General] CfgVersion, or null.</summary>
    public string? CfgVersion()
    {
        if (!_files.TryGetValue(GameCfg, out var bytes)) return null;
        return Diff.IniDocument.Parse(bytes).Get("General", "CfgVersion");
    }

    public static string NormalizePath(string path) => path.Replace('\\', '/').TrimStart('/');

    /// <summary>Reads every file under a live Config folder.</summary>
    public static ConfigSnapshot ReadFolder(string configDir)
    {
        if (!Directory.Exists(configDir))
            throw new LeagueCfgException(ExitCode.GeneralError, $"Config folder not found: {configDir}");

        var files = new List<KeyValuePair<string, byte[]>>();
        foreach (var full in Directory.EnumerateFiles(configDir, "*", SearchOption.AllDirectories))
        {
            if (full.EndsWith(TempSuffix, StringComparison.OrdinalIgnoreCase)) continue;
            var rel = NormalizePath(Path.GetRelativePath(configDir, full));
            files.Add(new(rel, ReadShared(full, rel)));
        }
        return new ConfigSnapshot(files);
    }

    private static byte[] ReadShared(string full, string rel)
    {
        try
        {
            using var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var ms = new MemoryStream();
            fs.CopyTo(ms);
            return ms.ToArray();
        }
        catch (IOException ex)
        {
            throw new LeagueCfgException(ExitCode.GeneralError,
                $"Cannot read {Display.Path(rel)}: {ex.Message} Close League and try again.", ex);
        }
    }
}

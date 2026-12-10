using System.Globalization;
using LeagueCfg.Profiles;

namespace LeagueCfg.Diff;

public enum FileStatus { Unchanged, Changed, Added }

public enum KeyChangeKind { Changed, Added, Removed }

/// <param name="Old">Live value (null when the key is added).</param>
/// <param name="New">Profile value (null when the key is removed).</param>
public sealed record KeyChange(KeyChangeKind Kind, string Section, string Key, string? Old, string? New);

/// <param name="KeyChanges">Only for game.cfg and input.ini; null for other files.</param>
public sealed record FileDiff(string Path, FileStatus Status, IReadOnlyList<KeyChange>? KeyChanges);

public sealed record DiffResult(
    IReadOnlyList<FileDiff> Files,
    IReadOnlyList<string> LiveOnly,
    string? ProfileCfgVersion,
    string? LiveCfgVersion)
{
    public IEnumerable<FileDiff> ToWrite => Files.Where(f => f.Status != FileStatus.Unchanged);

    public bool HasChanges => ToWrite.Any();

    public bool PatchMismatch =>
        ProfileCfgVersion != null && LiveCfgVersion != null && ProfileCfgVersion != LiveCfgVersion;
}

/// <summary>Compares a profile ("target") with the live config (SPEC §5 step 3). PersistedSettings.json is excluded.</summary>
public static class ConfigDiff
{
    private static readonly string[] IniFiles = [ConfigSnapshot.GameCfg, ConfigSnapshot.InputIni];

    public static DiffResult Compute(ConfigSnapshot profile, ConfigSnapshot live)
    {
        var files = new List<FileDiff>();
        foreach (var path in profile.Paths)
        {
            if (ConfigSnapshot.IsPersistedSettings(path)) continue;
            if (!live.Contains(path))
            {
                files.Add(new FileDiff(path, FileStatus.Added, null));
                continue;
            }
            if (profile.Hash(path) == live.Hash(path))
            {
                files.Add(new FileDiff(path, FileStatus.Unchanged, null));
                continue;
            }
            var keys = IniFiles.Contains(path, StringComparer.OrdinalIgnoreCase)
                ? DiffIni(IniDocument.Parse(live[path]), IniDocument.Parse(profile[path]))
                : null;
            files.Add(new FileDiff(path, FileStatus.Changed, keys));
        }

        var liveOnly = live.Paths
            .Where(p => !profile.Contains(p) && !ConfigSnapshot.IsPersistedSettings(p))
            .ToList();

        return new DiffResult(files, liveOnly, profile.CfgVersion(), live.CfgVersion());
    }

    /// <summary>
    /// Key-level diff. Keys are matched by (section, key, occurrence) so duplicate keys line up.
    /// Values that are equal as invariant-culture numbers (0.5 vs 0.5000) count as unchanged.
    /// </summary>
    public static IReadOnlyList<KeyChange> DiffIni(IniDocument oldDoc, IniDocument newDoc)
    {
        var (oldOrder, oldMap) = Index(oldDoc);
        var (newOrder, newMap) = Index(newDoc);
        var changes = new List<KeyChange>();

        foreach (var (id, n) in newOrder)
        {
            if (!oldMap.TryGetValue(id, out var o))
                changes.Add(new KeyChange(KeyChangeKind.Added, n.Section, n.Key, null, n.Value));
            else if (!ValuesEqual(o.Value, n.Value))
                changes.Add(new KeyChange(KeyChangeKind.Changed, n.Section, n.Key, o.Value, n.Value));
        }
        foreach (var (id, o) in oldOrder)
        {
            if (!newMap.ContainsKey(id))
                changes.Add(new KeyChange(KeyChangeKind.Removed, o.Section, o.Key, o.Value, null));
        }
        return changes;
    }

    internal static bool ValuesEqual(string a, string b)
    {
        if (a == b) return true;
        const NumberStyles style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        return double.TryParse(a, style, CultureInfo.InvariantCulture, out var x)
            && double.TryParse(b, style, CultureInfo.InvariantCulture, out var y)
            && x.Equals(y);
    }

    private static (List<((string, string, int) Id, IniEntry Entry)> Order, Dictionary<(string, string, int), IniEntry> Map) Index(IniDocument doc)
    {
        var counts = new Dictionary<(string, string), int>();
        var order = new List<((string, string, int), IniEntry)>();
        var map = new Dictionary<(string, string, int), IniEntry>();
        foreach (var e in doc.Entries)
        {
            counts.TryGetValue((e.Section, e.Key), out var n);
            counts[(e.Section, e.Key)] = n + 1;
            var id = (e.Section, e.Key, n);
            order.Add((id, e));
            map[id] = e;
        }
        return (order, map);
    }
}

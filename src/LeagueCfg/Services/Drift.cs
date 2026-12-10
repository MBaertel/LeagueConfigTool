using LeagueCfg.Core;
using LeagueCfg.Profiles;
using LeagueCfg.Storage;

namespace LeagueCfg.Services;

/// <summary>Active profile drift detection (SPEC §6).</summary>
public static class Drift
{
    /// <summary>Files whose live hash differs from the hashes recorded at the last switch/create.</summary>
    public static IReadOnlyList<string> ModifiedFiles(State state, ConfigSnapshot live)
    {
        var current = live.TrackedHashes();
        var modified = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, hash) in current)
            if (!state.FileHashes.TryGetValue(path, out var h) || !string.Equals(h, hash, StringComparison.OrdinalIgnoreCase))
                modified.Add(path);
        foreach (var path in state.FileHashes.Keys)
            if (!current.ContainsKey(path) && !ConfigSnapshot.IsPersistedSettings(path))
                modified.Add(path);
        return modified.ToList();
    }

    /// <summary>"Ranked (unchanged)", "Ranked (modified since switch: game.cfg)", or "none".</summary>
    public static string Describe(State state, ConfigSnapshot? live)
    {
        if (state.ActiveProfile == null) return "none";
        var restored = state.RestoredFromBackup != null ? $" (restored from backup {state.RestoredFromBackup})" : "";
        if (live == null) return $"{state.ActiveProfile}{restored} (League config not found; drift unknown)";
        var modified = ModifiedFiles(state, live);
        return modified.Count == 0
            ? $"{state.ActiveProfile}{restored} (unchanged)"
            : $"{state.ActiveProfile}{restored} (modified since switch: {string.Join(", ", modified.Select(Display.Path))})";
    }

    public static State Snapshot(string? activeProfile, ConfigSnapshot live, DateTime now, string? restoredFromBackup = null) => new()
    {
        ActiveProfile = activeProfile,
        SwitchedAt = now,
        FileHashes = live.TrackedHashes(),
        RestoredFromBackup = restoredFromBackup,
    };
}

using LeagueCfg.Core;

namespace LeagueCfg.Storage;

/// <summary>state.json (SPEC §6).</summary>
public sealed class State
{
    public string? ActiveProfile { get; set; }
    public DateTime? SwitchedAt { get; set; }
    public Dictionary<string, string> FileHashes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Set when the live config came from a safety backup: the backup's timestamp label.</summary>
    public string? RestoredFromBackup { get; set; }
}

public sealed class StateStore(StoragePaths paths)
{
    public State Load()
    {
        if (!File.Exists(paths.StateFile)) return new State();
        try
        {
            var s = Json.Deserialize<State>(File.ReadAllText(paths.StateFile)) ?? new State();
            s.FileHashes = new Dictionary<string, string>(s.FileHashes ?? [], StringComparer.OrdinalIgnoreCase);
            return s;
        }
        catch (System.Text.Json.JsonException)
        {
            // A damaged state file only loses the active marker; don't block the user.
            return new State();
        }
    }

    public void Save(State state) => AtomicFile.WriteAllText(paths.StateFile, Json.Serialize(state));
}

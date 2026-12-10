using LeagueCfg.Cli;
using LeagueCfg.Core;
using LeagueCfg.League;
using LeagueCfg.Logging;
using LeagueCfg.Profiles;
using LeagueCfg.Storage;

namespace LeagueCfg.Services;

/// <summary>Everything a command needs. Tests build one over temp folders with fakes.</summary>
public sealed class ToolContext(
    StoragePaths paths,
    Output output,
    IPrompter prompter,
    IProcessChecker processes,
    IClock clock,
    FileLogger log)
{
    private Settings? _settings;

    public StoragePaths Paths { get; } = paths;
    public Output Output { get; } = output;
    public IPrompter Prompter { get; } = prompter;
    public IProcessChecker Processes { get; } = processes;
    public IClock Clock { get; } = clock;
    public FileLogger Log { get; } = log;

    public SettingsStore SettingsStore => new(Paths);
    public StateStore States => new(Paths);
    public ProfileStore Profiles => new(Paths);
    public BackupStore Backups => new(Paths, Clock);

    public Settings Settings => _settings ??= SettingsStore.Load();

    public void SaveSettings()
    {
        if (_settings != null) SettingsStore.Save(_settings);
    }

    /// <summary>Overridable for tests; defaults to the real metadata file.</summary>
    public string? LeagueMetadataFile { get; init; }

    public LeaguePathResolver LeagueResolver => new(Settings.LeaguePath, LeagueMetadataFile);

    public LeagueInstall League() => LeagueResolver.Resolve();

    /// <summary>Asks; a "no" (or a non-interactive session) cancels the command with exit code 5.</summary>
    public void ConfirmOrCancel(string question)
    {
        if (!Prompter.Confirm(question)) throw LeagueCfgException.Cancelled();
    }

    public static ToolContext CreateDefault()
    {
        var paths = StorageLocator.Resolve();
        return new ToolContext(paths, Output.Console(), new ConsolePrompter(), new LeagueProcessChecker(),
            SystemClock.Instance, new FileLogger(paths.LogsDir));
    }
}

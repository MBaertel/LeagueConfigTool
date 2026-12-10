using LeagueCfg.Core;
using LeagueCfg.Diff;
using LeagueCfg.Profiles;
using LeagueCfg.Services;

namespace LeagueCfg.Switching;

/// <summary>switch / restore (SPEC §5 and §5a).</summary>
public sealed class SwitchService(ToolContext ctx)
{
    public const string ServerSyncReminder =
        "Note: when you log in, Riot's server sync may restore some game.cfg/input.ini settings (those listed in PersistedSettings.json).";

    /// <param name="backupIndex">null for a normal switch; otherwise the safety backup to load (1 = newest).</param>
    public ExitCode Run(string name, int? backupIndex, bool verbose)
    {
        EnsureLeagueClosed();
        var league = ctx.League();

        LoadedProfile target;
        string label;            // e.g. profile "Ranked"
        string? newActive;       // activeProfile after the switch
        ProfileEntry? entry = null;
        BackupInfo? backup = null;

        if (backupIndex is { } n)
        {
            string? folder = ProfileName.NameEquals(name, ProfileName.NoneFolder) ? null : ProfileName.Validate(name);
            folder = folder == null ? null : ctx.Profiles.Find(folder)?.Name ?? folder;
            backup = ctx.Backups.Get(folder, n);
            target = ProfileZip.Read(backup.ZipPath);
            label = $"safety backup {n} of \"{folder ?? ProfileName.NoneFolder}\" ({backup.DisplayTime})";
            newActive = folder;
        }
        else
        {
            ProfileName.Validate(name);
            entry = ctx.Profiles.Get(name);
            target = ProfileZip.Read(entry.ZipPath);
            label = $"profile \"{entry.Name}\"";
            newActive = entry.Name;
        }

        var live = ConfigSnapshot.ReadFolder(league.ConfigDir);
        var diff = ConfigDiff.Compute(target.Snapshot, live);

        if (diff.PatchMismatch)
            ctx.Output.Warn($"Profile was saved on patch {diff.ProfileCfgVersion}, live config is {diff.LiveCfgVersion}. Settings may be outdated.");

        // Step 4: live files the profile doesn't have are never touched; offer to add them.
        if (diff.LiveOnly.Count > 0)
        {
            var count = diff.LiveOnly.Count;
            ctx.Output.Warn($"{count} live file{(count == 1 ? " is" : "s are")} not in {label} and will be left as {(count == 1 ? "it is" : "they are")}:",
                diff.LiveOnly.Select(Display.Path));
            if (entry != null && ctx.Prompter.Confirm($"Add {(count == 1 ? "it" : "them")} to profile \"{entry.Name}\"? [y/N]"))
            {
                target = AddLiveFiles(entry, target, live, diff.LiveOnly);
                ctx.Output.Line($"Added {count} file{(count == 1 ? "" : "s")} to profile \"{entry.Name}\".");
            }
        }

        if (!diff.HasChanges)
        {
            ctx.Output.Line("Already up to date.");
            ctx.States.Save(Drift.Snapshot(newActive, live, ctx.Clock.UtcNow, backup?.DisplayTime));
            return ExitCode.Success;
        }

        ctx.Output.Line($"Changes to apply from {label}:");
        DiffRenderer.Render(diff, ctx.Output, verbose);

        CheckReadOnly(league.ConfigDir, diff);

        ctx.ConfirmOrCancel($"Overwrite your current League settings with {label}? [y/N]");

        // The user may have started League while the prompt was open.
        EnsureLeagueClosed();

        // Step 6: safety backup of the live config, filed under the profile being overwritten.
        var state = ctx.States.Load();
        var previous = state.ActiveProfile != null && ProfileName.GetError(state.ActiveProfile) == null ? state.ActiveProfile : null;
        BackupInfo safety;
        try
        {
            safety = ctx.Backups.Create(previous, live);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new LeagueCfgException(ExitCode.GeneralError, $"Safety backup failed: {ex.Message} Nothing was changed.", ex);
        }
        var backupFolder = previous ?? ProfileName.NoneFolder;
        ctx.Output.Line($"Safety backup saved: backups\\{backupFolder}\\{safety.Label}.zip");
        ctx.Log.Info($"safety backup {backupFolder}/{safety.Label}");

        // Step 7: write.
        var files = diff.ToWrite.Select(f => (f.Path, target.Snapshot[f.Path])).ToList();
        LiveConfigWriter.Write(league.ConfigDir, files,
            $"Undo with: leaguecfg switch \"{backupFolder}\" --backup 1");

        // Step 8: state and summary.
        var after = ConfigSnapshot.ReadFolder(league.ConfigDir);
        ctx.States.Save(Drift.Snapshot(newActive, after, ctx.Clock.UtcNow, backup?.DisplayTime));
        ctx.Log.Info($"switched to {(backup != null ? $"backup {backupIndex} of {newActive ?? ProfileName.NoneFolder}" : newActive)}, {files.Count} files written");

        ctx.Output.Line($"Switched to {label}: {files.Count} file{(files.Count == 1 ? "" : "s")} written.");
        ctx.Output.Line(ServerSyncReminder);
        return ExitCode.Success;
    }

    private void EnsureLeagueClosed()
    {
        var running = ctx.Processes.RunningLeagueProcesses();
        if (running.Count > 0)
            throw new LeagueCfgException(ExitCode.LeagueRunning,
                $"League is running ({string.Join(", ", running)}). Close the League client and try again.");
    }

    private LoadedProfile AddLiveFiles(ProfileEntry entry, LoadedProfile target, ConfigSnapshot live, IReadOnlyList<string> liveOnly)
    {
        var files = target.Snapshot.Paths.Select(p => new KeyValuePair<string, byte[]>(p, target.Snapshot[p]))
            .Concat(liveOnly.Select(p => new KeyValuePair<string, byte[]>(p, live[p])));
        var merged = new ConfigSnapshot(files);
        var manifest = Manifest.For(entry.Name, merged, target.Manifest.CreatedAt, ctx.Clock.UtcNow);
        ctx.Profiles.Save(entry.Name, manifest, merged);
        return new LoadedProfile(manifest, merged);
    }

    private static void CheckReadOnly(string configDir, DiffResult diff)
    {
        var readOnly = diff.ToWrite
            .Select(f => f.Path)
            .Where(p =>
            {
                var full = Path.Combine(configDir, p.Replace('/', '\\'));
                return File.Exists(full) && File.GetAttributes(full).HasFlag(FileAttributes.ReadOnly);
            })
            .ToList();
        if (readOnly.Count > 0)
        {
            throw new LeagueCfgException(ExitCode.GeneralError,
                "These files are read-only, so nothing was changed: " + string.Join(", ", readOnly.Select(Display.Path)) +
                ". Remove the read-only attribute (file Properties) and try again.");
        }
    }
}

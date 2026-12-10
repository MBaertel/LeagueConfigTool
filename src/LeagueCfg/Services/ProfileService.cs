using LeagueCfg.Core;
using LeagueCfg.Profiles;
using LeagueCfg.Storage;

namespace LeagueCfg.Services;

/// <summary>create, list, delete (local part), export, import (SPEC §2, §3, §5a).</summary>
public sealed class ProfileService(ToolContext ctx)
{
    public ExitCode Create(string name)
    {
        ProfileName.Validate(name);
        var running = ctx.Processes.RunningLeagueProcesses();
        if (running.Count > 0)
            ctx.Output.Warn($"League is running ({string.Join(", ", running)}); the config files may change while they are saved.");

        var league = ctx.League();
        var existing = ctx.Profiles.Find(name);
        var now = ctx.Clock.UtcNow;
        var createdAt = now;
        if (existing != null)
        {
            ctx.ConfirmOrCancel($"Profile \"{existing.Name}\" exists. Overwrite? [y/N]");
            try { createdAt = ProfileZip.ReadManifest(existing.ZipPath).CreatedAt; }
            catch (LeagueCfgException) { /* corrupt: overwrite with a fresh createdAt */ }
        }

        var live = ConfigSnapshot.ReadFolder(league.ConfigDir);
        var manifest = Manifest.For(name, live, createdAt, now);
        var entry = ctx.Profiles.Save(name, manifest, live);

        // The live config now equals this profile (SPEC §6).
        ctx.States.Save(Drift.Snapshot(entry.Name, live, now));

        ctx.Log.Info($"{(existing != null ? "updated" : "created")} profile {entry.Name} ({live.Count} files)");
        ctx.Output.Line($"{(existing != null ? "Updated" : "Created")} profile \"{entry.Name}\" ({live.Count} files, patch {manifest.CfgVersion ?? "unknown"}).");
        return ExitCode.Success;
    }

    public ExitCode List()
    {
        var state = ctx.States.Load();
        var profiles = ctx.Profiles.All();
        var backups = ctx.Backups;

        if (profiles.Count == 0)
        {
            ctx.Output.Line("No profiles yet. Create one with: leaguecfg create <name>");
        }
        else
        {
            var rows = new List<string[]> { new[] { "", "Name", "Created", "Updated", "Patch", "Backups" } };
            foreach (var p in profiles)
            {
                var marker = ProfileName.NameEquals(p.Name, state.ActiveProfile) ? "*" : "";
                var backupCount = backups.List(p.Name).Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                try
                {
                    var m = ProfileZip.ReadManifest(p.ZipPath);
                    rows.Add([marker, p.Name, Display.Time(m.CreatedAt), Display.Time(m.UpdatedAt), m.CfgVersion ?? "?", backupCount]);
                }
                catch (LeagueCfgException)
                {
                    rows.Add([marker, p.Name, "(corrupt)", "", "", backupCount]);
                }
            }
            WriteTable(rows);
        }

        ctx.Output.Line();
        ctx.Output.Line("Active: " + Drift.Describe(state, TryReadLive()));
        return ExitCode.Success;
    }

    public ExitCode ListBackups(string? name)
    {
        IEnumerable<string?> folders;
        if (name == null)
        {
            folders = ctx.Backups.Folders().Select(f => ProfileName.NameEquals(f, ProfileName.NoneFolder) ? null : f);
        }
        else
        {
            var folder = ProfileName.NameEquals(name, ProfileName.NoneFolder) ? null : ProfileName.Validate(name);
            folders = [folder];
        }

        var any = false;
        foreach (var folder in folders)
        {
            var list = ctx.Backups.List(folder);
            if (list.Count == 0) continue;
            any = true;
            ctx.Output.Line($"Safety backups of \"{folder ?? ProfileName.NoneFolder}\" (load with: leaguecfg switch \"{folder ?? ProfileName.NoneFolder}\" --backup <n>):");
            foreach (var b in list) ctx.Output.Line($"  {b.Index}  {b.DisplayTime}");
        }
        if (!any) ctx.Output.Line(name == null ? "No safety backups yet." : $"No safety backups for \"{name}\".");
        return ExitCode.Success;
    }

    /// <summary>Deletes a local profile, offers to delete its backups, and clears it as the active profile.</summary>
    public void DeleteLocal(ProfileEntry entry)
    {
        ctx.Profiles.Delete(entry);
        ctx.Output.Line($"Deleted profile \"{entry.Name}\".");
        ctx.Log.Info($"deleted profile {entry.Name}");

        var backupCount = ctx.Backups.List(entry.Name).Count;
        if (backupCount > 0 && ctx.Prompter.Confirm($"Also delete its {backupCount} safety backup{(backupCount == 1 ? "" : "s")}? [y/N]"))
        {
            ctx.Backups.DeleteAll(entry.Name);
            ctx.Output.Line("Deleted its safety backups.");
        }

        var state = ctx.States.Load();
        if (ProfileName.NameEquals(state.ActiveProfile, entry.Name))
            ctx.States.Save(new State());
    }

    public ExitCode Export(string name, string? outDir)
    {
        var entry = ctx.Profiles.Get(ProfileName.Validate(name));
        ProfileZip.Read(entry.ZipPath); // don't export a corrupt profile

        var dir = Path.GetFullPath(Settings.Expand(outDir ?? ctx.Settings.EffectiveExportPath));
        if (!Directory.Exists(dir))
            throw new LeagueCfgException(ExitCode.InvalidArguments, $"Folder not found: {dir}");
        var target = Path.Combine(dir, entry.Name + ".zip");
        if (File.Exists(target))
            ctx.ConfirmOrCancel($"{target} exists. Overwrite? [y/N]");

        File.Copy(entry.ZipPath, target, overwrite: true);
        ctx.Output.Line($"Exported profile \"{entry.Name}\" to {target}");
        ctx.Output.Line("Note: the zip contains your account ID (ItemSets.json, LeagueClientSettings.yaml). Share it only with people you trust.");
        return ExitCode.Success;
    }

    public ExitCode Import(string zipPath, string? nameOverride)
    {
        var full = Path.GetFullPath(Settings.Expand(zipPath));
        if (!File.Exists(full))
            throw new LeagueCfgException(ExitCode.InvalidArguments, $"File not found: {full}");

        var loaded = ProfileZip.Read(full);
        if (nameOverride == null && loaded.Manifest.Kind == Manifest.BackupKind)
            throw new LeagueCfgException(ExitCode.InvalidArguments, "This zip is a safety backup. Give it a profile name with --name <name>.");

        var name = nameOverride ?? loaded.Manifest.Name;
        if (string.IsNullOrEmpty(name)) name = Path.GetFileNameWithoutExtension(full);
        ProfileName.Validate(name);

        var existing = ctx.Profiles.Find(name);
        if (existing != null)
            ctx.ConfirmOrCancel($"Profile \"{existing.Name}\" exists. Overwrite? [y/N]");

        // Keep the zip's timestamps so "newer wins" still works across PCs.
        var entry = ctx.Profiles.Save(name, loaded.Manifest, loaded.Snapshot);
        ctx.Log.Info($"imported profile {entry.Name}");
        ctx.Output.Line($"Imported profile \"{entry.Name}\" ({loaded.Snapshot.Count} files, patch {loaded.Manifest.CfgVersion ?? "unknown"}).");
        ctx.Output.Line($"Apply it with: leaguecfg switch \"{entry.Name}\"");
        return ExitCode.Success;
    }

    public ExitCode Status()
    {
        var o = ctx.Output;
        o.Line($"leaguecfg {ToolInfo.Version}");

        ConfigSnapshot? live = null;
        try
        {
            var league = ctx.League();
            o.Line($"League path:    {league.Root} ({league.Source})");
            live = ConfigSnapshot.ReadFolder(league.ConfigDir);
        }
        catch (LeagueCfgException ex)
        {
            o.Line($"League path:    not found. {ex.Message}");
        }

        o.Line($"Storage:        {ctx.Paths.Root}");
        o.Line($"Active:         {Drift.Describe(ctx.States.Load(), live)}");

        var running = ctx.Processes.RunningLeagueProcesses();
        o.Line($"League running: {(running.Count == 0 ? "no" : "yes (" + string.Join(", ", running) + ")")}");

        var c = ctx.Settings.Cloud;
        var cloud = c.Provider switch
        {
            "onedrive" => $"onedrive ({c.Path ?? "no path set"})",
            "ftps" or "sftp" => $"{c.Provider} ({c.User ?? "?"}@{c.Host ?? "?"}{(c.Port != null ? ":" + c.Port : "")}{c.Path ?? "/"})",
            _ => "none",
        };
        o.Line($"Cloud:          {cloud}");
        return ExitCode.Success;
    }

    private ConfigSnapshot? TryReadLive()
    {
        try { return ConfigSnapshot.ReadFolder(ctx.League().ConfigDir); }
        catch (LeagueCfgException) { return null; }
    }

    private void WriteTable(List<string[]> rows)
    {
        var widths = Enumerable.Range(0, rows[0].Length).Select(i => rows.Max(r => r[i].Length)).ToArray();
        foreach (var r in rows)
            ctx.Output.Line(string.Join("  ", r.Select((cell, i) => cell.PadRight(widths[i]))).TrimEnd());
    }
}

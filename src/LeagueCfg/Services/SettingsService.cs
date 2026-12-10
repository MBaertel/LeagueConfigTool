using LeagueCfg.Core;
using LeagueCfg.Storage;

namespace LeagueCfg.Services;

/// <summary>get / set (SPEC §4), including moving the storage root.</summary>
public sealed class SettingsService(ToolContext ctx)
{
    public ExitCode Get(string? key)
    {
        if (key == null)
        {
            ctx.Output.Line($"{SettingKeys.StoragePath} = {ctx.Paths.Root}");
            foreach (var k in SettingKeys.All) ctx.Output.Line($"{k.Name} = {Show(k)}");
            return ExitCode.Success;
        }
        if (string.Equals(key, SettingKeys.StoragePath, StringComparison.OrdinalIgnoreCase))
        {
            ctx.Output.Line(ctx.Paths.Root);
            return ExitCode.Success;
        }
        ctx.Output.Line(Show(SettingKeys.Find(key)));
        return ExitCode.Success;
    }

    private string Show(SettingKeys.Key k)
    {
        var value = k.Get(ctx.Settings);
        if (k.Secret) return string.IsNullOrEmpty(value) ? "(not set)" : "***";
        if (!string.IsNullOrEmpty(value)) return value;
        return k.Name switch
        {
            "leaguePath" => $"(auto: {ctx.LeagueResolver.Candidate().Root})",
            "exportPath" => $"(default: {ctx.Settings.EffectiveExportPath})",
            _ => "(not set)",
        };
    }

    /// <param name="value">Null only for cloud.password, which is then read without echo. "" clears a setting.</param>
    public ExitCode Set(string key, string? value)
    {
        if (string.Equals(key, SettingKeys.StoragePath, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new LeagueCfgException(ExitCode.InvalidArguments, "Usage: leaguecfg set storagePath <folder>");
            return MoveStorage(value);
        }

        var k = SettingKeys.Find(key);
        if (value == null)
        {
            if (!k.Secret) throw new LeagueCfgException(ExitCode.InvalidArguments, $"Usage: leaguecfg set {k.Name} <value>");
            value = ctx.Prompter.ReadSecret("Password: ");
        }
        var newValue = value.Length == 0 ? null : value;

        var settings = ctx.Settings;
        var hostBefore = (settings.Cloud.Host, settings.Cloud.Port);
        k.Set(settings, newValue);

        // A different server has a different host key; don't keep the old pin.
        if (hostBefore != (settings.Cloud.Host, settings.Cloud.Port) && settings.Cloud.SftpHostKey != null)
        {
            settings.Cloud.SftpHostKey = null;
            ctx.Output.Line("Cleared cloud.sftpHostKey because the server changed.");
        }

        ctx.SaveSettings();
        ctx.Output.Line($"{k.Name} = {Show(k)}");
        return ExitCode.Success;
    }

    private static readonly string[] MovedFiles = ["settings.json", "state.json"];
    private static readonly string[] MovedDirs = ["profiles", "backups"];

    /// <summary>Copies settings, state, profiles and backups to the new root, verifies, switches, then deletes the old copies.</summary>
    public ExitCode MoveStorage(string newPath)
    {
        var from = ctx.Paths.Root;
        var to = Path.GetFullPath(Settings.Expand(newPath)).TrimEnd('\\');
        if (string.Equals(from.TrimEnd('\\'), to, StringComparison.OrdinalIgnoreCase))
        {
            ctx.Output.Line($"Storage is already at {to}.");
            return ExitCode.Success;
        }
        if (IsInside(to, from) || IsInside(from, to))
            throw new LeagueCfgException(ExitCode.InvalidArguments, "The new storage folder must not be inside the current one, or the other way round.");
        if (MovedFiles.Any(f => File.Exists(Path.Combine(to, f))) || MovedDirs.Any(d => Directory.Exists(Path.Combine(to, d))))
            throw new LeagueCfgException(ExitCode.GeneralError, $"{to} already contains leaguecfg data. Choose an empty folder.");

        Directory.CreateDirectory(to);
        var copied = new List<(string Source, string Target)>();
        foreach (var f in MovedFiles.Where(f => File.Exists(Path.Combine(from, f))))
            copied.Add((Path.Combine(from, f), Path.Combine(to, f)));
        foreach (var d in MovedDirs.Where(d => Directory.Exists(Path.Combine(from, d))))
            foreach (var file in Directory.EnumerateFiles(Path.Combine(from, d), "*", SearchOption.AllDirectories))
                copied.Add((file, Path.Combine(to, Path.GetRelativePath(from, file))));

        try
        {
            foreach (var (src, dst) in copied)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                File.Copy(src, dst, overwrite: false);
                if (Hashing.Sha256File(src) != Hashing.Sha256File(dst))
                    throw new IOException($"Verification failed for {dst}.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            foreach (var (_, dst) in copied) AtomicFile.TryDelete(dst);
            throw new LeagueCfgException(ExitCode.GeneralError, $"Moving the storage failed: {ex.Message} The storage stays at {from}.", ex);
        }

        StorageLocator.SetRoot(to);
        ctx.Log.Info($"storage moved to {to}");

        foreach (var f in MovedFiles) AtomicFile.TryDelete(Path.Combine(from, f));
        foreach (var d in MovedDirs)
        {
            try { if (Directory.Exists(Path.Combine(from, d))) Directory.Delete(Path.Combine(from, d), recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ctx.Output.Warn($"Could not delete the old {d} folder in {from}: {ex.Message}");
            }
        }

        ctx.Output.Line($"Storage moved to {to} ({copied.Count} files).");
        return ExitCode.Success;
    }

    private static bool IsInside(string path, string folder) =>
        path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
}

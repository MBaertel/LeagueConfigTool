using LeagueCfg.Core;
using LeagueCfg.Profiles;
using LeagueCfg.Services;

namespace LeagueCfg.Cloud;

/// <summary>push, pull, remote and remote delete with "newer wins" (SPEC §7). Safety backups are never uploaded.</summary>
public sealed class SyncService(ToolContext ctx, Func<ICloudProvider>? providerFactory = null)
{
    private ICloudProvider OpenProvider() => providerFactory?.Invoke() ?? CloudFactory.Create(ctx);

    public async Task<ExitCode> PushAsync(string name, CancellationToken ct)
    {
        var entry = ctx.Profiles.Get(ProfileName.Validate(name));
        var local = ProfileZip.Read(entry.ZipPath).Manifest;

        await using var cloud = OpenProvider();
        var remote = Find(await Guard(() => cloud.ListAsync(ct)), entry.Name);

        if (remote != null)
        {
            if (remote.ContentHash == local.ContentHash())
            {
                ctx.Output.Line("Already up to date.");
                return ExitCode.Success;
            }
            if (remote.UpdatedAt > local.UpdatedAt)
            {
                ctx.Output.Error($"Remote copy is newer ({Display.Time(remote.UpdatedAt)}); not uploaded.");
                return ExitCode.GeneralError;
            }
            if (remote.UpdatedAt == local.UpdatedAt)
            {
                ctx.Output.Error("Local and remote copies differ but have the same timestamp; not uploaded.");
                return ExitCode.GeneralError;
            }
        }

        await using (var fs = File.OpenRead(entry.ZipPath))
            await Guard(() => cloud.UploadAsync(remote?.Name ?? entry.Name, fs, ct));

        ctx.Log.Info($"pushed profile {entry.Name}");
        ctx.Output.Line($"Pushed profile \"{entry.Name}\" ({Display.Time(local.UpdatedAt)}).");
        return ExitCode.Success;
    }

    public async Task<ExitCode> PullAsync(string name, CancellationToken ct)
    {
        ProfileName.Validate(name);
        await using var cloud = OpenProvider();
        var remote = Find(await Guard(() => cloud.ListAsync(ct)), name)
            ?? throw new LeagueCfgException(ExitCode.ProfileNotFound, $"Profile \"{name}\" not found in the cloud folder.");

        var localEntry = ctx.Profiles.Find(name);
        if (localEntry != null)
        {
            Manifest? local = null;
            try { local = ProfileZip.ReadManifest(localEntry.ZipPath); }
            catch (LeagueCfgException) { /* corrupt local copy: replace it */ }

            if (local != null)
            {
                if (local.ContentHash() == remote.ContentHash)
                {
                    ctx.Output.Line("Already up to date.");
                    return ExitCode.Success;
                }
                if (local.UpdatedAt > remote.UpdatedAt)
                {
                    ctx.Output.Error($"Local copy is newer ({Display.Time(local.UpdatedAt)}); not downloaded.");
                    return ExitCode.GeneralError;
                }
                if (local.UpdatedAt == remote.UpdatedAt)
                {
                    ctx.Output.Error("Local and remote copies differ but have the same timestamp; not downloaded.");
                    return ExitCode.GeneralError;
                }
            }
        }

        byte[] data;
        await using (var stream = await Guard(() => cloud.DownloadAsync(remote.Name, ct)))
        using (var ms = new MemoryStream())
        {
            await stream.CopyToAsync(ms, ct);
            data = ms.ToArray();
        }

        // Untrusted input: verify paths and hashes before it becomes a local profile.
        var loaded = ProfileZip.Read(new MemoryStream(data), remote.Name + ".zip");
        if (loaded.Manifest.Kind == Manifest.BackupKind)
            throw new LeagueCfgException(ExitCode.GeneralError, $"{remote.Name}.zip in the cloud folder is a safety backup, not a profile.");

        var saved = ctx.Profiles.SaveRaw(localEntry?.Name ?? remote.Name, data);
        ctx.Log.Info($"pulled profile {saved.Name}");
        ctx.Output.Line($"Pulled profile \"{saved.Name}\" ({Display.Time(loaded.Manifest.UpdatedAt)}). Your live settings were not changed.");
        ctx.Output.Line($"Apply it with: leaguecfg switch \"{saved.Name}\"");
        return ExitCode.Success;
    }

    public async Task<ExitCode> RemoteAsync(CancellationToken ct)
    {
        await using var cloud = OpenProvider();
        var remote = await Guard(() => cloud.ListAsync(ct));
        var local = ctx.Profiles.All();

        var names = remote.Select(r => r.Name).Concat(local.Select(l => l.Name))
            .Distinct(ProfileName.Comparer).Order(ProfileName.Comparer).ToList();
        if (names.Count == 0)
        {
            ctx.Output.Line("No profiles in the cloud folder or locally.");
            return ExitCode.Success;
        }

        var rows = new List<string[]> { new[] { "Name", "Remote updated", "Local copy" } };
        foreach (var name in names)
        {
            var r = Find(remote, name);
            var l = local.FirstOrDefault(p => ProfileName.NameEquals(p.Name, name));
            Manifest? lm = null;
            if (l != null)
            {
                try { lm = ProfileZip.ReadManifest(l.ZipPath); } catch (LeagueCfgException) { }
            }

            string status;
            if (r == null) status = "local only (not pushed)";
            else if (l == null) status = "none (remote only)";
            else if (lm == null) status = "corrupt";
            else if (lm.ContentHash() == r.ContentHash) status = "same";
            else if (lm.UpdatedAt > r.UpdatedAt) status = $"newer ({Display.Time(lm.UpdatedAt)})";
            else if (lm.UpdatedAt < r.UpdatedAt) status = $"older ({Display.Time(lm.UpdatedAt)})";
            else status = "different, same timestamp";

            rows.Add([r?.Name ?? l!.Name, r != null ? Display.Time(r.UpdatedAt) : "-", status]);
        }

        var widths = Enumerable.Range(0, 3).Select(i => rows.Max(x => x[i].Length)).ToArray();
        foreach (var row in rows)
            ctx.Output.Line(string.Join("  ", row.Select((c, i) => c.PadRight(widths[i]))).TrimEnd());
        return ExitCode.Success;
    }

    /// <summary>Deletes the cloud copy. Returns false if there is none.</summary>
    public async Task<bool> DeleteRemoteAsync(string name, CancellationToken ct)
    {
        await using var cloud = OpenProvider();
        var remote = Find(await Guard(() => cloud.ListAsync(ct)), name);
        if (remote == null) return false;
        await Guard(() => cloud.DeleteAsync(remote.Name, ct));
        ctx.Log.Info($"deleted remote profile {remote.Name}");
        return true;
    }

    private static RemoteProfile? Find(IReadOnlyList<RemoteProfile> list, string name) =>
        list.FirstOrDefault(r => ProfileName.NameEquals(r.Name, name));

    /// <summary>Maps provider failures (network, auth, path, I/O) to exit code 6.</summary>
    private static async Task<T> Guard<T>(Func<Task<T>> action)
    {
        try { return await action(); }
        catch (Exception ex) when (ex is not LeagueCfgException and not OperationCanceledException)
        {
            throw new LeagueCfgException(ExitCode.CloudError, $"Cloud error: {ex.Message}", ex);
        }
    }

    private static Task Guard(Func<Task> action) => Guard(async () => { await action(); return true; });
}

using LeagueCfg.Cloud;
using LeagueCfg.Core;

namespace LeagueCfg.Services;

/// <summary>delete &lt;name&gt; [--remote] (SPEC §2). --remote also works when only a cloud copy exists.</summary>
public sealed class DeleteService(ToolContext ctx, SyncService sync)
{
    public async Task<ExitCode> RunAsync(string name, bool remote, CancellationToken ct)
    {
        ProfileName.Validate(name);
        var entry = ctx.Profiles.Find(name);
        if (entry == null && !remote) throw LeagueCfgException.NotFound(name);

        var display = entry?.Name ?? name;
        var what = remote ? (entry != null ? "local and cloud copy" : "cloud copy") : "local copy";
        ctx.ConfirmOrCancel($"Delete profile \"{display}\" ({what})? [y/N]");

        // Cloud first: if it fails, nothing local has been deleted yet.
        if (remote)
        {
            if (await sync.DeleteRemoteAsync(name, ct))
                ctx.Output.Line($"Deleted the cloud copy of \"{display}\".");
            else if (entry == null)
                throw new LeagueCfgException(ExitCode.ProfileNotFound, $"Profile \"{name}\" not found locally or in the cloud folder.");
            else
                ctx.Output.Line($"There is no cloud copy of \"{display}\".");
        }

        if (entry != null) new ProfileService(ctx).DeleteLocal(entry);
        return ExitCode.Success;
    }
}

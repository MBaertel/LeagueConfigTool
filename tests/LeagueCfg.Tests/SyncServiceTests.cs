using LeagueCfg.Cloud;
using LeagueCfg.Core;
using LeagueCfg.Profiles;
using LeagueCfg.Services;

namespace LeagueCfg.Tests;

/// <summary>"Newer wins" rules, run against the folder (OneDrive) provider. Two TestEnvs act as two PCs.</summary>
public class SyncServiceTests : IDisposable
{
    private readonly TestEnv _pc1 = new();
    private readonly TestEnv _pc2 = new();
    private readonly string _cloud;

    public SyncServiceTests()
    {
        _cloud = Path.Combine(_pc1.Root, "OneDrive", "leaguecfg");
        Directory.CreateDirectory(_cloud);
    }

    public void Dispose()
    {
        _pc1.Dispose();
        _pc2.Dispose();
    }

    private SyncService Sync(TestEnv env) =>
        new(env.Ctx(), () => new IndexedCloudProvider(new FolderTransport(_cloud)));

    private Task<ExitCode> Push(TestEnv env, string name) => Sync(env).PushAsync(name, default);
    private Task<ExitCode> Pull(TestEnv env, string name) => Sync(env).PullAsync(name, default);

    [Fact]
    public async Task Push_then_pull_on_another_pc()
    {
        new ProfileService(_pc1.Ctx()).Create("Ranked");
        Assert.Equal(ExitCode.Success, await Push(_pc1, "Ranked"));
        Assert.True(File.Exists(Path.Combine(_cloud, "Ranked.zip")));
        Assert.True(File.Exists(Path.Combine(_cloud, IndexedCloudProvider.IndexFile)));
        Assert.Empty(Directory.GetFiles(_cloud, "*.uploading"));

        Assert.Equal(ExitCode.Success, await Pull(_pc2, "ranked"));
        Assert.Equal(
            File.ReadAllBytes(_pc1.Paths.ProfileZip("Ranked")),
            File.ReadAllBytes(_pc2.Paths.ProfileZip("Ranked"))); // stored unchanged
        Assert.Null(_pc2.Ctx().States.Load().ActiveProfile);     // live config untouched
    }

    [Fact]
    public async Task Same_content_is_already_up_to_date()
    {
        new ProfileService(_pc1.Ctx()).Create("Ranked");
        await Push(_pc1, "Ranked");
        Assert.Equal(ExitCode.Success, await Push(_pc1, "Ranked"));
        Assert.Contains("Already up to date", _pc1.Out.ToString());
    }

    [Fact]
    public async Task Newer_local_is_uploaded_and_newer_remote_is_refused()
    {
        new ProfileService(_pc1.Ctx()).Create("Ranked");
        await Push(_pc1, "Ranked");
        await Pull(_pc2, "Ranked");

        // PC2 changes and pushes a newer version.
        _pc2.Clock.Advance(TimeSpan.FromHours(1));
        _pc2.Write("game.cfg", TestEnv.GameCfg(width: 2560));
        _pc2.Prompter.Answer(true);
        new ProfileService(_pc2.Ctx()).Create("Ranked");
        Assert.Equal(ExitCode.Success, await Push(_pc2, "Ranked"));

        // PC1's older copy must not overwrite it.
        _pc1.Write("game.cfg", TestEnv.GameCfg(width: 1280));
        _pc1.Prompter.Answer(true);
        new ProfileService(_pc1.Ctx()).Create("Ranked"); // updatedAt = 20:00, older than PC2's 21:00
        Assert.Equal(ExitCode.GeneralError, await Push(_pc1, "Ranked"));
        Assert.Contains("Remote copy is newer", _pc1.Err.ToString());

        // Pulling brings PC2's version to PC1.
        Assert.Equal(ExitCode.Success, await Pull(_pc1, "Ranked"));
        var pulled = ProfileZip.Read(_pc1.Paths.ProfileZip("Ranked"));
        Assert.Contains("Width=2560", System.Text.Encoding.UTF8.GetString(pulled.Snapshot["game.cfg"]));

        // And pulling again is a no-op.
        Assert.Equal(ExitCode.Success, await Pull(_pc1, "Ranked"));
        Assert.Contains("Already up to date", _pc1.Out.ToString());
    }

    [Fact]
    public async Task Newer_local_copy_is_not_replaced_by_pull()
    {
        new ProfileService(_pc1.Ctx()).Create("Ranked");
        await Push(_pc1, "Ranked");
        _pc1.Clock.Advance(TimeSpan.FromHours(1));
        _pc1.Write("game.cfg", TestEnv.GameCfg(width: 1280));
        _pc1.Prompter.Answer(true);
        new ProfileService(_pc1.Ctx()).Create("Ranked");

        Assert.Equal(ExitCode.GeneralError, await Pull(_pc1, "Ranked"));
        Assert.Contains("Local copy is newer", _pc1.Err.ToString());
    }

    [Fact]
    public async Task Index_is_rebuilt_when_missing_or_damaged()
    {
        new ProfileService(_pc1.Ctx()).Create("A");
        new ProfileService(_pc1.Ctx()).Create("B");
        await Push(_pc1, "A");
        await Push(_pc1, "B");

        File.WriteAllText(Path.Combine(_cloud, IndexedCloudProvider.IndexFile), "{ not json");
        await using (var p = new IndexedCloudProvider(new FolderTransport(_cloud)))
            Assert.Equal(["A", "B"], (await p.ListAsync(default)).Select(r => r.Name));

        File.Delete(Path.Combine(_cloud, IndexedCloudProvider.IndexFile));
        await using (var p = new IndexedCloudProvider(new FolderTransport(_cloud)))
            Assert.Equal(2, (await p.ListAsync(default)).Count);
        Assert.True(File.Exists(Path.Combine(_cloud, IndexedCloudProvider.IndexFile)));
    }

    [Fact]
    public async Task Remote_lists_status_per_profile()
    {
        new ProfileService(_pc1.Ctx()).Create("Pushed");
        new ProfileService(_pc1.Ctx()).Create("LocalOnly");
        await Push(_pc1, "Pushed");
        await Sync(_pc1).RemoteAsync(default);
        var output = _pc1.Out.ToString();
        Assert.Contains("local only (not pushed)", output);
        Assert.Matches(@"Pushed\s+\S+ \S+\s+same", output);
    }

    [Fact]
    public async Task Delete_remote_works_for_remote_only_profiles()
    {
        new ProfileService(_pc1.Ctx()).Create("Ranked");
        await Push(_pc1, "Ranked");

        _pc2.Prompter.Answer(true);
        var code = await new DeleteService(_pc2.Ctx(), Sync(_pc2)).RunAsync("Ranked", remote: true, default);
        Assert.Equal(ExitCode.Success, code);
        Assert.False(File.Exists(Path.Combine(_cloud, "Ranked.zip")));
        Assert.True(File.Exists(_pc1.Paths.ProfileZip("Ranked"))); // other PC's local copy untouched
    }

    [Fact]
    public async Task Missing_cloud_folder_is_a_cloud_error()
    {
        new ProfileService(_pc1.Ctx()).Create("Ranked");
        var sync = new SyncService(_pc1.Ctx(), () => new IndexedCloudProvider(new FolderTransport(Path.Combine(_pc1.Root, "missing"))));
        var ex = await Assert.ThrowsAsync<LeagueCfgException>(() => sync.PushAsync("Ranked", default));
        Assert.Equal(ExitCode.CloudError, ex.Code);
    }

    [Fact]
    public async Task Unconfigured_provider_is_a_cloud_error()
    {
        new ProfileService(_pc1.Ctx()).Create("Ranked");
        var ex = await Assert.ThrowsAsync<LeagueCfgException>(() => new SyncService(_pc1.Ctx()).PushAsync("Ranked", default));
        Assert.Equal(ExitCode.CloudError, ex.Code);
    }
}

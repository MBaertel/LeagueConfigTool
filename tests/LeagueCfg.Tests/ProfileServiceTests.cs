using LeagueCfg.Core;
using LeagueCfg.Profiles;
using LeagueCfg.Services;

namespace LeagueCfg.Tests;

public class ProfileServiceTests : IDisposable
{
    private readonly TestEnv _env = new();
    public void Dispose() => _env.Dispose();

    [Fact]
    public void Create_saves_profile_and_marks_it_active_unchanged()
    {
        Assert.Equal(ExitCode.Success, new ProfileService(_env.Ctx()).Create("Ranked"));

        Assert.True(File.Exists(_env.Paths.ProfileZip("Ranked")));
        var state = _env.Ctx().States.Load();
        Assert.Equal("Ranked", state.ActiveProfile);
        Assert.DoesNotContain(state.FileHashes.Keys, k => k == "PersistedSettings.json");

        new ProfileService(_env.Ctx()).Status();
        Assert.Contains("Active:         Ranked (unchanged)", _env.Out.ToString());
    }

    [Fact]
    public void Drift_is_detected_but_persisted_settings_are_ignored()
    {
        new ProfileService(_env.Ctx()).Create("Ranked");
        _env.Write("PersistedSettings.json", "{\"changed\":true}");
        Assert.Equal("Ranked (unchanged)", Drift.Describe(_env.Ctx().States.Load(), ConfigSnapshot.ReadFolder(_env.ConfigDir)));

        _env.Write("game.cfg", TestEnv.GameCfg(width: 2560));
        _env.Write("brand-new.yaml", "x: 1");
        Assert.Equal("Ranked (modified since switch: brand-new.yaml, game.cfg)",
            Drift.Describe(_env.Ctx().States.Load(), ConfigSnapshot.ReadFolder(_env.ConfigDir)));
    }

    [Fact]
    public void Create_over_existing_keeps_createdAt_when_confirmed()
    {
        new ProfileService(_env.Ctx()).Create("Ranked");
        var created = ProfileZip.ReadManifest(_env.Paths.ProfileZip("Ranked")).CreatedAt;

        _env.Clock.Advance(TimeSpan.FromHours(1));
        _env.Prompter.Answer(true);
        new ProfileService(_env.Ctx()).Create("ranked"); // case-insensitive match

        var m = ProfileZip.ReadManifest(_env.Paths.ProfileZip("Ranked"));
        Assert.Equal(created, m.CreatedAt);
        Assert.Equal(created.AddHours(1), m.UpdatedAt);
        Assert.Equal("Ranked", m.Name);
        Assert.Single(Directory.GetFiles(_env.Paths.ProfilesDir));
    }

    [Fact]
    public void Create_over_existing_is_cancelled_on_no()
    {
        new ProfileService(_env.Ctx()).Create("Ranked");
        var ex = Assert.Throws<LeagueCfgException>(() => new ProfileService(_env.Ctx()).Create("Ranked"));
        Assert.Equal(ExitCode.Cancelled, ex.Code);
    }

    [Fact]
    public void Create_warns_but_works_while_league_runs()
    {
        _env.Processes.Running.Add("LeagueClient");
        Assert.Equal(ExitCode.Success, new ProfileService(_env.Ctx()).Create("Ranked"));
        Assert.Contains("League is running", _env.Err.ToString());
    }

    [Fact]
    public void Export_then_import_under_a_new_name()
    {
        new ProfileService(_env.Ctx()).Create("Ranked");
        var outDir = Path.Combine(_env.Root, "out");
        Directory.CreateDirectory(outDir);
        new ProfileService(_env.Ctx()).Export("ranked", outDir);
        var exported = Path.Combine(outDir, "Ranked.zip");
        Assert.True(File.Exists(exported));

        new ProfileService(_env.Ctx()).Import(exported, "Copy");
        var original = ProfileZip.ReadManifest(_env.Paths.ProfileZip("Ranked"));
        var copy = ProfileZip.ReadManifest(_env.Paths.ProfileZip("Copy"));
        Assert.Equal("Copy", copy.Name);
        Assert.Equal(original.ContentHash(), copy.ContentHash());
        Assert.Equal(original.UpdatedAt, copy.UpdatedAt);
    }

    [Fact]
    public async Task Delete_clears_active_profile_and_keeps_backups_by_default()
    {
        var ctx = _env.Ctx();
        new ProfileService(ctx).Create("Ranked");
        ctx.Backups.Create("Ranked", ConfigSnapshot.ReadFolder(_env.ConfigDir));

        _env.Prompter.Answer(true, false); // delete: yes; delete backups: no
        await new DeleteService(_env.Ctx(), new Cloud.SyncService(_env.Ctx())).RunAsync("Ranked", remote: false, default);

        Assert.False(File.Exists(_env.Paths.ProfileZip("Ranked")));
        Assert.Null(_env.Ctx().States.Load().ActiveProfile);
        Assert.Single(_env.Ctx().Backups.List("Ranked"));
    }

    [Fact]
    public async Task Delete_unknown_profile_is_not_found()
    {
        var ex = await Assert.ThrowsAsync<LeagueCfgException>(() =>
            new DeleteService(_env.Ctx(), new Cloud.SyncService(_env.Ctx())).RunAsync("Nope", false, default));
        Assert.Equal(ExitCode.ProfileNotFound, ex.Code);
    }
}

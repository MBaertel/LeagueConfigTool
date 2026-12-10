using LeagueCfg.Core;
using LeagueCfg.Profiles;
using LeagueCfg.Services;
using LeagueCfg.Switching;

namespace LeagueCfg.Tests;

public class SwitchServiceTests : IDisposable
{
    private readonly TestEnv _env = new();
    public void Dispose() => _env.Dispose();

    /// <summary>Profile A = width 1920, profile B = width 2560 (live and active after setup).</summary>
    private void SetupTwoProfiles()
    {
        new ProfileService(_env.Ctx()).Create("A");
        _env.Clock.Advance(TimeSpan.FromMinutes(1));
        _env.Write("game.cfg", TestEnv.GameCfg(width: 2560));
        _env.Write("input.ini", TestEnv.InputIni("[w]"));
        new ProfileService(_env.Ctx()).Create("B");
        _env.Clock.Advance(TimeSpan.FromMinutes(1));
    }

    private ExitCode Switch(string name, int? backup = null) => new SwitchService(_env.Ctx()).Run(name, backup, verbose: false);

    [Fact]
    public void Refuses_while_league_runs()
    {
        SetupTwoProfiles();
        _env.Processes.Running.Add("League of Legends");
        var ex = Assert.Throws<LeagueCfgException>(() => Switch("A"));
        Assert.Equal(ExitCode.LeagueRunning, ex.Code);
        Assert.Contains("Width=2560", _env.Read("game.cfg"));
    }

    [Fact]
    public void Unknown_profile_is_not_found()
    {
        var ex = Assert.Throws<LeagueCfgException>(() => Switch("Nope"));
        Assert.Equal(ExitCode.ProfileNotFound, ex.Code);
    }

    [Fact]
    public void Declining_changes_nothing_and_takes_no_backup()
    {
        SetupTwoProfiles();
        var ex = Assert.Throws<LeagueCfgException>(() => Switch("A"));
        Assert.Equal(ExitCode.Cancelled, ex.Code);
        Assert.Contains("Width=2560", _env.Read("game.cfg"));
        Assert.Empty(_env.Ctx().Backups.List("B"));
        Assert.Contains("[General] Width: 2560 → 1920", _env.Out.ToString());
    }

    [Fact]
    public void Switch_writes_files_backs_up_and_updates_state()
    {
        SetupTwoProfiles();
        _env.Write("PersistedSettings.json", "live-persisted");
        _env.Write("NewFeaturePreferences.yaml", "new: 1");

        _env.Prompter.Answer(false, true); // add live-only file: no; overwrite: yes
        Assert.Equal(ExitCode.Success, Switch("A"));

        Assert.Contains("Width=1920", _env.Read("game.cfg"));
        Assert.Contains("evtCastSpell1=[q]", _env.Read("input.ini"));
        Assert.Equal("live-persisted", _env.Read("PersistedSettings.json")); // never written
        Assert.Equal("new: 1", _env.Read("NewFeaturePreferences.yaml"));    // live-only: left alone
        Assert.Empty(Directory.GetFiles(_env.ConfigDir, "*" + ConfigSnapshot.TempSuffix, SearchOption.AllDirectories));

        // The safety backup holds the state being overwritten (B) and is filed under B.
        var backup = Assert.Single(_env.Ctx().Backups.List("B"));
        var content = ProfileZip.Read(backup.ZipPath);
        Assert.Equal(Manifest.BackupKind, content.Manifest.Kind);
        Assert.Equal("B", content.Manifest.SourceProfile);
        Assert.Contains("Width=2560", System.Text.Encoding.UTF8.GetString(content.Snapshot["game.cfg"]));

        var state = _env.Ctx().States.Load();
        Assert.Equal("A", state.ActiveProfile);
        Assert.Empty(Drift.ModifiedFiles(state, ConfigSnapshot.ReadFolder(_env.ConfigDir)));
        Assert.Contains("server sync", _env.Out.ToString());
        Assert.Contains("1 live file is not in profile \"A\"", _env.Err.ToString());
    }

    [Fact]
    public void Live_only_files_can_be_added_to_the_profile()
    {
        SetupTwoProfiles();
        _env.Write("NewFeaturePreferences.yaml", "new: 1");
        _env.Prompter.Answer(true, true);
        Switch("A");

        var profile = ProfileZip.Read(_env.Paths.ProfileZip("A"));
        Assert.True(profile.Snapshot.Contains("NewFeaturePreferences.yaml"));
        Assert.True(profile.Manifest.UpdatedAt > profile.Manifest.CreatedAt);
    }

    [Fact]
    public void Already_up_to_date_writes_nothing()
    {
        SetupTwoProfiles();
        Assert.Equal(ExitCode.Success, Switch("B"));
        Assert.Contains("Already up to date", _env.Out.ToString());
        Assert.Empty(_env.Prompter.Questions);
        Assert.Empty(_env.Ctx().Backups.Folders());
    }

    [Fact]
    public void Read_only_target_aborts_before_backup_and_write()
    {
        SetupTwoProfiles();
        File.SetAttributes(Path.Combine(_env.ConfigDir, "game.cfg"), FileAttributes.ReadOnly);
        _env.Prompter.Answer(true);

        var ex = Assert.Throws<LeagueCfgException>(() => Switch("A"));
        Assert.Contains("read-only", ex.Message);
        Assert.Contains("Width=2560", _env.Read("game.cfg"));
        Assert.Contains("[w]", _env.Read("input.ini"));
        Assert.Empty(_env.Ctx().Backups.Folders());
    }

    [Fact]
    public void Keeps_the_five_newest_backups()
    {
        SetupTwoProfiles();
        for (var i = 0; i < 7; i++)
        {
            _env.Prompter.Answer(true);
            Switch(i % 2 == 0 ? "A" : "B");
            _env.Clock.Advance(TimeSpan.FromMinutes(1));
        }
        // Switches alternate A,B,...: backups filed under B (4 times) and A (3 times).
        Assert.Equal(4, _env.Ctx().Backups.List("B").Count);
        for (var i = 0; i < 4; i++)
        {
            _env.Prompter.Answer(true);
            Switch(i % 2 == 0 ? "B" : "A"); // active is A after 7 switches
            _env.Clock.Advance(TimeSpan.FromMinutes(1));
        }
        Assert.Equal(BackupStore.Keep, _env.Ctx().Backups.List("A").Count);
        Assert.Equal(BackupStore.Keep, _env.Ctx().Backups.List("B").Count);
    }

    [Fact]
    public void Backups_in_the_same_second_get_unique_names_in_order()
    {
        var store = _env.Ctx().Backups;
        var live = ConfigSnapshot.ReadFolder(_env.ConfigDir);
        var first = store.Create("A", live);
        var second = store.Create("A", live);
        Assert.NotEqual(first.ZipPath, second.ZipPath);
        Assert.Equal(second.ZipPath, store.List("A")[0].ZipPath);
    }

    [Fact]
    public void Loading_a_backup_restores_it_and_can_itself_be_undone()
    {
        SetupTwoProfiles();
        _env.Prompter.Answer(true);
        Switch("A"); // backup of B-state under backups\B
        _env.Clock.Advance(TimeSpan.FromMinutes(1));

        _env.Prompter.Answer(true);
        Assert.Equal(ExitCode.Success, Switch("B", backup: 1));

        Assert.Contains("Width=2560", _env.Read("game.cfg"));
        var state = _env.Ctx().States.Load();
        Assert.Equal("B", state.ActiveProfile);
        Assert.NotNull(state.RestoredFromBackup);
        Assert.Single(_env.Ctx().Backups.List("A")); // loading the backup took a new one of the A state

        new ProfileService(_env.Ctx()).Status();
        Assert.Contains("(restored from backup", _env.Out.ToString());
    }

    [Fact]
    public void Missing_backup_index_is_not_found()
    {
        SetupTwoProfiles();
        var ex = Assert.Throws<LeagueCfgException>(() => Switch("A", backup: 3));
        Assert.Equal(ExitCode.ProfileNotFound, ex.Code);
    }

    [Fact]
    public void Patch_mismatch_only_warns()
    {
        SetupTwoProfiles();
        _env.Write("game.cfg", TestEnv.GameCfg(width: 2560, cfgVersion: "16.1.1"));
        _env.Prompter.Answer(true);
        Assert.Equal(ExitCode.Success, Switch("A"));
        Assert.Contains("Profile was saved on patch 15.24.1, live config is 16.1.1", _env.Err.ToString());
    }

    [Fact]
    public void Writer_refuses_persisted_settings()
    {
        Assert.Throws<InvalidOperationException>(() =>
            LiveConfigWriter.Write(_env.ConfigDir, [("PersistedSettings.json", "x"u8.ToArray())], ""));
    }
}

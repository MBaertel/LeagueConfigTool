using LeagueCfg.Core;
using LeagueCfg.Install;
using LeagueCfg.League;
using LeagueCfg.Services;
using LeagueCfg.Storage;

namespace LeagueCfg.Tests;

public class MiscTests : IDisposable
{
    private readonly TestEnv _env = new();
    public void Dispose() => _env.Dispose();

    [Fact]
    public void Path_entries_are_added_once_and_removed()
    {
        const string dir = @"C:\Program Files\leaguecfg";
        var path = @"C:\Windows;C:\Windows\System32;";
        var added = PathEnvironment.Add(path, dir);
        Assert.Equal(@"C:\Windows;C:\Windows\System32;C:\Program Files\leaguecfg", added);
        Assert.Equal(added, PathEnvironment.Add(added, dir + "\\"));
        Assert.True(PathEnvironment.Contains(@"C:\x;c:\program files\LEAGUECFG\", dir));
        Assert.Equal(@"C:\Windows;C:\Windows\System32", PathEnvironment.Remove(added, dir));
    }

    [Theory]
    [InlineData("1.0.0", null, true)]
    [InlineData("1.0.0", "0.9.0", true)]
    [InlineData("1.0.0", "1.0.0.0", false)]
    [InlineData("1.0.0", "1.1.0", false)]
    [InlineData("1.2.0", "1.1.9.9", true)]
    public void Install_is_needed_only_for_missing_or_older(string current, string? installed, bool expected) =>
        Assert.Equal(expected, SelfInstaller.NeedsInstall(Version.Parse(current), installed == null ? null : Version.Parse(installed)));

    [Fact]
    public void Dpapi_round_trip_and_masked_get()
    {
        var protectedValue = Secrets.Protect("hunter2");
        Assert.DoesNotContain("hunter2", protectedValue);
        Assert.Equal("hunter2", Secrets.Unprotect(protectedValue));

        _env.Prompter.Secret = "hunter2";
        new SettingsService(_env.Ctx()).Set("cloud.password", null);
        Assert.DoesNotContain("hunter2", File.ReadAllText(_env.Paths.SettingsFile));
        Assert.Equal("hunter2", _env.Ctx().Settings.CloudPassword());

        new SettingsService(_env.Ctx()).Get(null);
        Assert.Contains("cloud.password = ***", _env.Out.ToString());
        Assert.DoesNotContain("hunter2", _env.Out.ToString());
    }

    [Fact]
    public void Set_validates_values_and_clears_pinned_host_key_on_server_change()
    {
        var svc = new SettingsService(_env.Ctx());
        Assert.Equal(ExitCode.InvalidArguments, Assert.Throws<LeagueCfgException>(() => svc.Set("cloud.port", "99999")).Code);
        Assert.Equal(ExitCode.InvalidArguments, Assert.Throws<LeagueCfgException>(() => svc.Set("cloud.provider", "ftp")).Code);
        Assert.Equal(ExitCode.InvalidArguments, Assert.Throws<LeagueCfgException>(() => svc.Set("nope", "1")).Code);

        svc.Set("cloud.sftpHostKey", "SHA256:abc");
        svc.Set("cloud.host", "example.org");
        Assert.Null(_env.Ctx().Settings.Cloud.SftpHostKey);

        svc.Set("cloud.host", "");
        Assert.Null(_env.Ctx().Settings.Cloud.Host);
    }

    [Fact]
    public void League_path_comes_from_riot_metadata_with_forward_slashes()
    {
        var meta = Path.Combine(_env.Root, "product_settings.yaml");
        File.WriteAllText(meta, "auto_patching_enabled_by_player: false\nproduct_install_full_path: \"" +
                                _env.LeagueRoot.Replace('\\', '/') + "\"\nproduct_install_root: \"C:/Riot Games\"\n");
        var install = new LeaguePathResolver(null, meta).Resolve();
        Assert.Equal(_env.LeagueRoot, install.Root);
        Assert.Equal("Riot Client metadata", install.Source);
    }

    [Fact]
    public void League_path_setting_wins_and_missing_config_suggests_the_setting()
    {
        var ex = Assert.Throws<LeagueCfgException>(() => new LeaguePathResolver(Path.Combine(_env.Root, "nowhere")).Resolve());
        Assert.Contains("leaguecfg set leaguePath", ex.Message);
        Assert.Equal(_env.LeagueRoot, new LeaguePathResolver(_env.LeagueRoot, "x:\\none").Resolve().Root);
    }

    [Fact]
    public void Storage_move_copies_everything_and_updates_location()
    {
        var home = Path.Combine(_env.Root, "home");
        Environment.SetEnvironmentVariable(StorageLocator.HomeOverrideVariable, home);
        try
        {
            StorageLocator.SetRoot(_env.Paths.Root);
            new ProfileService(_env.Ctx()).Create("Ranked");
            _env.Ctx().Backups.Create("Ranked", Profiles.ConfigSnapshot.ReadFolder(_env.ConfigDir));

            var target = Path.Combine(_env.Root, "moved");
            Assert.Equal(ExitCode.Success, new SettingsService(_env.Ctx()).Set("storagePath", target));

            var moved = StorageLocator.Resolve();
            Assert.Equal(target, moved.Root);
            Assert.True(File.Exists(moved.ProfileZip("Ranked")));
            Assert.True(File.Exists(moved.SettingsFile));
            Assert.Single(new Profiles.BackupStore(moved, _env.Clock).List("Ranked"));
            Assert.False(Directory.Exists(_env.Paths.ProfilesDir));
        }
        finally
        {
            Environment.SetEnvironmentVariable(StorageLocator.HomeOverrideVariable, null);
        }
    }
}

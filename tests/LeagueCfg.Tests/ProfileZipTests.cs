using System.IO.Compression;
using System.Text;
using LeagueCfg.Core;
using LeagueCfg.Profiles;

namespace LeagueCfg.Tests;

public class ProfileZipTests : IDisposable
{
    private readonly TestEnv _env = new();
    public void Dispose() => _env.Dispose();

    [Fact]
    public void Round_trip_keeps_bytes_and_subfolders()
    {
        var live = ConfigSnapshot.ReadFolder(_env.ConfigDir);
        var zip = Path.Combine(_env.Root, "p.zip");
        ProfileZip.Write(zip, Manifest.For("P", live, _env.Clock.UtcNow, _env.Clock.UtcNow), live);

        var loaded = ProfileZip.Read(zip);
        Assert.Equal("15.24.1", loaded.Manifest.CfgVersion);
        Assert.True(loaded.Snapshot.Contains("Global/Recommended/set.json"));
        foreach (var p in live.Paths) Assert.Equal(live[p], loaded.Snapshot[p]);
        Assert.Equal(live.Count, loaded.Manifest.Files.Count);
    }

    [Fact]
    public void Hash_mismatch_is_reported_as_corrupt()
    {
        var zip = WriteZip(m => m.Files[0] = m.Files[0] with { Sha256 = new string('0', 64) });
        var ex = Assert.Throws<LeagueCfgException>(() => ProfileZip.Read(zip));
        Assert.Contains("corrupt", ex.Message);
    }

    [Fact]
    public void Zip_slip_entries_are_rejected()
    {
        var zip = Path.Combine(_env.Root, "evil.zip");
        using (var fs = File.Create(zip))
        using (var a = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            var manifest = new Manifest { Name = "evil", Files = [new ManifestFile("../evil.txt", Hashing.Sha256("x"u8), 1)] };
            using (var w = new StreamWriter(a.CreateEntry("manifest.json").Open())) w.Write(Json.Serialize(manifest));
            using (var s = a.CreateEntry("config/../evil.txt").Open()) s.Write("x"u8);
        }
        var ex = Assert.Throws<LeagueCfgException>(() => ProfileZip.Read(zip));
        Assert.Contains("corrupt", ex.Message);
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("a/../../x")]
    [InlineData("/abs")]
    [InlineData("C:/x")]
    [InlineData("a\\b")]
    [InlineData("a//b")]
    public void Unsafe_relative_paths(string path) => Assert.False(ProfileZip.IsSafeRelativePath(path));

    [Fact]
    public void Newer_format_version_asks_for_an_update()
    {
        var zip = WriteZip(m => m.FormatVersion = 2);
        var ex = Assert.Throws<LeagueCfgException>(() => ProfileZip.Read(zip));
        Assert.Contains("Update leaguecfg", ex.Message);
    }

    [Fact]
    public void Not_a_zip_is_corrupt()
    {
        var path = Path.Combine(_env.Root, "bad.zip");
        File.WriteAllText(path, "not a zip");
        var ex = Assert.Throws<LeagueCfgException>(() => ProfileZip.Read(path));
        Assert.Contains("corrupt", ex.Message);
    }

    private string WriteZip(Action<Manifest> tamper)
    {
        var live = ConfigSnapshot.ReadFolder(_env.ConfigDir);
        var m = Manifest.For("P", live, _env.Clock.UtcNow, _env.Clock.UtcNow);
        tamper(m);
        var zip = Path.Combine(_env.Root, Guid.NewGuid() + ".zip");
        ProfileZip.Write(zip, m, live);
        return zip;
    }
}

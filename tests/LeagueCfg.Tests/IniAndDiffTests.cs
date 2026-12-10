using System.Globalization;
using System.Text;
using LeagueCfg.Cli;
using LeagueCfg.Diff;
using LeagueCfg.Profiles;

namespace LeagueCfg.Tests;

public class IniAndDiffTests
{
    [Fact]
    public void Parses_sections_keys_leading_blank_lines_and_duplicates()
    {
        var doc = IniDocument.Parse("\r\n\r\n[General]\r\nWidth=1920\r\nWidth=2560\r\njunk line\r\n[HUD]\r\nScale=0.5\r\nEmpty=\r\n");
        Assert.Equal(4, doc.Entries.Count); // "junk line" is ignored
        Assert.Equal("1920", doc.Get("General", "Width"));
        Assert.Equal("", doc.Get("HUD", "Empty"));
        Assert.Null(doc.Get("general", "Width")); // case-sensitive
    }

    [Fact]
    public void Diff_reports_changed_added_and_removed_keys()
    {
        var live = IniDocument.Parse("[General]\nWidth=1920\nOld=1\n[HUD]\nA=0\n");
        var profile = IniDocument.Parse("[General]\nWidth=2560\n[HUD]\nA=0\nNew=1\n");
        var changes = ConfigDiff.DiffIni(live, profile);

        Assert.Contains(changes, c => c is { Kind: KeyChangeKind.Changed, Key: "Width", Old: "1920", New: "2560" });
        Assert.Contains(changes, c => c is { Kind: KeyChangeKind.Added, Section: "HUD", Key: "New", New: "1" });
        Assert.Contains(changes, c => c is { Kind: KeyChangeKind.Removed, Key: "Old", Old: "1" });
        Assert.Equal(3, changes.Count);
    }

    [Fact]
    public void Duplicate_keys_are_matched_by_occurrence()
    {
        var live = IniDocument.Parse("[S]\nK=1\nK=2\n");
        var profile = IniDocument.Parse("[S]\nK=1\nK=3\n");
        var change = Assert.Single(ConfigDiff.DiffIni(live, profile));
        Assert.Equal(("2", "3"), (change.Old, change.New));
    }

    [Fact]
    public void Numeric_comparison_uses_invariant_culture_under_german_locale()
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.True(ConfigDiff.ValuesEqual("0.5000", "0.5"));
            Assert.False(ConfigDiff.ValuesEqual("0.5000", "0.6"));
            Assert.False(ConfigDiff.ValuesEqual("1,5", "15")); // "," is not a decimal separator here
            Assert.Empty(ConfigDiff.DiffIni(IniDocument.Parse("[V]\nX=0.5000\n"), IniDocument.Parse("[V]\nX=0.5\n")));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    [Fact]
    public void File_diff_excludes_persisted_settings_and_lists_live_only_files()
    {
        var profile = Snap(("game.cfg", "[General]\nWidth=1\nCfgVersion=1\n"), ("PersistedSettings.json", "a"), ("a.yaml", "x"), ("new.yaml", "n"));
        var live = Snap(("game.cfg", "[General]\nWidth=2\nCfgVersion=2\n"), ("PersistedSettings.json", "b"), ("a.yaml", "x"), ("extra.yaml", "e"));
        var diff = ConfigDiff.Compute(profile, live);

        Assert.DoesNotContain(diff.Files, f => f.Path == "PersistedSettings.json");
        Assert.Equal(FileStatus.Changed, diff.Files.Single(f => f.Path == "game.cfg").Status);
        Assert.Equal(FileStatus.Unchanged, diff.Files.Single(f => f.Path == "a.yaml").Status);
        Assert.Equal(FileStatus.Added, diff.Files.Single(f => f.Path == "new.yaml").Status);
        Assert.Equal(["extra.yaml"], diff.LiveOnly);
        Assert.True(diff.PatchMismatch);
    }

    [Fact]
    public void Renderer_truncates_to_20_key_lines_unless_verbose()
    {
        var sbOld = new StringBuilder("[S]\n");
        var sbNew = new StringBuilder("[S]\n");
        for (var i = 0; i < 30; i++) { sbOld.Append($"K{i}=0\n"); sbNew.Append($"K{i}=1\n"); }
        var diff = ConfigDiff.Compute(Snap(("game.cfg", sbNew.ToString())), Snap(("game.cfg", sbOld.ToString())));

        var outShort = new StringWriter();
        DiffRenderer.Render(diff, new Output(outShort, TextWriter.Null), verbose: false);
        Assert.Contains("... and 10 more", outShort.ToString());

        var outLong = new StringWriter();
        DiffRenderer.Render(diff, new Output(outLong, TextWriter.Null), verbose: true);
        Assert.Contains("K29: 0 → 1", outLong.ToString());
        Assert.DoesNotContain("more", outLong.ToString());
    }

    internal static ConfigSnapshot Snap(params (string Path, string Text)[] files) =>
        new(files.Select(f => new KeyValuePair<string, byte[]>(f.Path, Encoding.UTF8.GetBytes(f.Text))));
}

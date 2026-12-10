using System.Globalization;
using LeagueCfg.Core;
using LeagueCfg.Storage;

namespace LeagueCfg.Profiles;

/// <param name="Profile">Profile folder name, or null for backups\_none.</param>
/// <param name="Label">The timestamp file name, e.g. 20261210-210000.</param>
/// <param name="Index">1 = newest.</param>
public sealed record BackupInfo(string? Profile, string ZipPath, string Label, int Index)
{
    public string DisplayTime
    {
        get
        {
            var stamp = Label.Length >= 15 ? Label[..15] : Label;
            return DateTime.TryParseExact(stamp, BackupStore.LabelFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
                ? t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                : Label;
        }
    }
}

/// <summary>Safety backups in &lt;storage&gt;\backups\&lt;profile&gt;\ (SPEC §5a).</summary>
public sealed class BackupStore(StoragePaths paths, IClock clock)
{
    public const int Keep = 5;
    public const string LabelFormat = "yyyyMMdd-HHmmss";

    /// <summary>Folder names that hold backups (profile names, or _none).</summary>
    public IReadOnlyList<string> Folders() =>
        Directory.Exists(paths.BackupsDir)
            ? Directory.EnumerateDirectories(paths.BackupsDir).Select(Path.GetFileName).OfType<string>()
                .Order(StringComparer.OrdinalIgnoreCase).ToList()
            : [];

    /// <summary>Backups of one profile (null = _none), newest first.</summary>
    public IReadOnlyList<BackupInfo> List(string? profile)
    {
        var dir = paths.BackupDir(profile);
        if (!Directory.Exists(dir)) return [];
        // "20261210-210000-2" sorts after "20261210-210000" with ordinal comparison of the stem.
        return Directory.EnumerateFiles(dir, "*.zip")
            .Select(f => (Path: f, Stem: Path.GetFileNameWithoutExtension(f)))
            .OrderByDescending(x => x.Stem, StringComparer.Ordinal)
            .Select((x, i) => new BackupInfo(profile, x.Path, x.Stem, i + 1))
            .ToList();
    }

    public BackupInfo Get(string? profile, int index)
    {
        var all = List(profile);
        if (index < 1 || index > all.Count)
        {
            var who = profile ?? ProfileName.NoneFolder;
            throw new LeagueCfgException(ExitCode.ProfileNotFound, all.Count == 0
                ? $"There are no safety backups for \"{who}\"."
                : $"Backup {index} of \"{who}\" not found; it has {all.Count} (1 = newest).");
        }
        return all[index - 1];
    }

    /// <summary>Snapshots the live config, then prunes old backups of that profile to <see cref="Keep"/>.</summary>
    public BackupInfo Create(string? sourceProfile, ConfigSnapshot live)
    {
        var now = clock.UtcNow;
        var dir = paths.BackupDir(sourceProfile);
        Directory.CreateDirectory(dir);

        var label = now.ToLocalTime().ToString(LabelFormat, CultureInfo.InvariantCulture);
        var path = Path.Combine(dir, label + ".zip");
        for (var n = 2; File.Exists(path); n++)
            path = Path.Combine(dir, $"{label}-{n}.zip");

        var manifest = Manifest.For($"{sourceProfile ?? ProfileName.NoneFolder} backup {label}", live, now, now);
        manifest.Kind = Manifest.BackupKind;
        manifest.SourceProfile = sourceProfile ?? ProfileName.NoneFolder;
        ProfileZip.Write(path, manifest, live);

        Prune(sourceProfile);
        return List(sourceProfile).First(b => string.Equals(b.ZipPath, path, StringComparison.OrdinalIgnoreCase));
    }

    public void Prune(string? profile)
    {
        foreach (var old in List(profile).Skip(Keep))
            AtomicFile.TryDelete(old.ZipPath);
    }

    public void DeleteAll(string? profile)
    {
        var dir = paths.BackupDir(profile);
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }
}

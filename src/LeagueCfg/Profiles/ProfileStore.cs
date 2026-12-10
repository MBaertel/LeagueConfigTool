using LeagueCfg.Core;
using LeagueCfg.Storage;

namespace LeagueCfg.Profiles;

public sealed record ProfileEntry(string Name, string ZipPath);

/// <summary>Local profiles in &lt;storage&gt;\profiles. Names are matched case-insensitively.</summary>
public sealed class ProfileStore(StoragePaths paths)
{
    public IReadOnlyList<ProfileEntry> All()
    {
        if (!Directory.Exists(paths.ProfilesDir)) return [];
        return Directory.EnumerateFiles(paths.ProfilesDir, "*.zip")
            .Select(f => new ProfileEntry(Path.GetFileNameWithoutExtension(f), f))
            .Where(e => ProfileName.GetError(e.Name) == null)
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public ProfileEntry? Find(string name) => All().FirstOrDefault(e => ProfileName.NameEquals(e.Name, name));

    public ProfileEntry Get(string name) => Find(name) ?? throw LeagueCfgException.NotFound(name);

    public LoadedProfile Load(string name) => ProfileZip.Read(Get(name).ZipPath);

    /// <summary>Writes a profile; an existing file keeps its name casing on disk.</summary>
    public ProfileEntry Save(string name, Manifest manifest, ConfigSnapshot snapshot)
    {
        var entry = Find(name) ?? new ProfileEntry(name, paths.ProfileZip(name));
        manifest.Name = entry.Name;
        manifest.Kind = null;
        manifest.SourceProfile = null;
        ProfileZip.Write(entry.ZipPath, manifest, snapshot);
        return entry;
    }

    /// <summary>Stores zip bytes unchanged (used by pull). The caller must have verified them.</summary>
    public ProfileEntry SaveRaw(string name, byte[] zipBytes)
    {
        var entry = Find(name) ?? new ProfileEntry(name, paths.ProfileZip(name));
        AtomicFile.WriteAllBytes(entry.ZipPath, zipBytes);
        return entry;
    }

    public void Delete(ProfileEntry entry) => File.Delete(entry.ZipPath);
}

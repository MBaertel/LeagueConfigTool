using System.IO.Compression;
using LeagueCfg.Core;

namespace LeagueCfg.Profiles;

/// <summary>Reads and writes the profile zip format (SPEC §3). File contents are stored byte for byte.</summary>
public static class ProfileZip
{
    public const string ManifestEntry = "manifest.json";
    public const string ConfigPrefix = "config/";

    /// <summary>Writes a zip atomically (temp file, then move).</summary>
    public static void Write(string zipPath, Manifest manifest, ConfigSnapshot snapshot) =>
        AtomicFile.Write(zipPath, stream => WriteTo(stream, manifest, snapshot));

    public static void WriteTo(Stream stream, Manifest manifest, ConfigSnapshot snapshot)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        var m = zip.CreateEntry(ManifestEntry, CompressionLevel.Optimal);
        using (var w = new StreamWriter(m.Open(), new System.Text.UTF8Encoding(false)))
            w.Write(Json.Serialize(manifest));

        foreach (var path in snapshot.Paths)
        {
            var e = zip.CreateEntry(ConfigPrefix + path, CompressionLevel.Optimal);
            using var s = e.Open();
            s.Write(snapshot[path]);
        }
    }

    public static LoadedProfile Read(string zipPath)
    {
        try
        {
            using var fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Read(fs, Path.GetFileName(zipPath));
        }
        catch (FileNotFoundException ex)
        {
            throw new LeagueCfgException(ExitCode.ProfileNotFound, $"File not found: {zipPath}", ex);
        }
    }

    /// <summary>Reads, validates paths (zip slip) and verifies every hash. Throws "corrupt" on any problem.</summary>
    public static LoadedProfile Read(Stream stream, string label)
    {
        try
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            var manifest = ReadManifest(zip, label);

            var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in zip.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                if (name == ManifestEntry || name.EndsWith('/')) continue;
                if (!name.StartsWith(ConfigPrefix, StringComparison.Ordinal))
                    throw Corrupt(label, $"unexpected entry \"{name}\"");
                var rel = name[ConfigPrefix.Length..];
                if (!IsSafeRelativePath(rel))
                    throw Corrupt(label, $"unsafe path \"{name}\"");
                using var s = entry.Open();
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                if (!files.TryAdd(rel, ms.ToArray()))
                    throw Corrupt(label, $"duplicate entry \"{name}\"");
            }

            var snapshot = new ConfigSnapshot(files);
            if (manifest.Files.Count != snapshot.Count)
                throw Corrupt(label, "file list does not match the manifest");
            foreach (var f in manifest.Files)
            {
                if (!snapshot.Contains(f.Path))
                    throw Corrupt(label, $"missing file {Display.Path(f.Path)}");
                if (!string.Equals(snapshot.Hash(f.Path), f.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw Corrupt(label, $"hash mismatch for {Display.Path(f.Path)}");
            }
            return new LoadedProfile(manifest, snapshot);
        }
        catch (InvalidDataException ex)
        {
            throw Corrupt(label, ex.Message, ex);
        }
    }

    /// <summary>Reads only the manifest (fast; no hash check).</summary>
    public static Manifest ReadManifest(string zipPath)
    {
        var label = Path.GetFileName(zipPath);
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            return ReadManifest(zip, label);
        }
        catch (InvalidDataException ex)
        {
            throw Corrupt(label, ex.Message, ex);
        }
    }

    private static Manifest ReadManifest(ZipArchive zip, string label)
    {
        var entry = zip.GetEntry(ManifestEntry) ?? throw Corrupt(label, "manifest.json is missing");
        Manifest? manifest;
        try
        {
            using var s = entry.Open();
            manifest = Json.Deserialize<Manifest>(s);
        }
        catch (System.Text.Json.JsonException ex)
        {
            throw Corrupt(label, "manifest.json is not valid JSON", ex);
        }
        if (manifest == null) throw Corrupt(label, "manifest.json is empty");
        if (manifest.FormatVersion > Manifest.CurrentFormatVersion)
            throw new LeagueCfgException(ExitCode.GeneralError,
                $"{label} uses format version {manifest.FormatVersion}; this leaguecfg ({ToolInfo.Version}) supports up to {Manifest.CurrentFormatVersion}. Update leaguecfg.");
        if (manifest.FormatVersion < 1) throw Corrupt(label, "invalid formatVersion");
        manifest.Files ??= [];
        foreach (var f in manifest.Files)
            if (f?.Path == null || f.Sha256 == null || !IsSafeRelativePath(f.Path))
                throw Corrupt(label, "invalid file entry in manifest.json");
        return manifest;
    }

    /// <summary>Rejects absolute paths, drive letters, "..", "." and empty segments.</summary>
    internal static bool IsSafeRelativePath(string rel)
    {
        if (string.IsNullOrEmpty(rel) || rel.Contains('\\') || rel.Contains(':') || rel.StartsWith('/')) return false;
        var invalid = Path.GetInvalidFileNameChars();
        foreach (var seg in rel.Split('/'))
        {
            if (seg.Length == 0 || seg == "." || seg == ".." || seg.IndexOfAny(invalid) >= 0) return false;
            if (seg.EndsWith(' ') || seg.EndsWith('.')) return false;
        }
        return true;
    }

    private static LeagueCfgException Corrupt(string label, string reason, Exception? inner = null) =>
        new(ExitCode.GeneralError, $"{label} is corrupt: {reason}.", inner);
}

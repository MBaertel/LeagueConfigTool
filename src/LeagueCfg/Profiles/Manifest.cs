using System.Text;
using LeagueCfg.Core;

namespace LeagueCfg.Profiles;

public sealed record ManifestFile(string Path, string Sha256, long Size);

/// <summary>manifest.json inside a profile or backup zip (SPEC §3, §5a).</summary>
public sealed class Manifest
{
    public const int CurrentFormatVersion = 1;
    public const string BackupKind = "backup";

    public int FormatVersion { get; set; } = CurrentFormatVersion;
    public string Name { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string ToolVersion { get; set; } = "";
    public string? CfgVersion { get; set; }
    public List<ManifestFile> Files { get; set; } = [];

    /// <summary>"backup" for safety backups, null for profiles.</summary>
    public string? Kind { get; set; }

    public string? SourceProfile { get; set; }

    /// <summary>Hash over the file list: equal for two zips with the same config contents.</summary>
    public string ContentHash()
    {
        var sb = new StringBuilder();
        foreach (var f in Files.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
            sb.Append(f.Path.ToLowerInvariant()).Append('\n').Append(f.Sha256).Append('\n');
        return Hashing.Sha256(Encoding.UTF8.GetBytes(sb.ToString()));
    }

    public static Manifest For(string name, ConfigSnapshot snapshot, DateTime createdAt, DateTime updatedAt) => new()
    {
        Name = name,
        CreatedAt = createdAt,
        UpdatedAt = updatedAt,
        ToolVersion = ToolInfo.Version,
        CfgVersion = snapshot.CfgVersion(),
        Files = snapshot.Paths.Select(p => new ManifestFile(p, snapshot.Hash(p), snapshot[p].LongLength)).ToList(),
    };
}

public sealed record LoadedProfile(Manifest Manifest, ConfigSnapshot Snapshot);

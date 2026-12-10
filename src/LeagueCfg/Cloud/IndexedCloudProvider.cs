using LeagueCfg.Core;
using LeagueCfg.Profiles;

namespace LeagueCfg.Cloud;

/// <summary>
/// ICloudProvider over a folder of &lt;name&gt;.zip files plus index.json (name → updatedAt, hash).
/// The index is only a cache of the manifests: missing, damaged or stale entries are rebuilt from the zips.
/// </summary>
public sealed class IndexedCloudProvider(ICloudTransport transport) : ICloudProvider
{
    public const string IndexFile = "index.json";

    private sealed class Index
    {
        public int FormatVersion { get; set; } = 1;
        public List<RemoteProfile> Profiles { get; set; } = [];
    }

    public string Description => transport.Description;

    public async Task<IReadOnlyList<RemoteProfile>> ListAsync(CancellationToken ct)
    {
        var files = await transport.ListAsync(ct);
        var zips = files
            .Where(f => f.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            .Select(f => (Name: f.FileName[..^4], f.Size))
            .Where(f => ProfileName.GetError(f.Name) == null)
            .ToList();

        var index = await ReadIndexAsync(ct);
        var changed = index == null;
        var cached = (index?.Profiles ?? []).Where(p => p?.Name != null).ToDictionary(p => p.Name, ProfileName.Comparer);

        var result = new List<RemoteProfile>();
        foreach (var (name, size) in zips)
        {
            if (cached.TryGetValue(name, out var entry) && entry.Size == size && entry.ContentHash != null)
            {
                result.Add(entry with { Name = name });
                continue;
            }
            // Missing or stale index entry: read the manifest from the zip itself.
            var data = await transport.ReadAsync(name + ".zip", ct);
            if (data == null) continue;
            try
            {
                var loaded = ProfileZip.Read(new MemoryStream(data), name + ".zip");
                result.Add(new RemoteProfile(name, loaded.Manifest.UpdatedAt, loaded.Manifest.ContentHash(), data.LongLength));
            }
            catch (LeagueCfgException)
            {
                continue; // a corrupt zip in the cloud folder is skipped, not fatal
            }
            changed = true;
        }
        if (cached.Count != result.Count) changed = true;

        if (changed) await WriteIndexAsync(result, ct);
        return result.OrderBy(r => r.Name, ProfileName.Comparer).ToList();
    }

    public async Task UploadAsync(string name, Stream zip, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        await zip.CopyToAsync(ms, ct);
        var data = ms.ToArray();
        var manifest = ProfileZip.Read(new MemoryStream(data), name + ".zip").Manifest;

        await transport.WriteAsync(name + ".zip", data, ct);

        var list = (await ListAsync(ct)).Where(p => !ProfileName.NameEquals(p.Name, name)).ToList();
        list.Add(new RemoteProfile(name, manifest.UpdatedAt, manifest.ContentHash(), data.LongLength));
        await WriteIndexAsync(list, ct);
    }

    public async Task<Stream> DownloadAsync(string name, CancellationToken ct)
    {
        var data = await transport.ReadAsync(name + ".zip", ct)
            ?? throw new LeagueCfgException(ExitCode.ProfileNotFound, $"Profile \"{name}\" not found in the cloud folder.");
        return new MemoryStream(data, writable: false);
    }

    public async Task DeleteAsync(string name, CancellationToken ct)
    {
        await transport.DeleteAsync(name + ".zip", ct);
        var list = (await ListAsync(ct)).Where(p => !ProfileName.NameEquals(p.Name, name)).ToList();
        await WriteIndexAsync(list, ct);
    }

    public ValueTask DisposeAsync() => transport.DisposeAsync();

    private async Task<Index?> ReadIndexAsync(CancellationToken ct)
    {
        var data = await transport.ReadAsync(IndexFile, ct);
        if (data == null) return null;
        try { return Json.Deserialize<Index>(new MemoryStream(data)); }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private Task WriteIndexAsync(IEnumerable<RemoteProfile> profiles, CancellationToken ct)
    {
        var index = new Index { Profiles = profiles.OrderBy(p => p.Name, ProfileName.Comparer).ToList() };
        return transport.WriteAsync(IndexFile, System.Text.Encoding.UTF8.GetBytes(Json.Serialize(index)), ct);
    }
}

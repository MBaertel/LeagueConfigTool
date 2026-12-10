namespace LeagueCfg.Cloud;

/// <param name="ContentHash">Manifest content hash: equal for zips with the same config files.</param>
public sealed record RemoteProfile(string Name, DateTime UpdatedAt, string ContentHash, long Size);

/// <summary>
/// All cloud access from commands goes through this interface (SPEC §7), so a dedicated sync server
/// can be added later without changing the commands.
/// </summary>
public interface ICloudProvider : IAsyncDisposable
{
    Task<IReadOnlyList<RemoteProfile>> ListAsync(CancellationToken ct);
    Task UploadAsync(string name, Stream zip, CancellationToken ct);
    Task<Stream> DownloadAsync(string name, CancellationToken ct);
    Task DeleteAsync(string name, CancellationToken ct);
}

/// <summary>File-level access to one cloud folder. Writes must be atomic (temp name, then rename).</summary>
public interface ICloudTransport : IAsyncDisposable
{
    /// <summary>Human-readable target, e.g. "sftp://user@host:22/profiles".</summary>
    string Description { get; }

    Task<IReadOnlyList<(string FileName, long Size)>> ListAsync(CancellationToken ct);

    /// <summary>Null if the file does not exist.</summary>
    Task<byte[]?> ReadAsync(string fileName, CancellationToken ct);

    Task WriteAsync(string fileName, byte[] data, CancellationToken ct);

    Task DeleteAsync(string fileName, CancellationToken ct);
}

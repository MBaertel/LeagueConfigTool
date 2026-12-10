using System.Net.Security;
using FluentFTP;

namespace LeagueCfg.Cloud;

/// <summary>"ftps" provider: explicit FTPS (TLS) via FluentFTP. Plain FTP is never used.</summary>
public sealed class FtpsTransport : ICloudTransport
{
    private const string TempSuffix = ".uploading";
    private readonly AsyncFtpClient _client;
    private readonly string _dir;
    private bool _connected;

    public FtpsTransport(string host, int? port, string user, string password, string? remoteDir)
    {
        _dir = NormalizeDir(remoteDir);
        var config = new FtpConfig
        {
            EncryptionMode = FtpEncryptionMode.Explicit,
            DataConnectionEncryption = true,
            ValidateAnyCertificate = false,
            ConnectTimeout = 15000,
        };
        _client = new AsyncFtpClient(host, user, password, port ?? 21, config);
        // Accept only certificates that Windows trusts for this host name.
        _client.ValidateCertificate += (_, e) => e.Accept = e.PolicyErrors == SslPolicyErrors.None;
        Description = $"ftps://{user}@{host}:{port ?? 21}{_dir}";
    }

    public string Description { get; }

    private async Task<AsyncFtpClient> Client(CancellationToken ct)
    {
        if (!_connected)
        {
            await _client.Connect(ct);
            _connected = true;
            if (!await _client.DirectoryExists(_dir, ct))
                await _client.CreateDirectory(_dir, true, ct);
        }
        return _client;
    }

    public async Task<IReadOnlyList<(string FileName, long Size)>> ListAsync(CancellationToken ct)
    {
        var c = await Client(ct);
        var items = await c.GetListing(_dir, ct);
        return items.Where(i => i.Type == FtpObjectType.File).Select(i => (i.Name, i.Size)).ToList();
    }

    public async Task<byte[]?> ReadAsync(string fileName, CancellationToken ct)
    {
        var c = await Client(ct);
        var path = _dir + fileName;
        if (!await c.FileExists(path, ct)) return null;
        return await c.DownloadBytes(path, ct);
    }

    public async Task WriteAsync(string fileName, byte[] data, CancellationToken ct)
    {
        var c = await Client(ct);
        var target = _dir + fileName;
        var tmp = target + TempSuffix;
        var status = await c.UploadBytes(data, tmp, FtpRemoteExists.Overwrite, false, null, ct);
        if (status != FtpStatus.Success)
            throw new IOException($"Upload of {fileName} failed ({status}).");
        await c.MoveFile(tmp, target, FtpRemoteExists.Overwrite, ct);
    }

    public async Task DeleteAsync(string fileName, CancellationToken ct)
    {
        var c = await Client(ct);
        var path = _dir + fileName;
        if (await c.FileExists(path, ct)) await c.DeleteFile(path, ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_connected)
        {
            try { await _client.Disconnect(CancellationToken.None); } catch (Exception) { /* closing anyway */ }
        }
        _client.Dispose();
    }

    internal static string NormalizeDir(string? dir)
    {
        var d = (dir ?? "/").Replace('\\', '/').Trim();
        if (!d.StartsWith('/')) d = "/" + d;
        if (!d.EndsWith('/')) d += "/";
        return d;
    }
}

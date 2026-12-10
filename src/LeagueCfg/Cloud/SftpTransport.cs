using LeagueCfg.Core;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace LeagueCfg.Cloud;

/// <summary>"sftp" provider via SSH.NET, with host key pinning (SPEC §7).</summary>
public sealed class SftpTransport : ICloudTransport
{
    private const string TempSuffix = ".uploading";
    private readonly SftpClient _client;
    private readonly string _dir;
    private readonly string? _pinnedKey;
    private readonly Func<string, bool> _confirmNewKey;
    private readonly Action<string> _pinKey;
    private string? _rejectedReason;

    /// <param name="pinnedKey">"SHA256:&lt;base64&gt;" from cloud.sftpHostKey, or null on first use.</param>
    /// <param name="confirmNewKey">Asks the user to trust an unknown fingerprint.</param>
    /// <param name="pinKey">Stores an accepted fingerprint in the settings.</param>
    public SftpTransport(string host, int? port, string user, string password, string? remoteDir,
        string? pinnedKey, Func<string, bool> confirmNewKey, Action<string> pinKey)
    {
        _dir = FtpsTransport.NormalizeDir(remoteDir);
        _pinnedKey = string.IsNullOrWhiteSpace(pinnedKey) ? null : pinnedKey.Trim();
        _confirmNewKey = confirmNewKey;
        _pinKey = pinKey;
        _client = new SftpClient(host, port ?? 22, user, password);
        _client.ConnectionInfo.Timeout = TimeSpan.FromSeconds(15);
        _client.HostKeyReceived += OnHostKey;
        Description = $"sftp://{user}@{host}:{port ?? 22}{_dir}";
    }

    public string Description { get; }

    private void OnHostKey(object? sender, HostKeyEventArgs e)
    {
        var fingerprint = "SHA256:" + e.FingerPrintSHA256;
        if (_pinnedKey != null)
        {
            e.CanTrust = string.Equals(fingerprint, _pinnedKey, StringComparison.Ordinal);
            if (!e.CanTrust)
                _rejectedReason = $"The server's host key ({fingerprint}) does not match the pinned key ({_pinnedKey}). " +
                                  "If the server key really changed, clear it with: leaguecfg set cloud.sftpHostKey \"\"";
            return;
        }
        e.CanTrust = _confirmNewKey(fingerprint);
        if (e.CanTrust) _pinKey(fingerprint);
        else _rejectedReason = "Host key not trusted.";
    }

    private async Task<SftpClient> Client(CancellationToken ct)
    {
        if (!_client.IsConnected)
        {
            try
            {
                await Task.Run(_client.Connect, ct);
            }
            catch (SshConnectionException ex) when (_rejectedReason != null)
            {
                throw new LeagueCfgException(ExitCode.CloudError, _rejectedReason, ex);
            }
            if (!_client.Exists(_dir)) CreateDirs(_dir);
        }
        return _client;
    }

    private void CreateDirs(string dir)
    {
        var path = "";
        foreach (var seg in dir.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            path += "/" + seg;
            if (!_client.Exists(path)) _client.CreateDirectory(path);
        }
    }

    public async Task<IReadOnlyList<(string FileName, long Size)>> ListAsync(CancellationToken ct)
    {
        var c = await Client(ct);
        return await Task.Run(() => c.ListDirectory(_dir)
            .Where(f => f.IsRegularFile)
            .Select(f => (f.Name, f.Length))
            .ToList(), ct);
    }

    public async Task<byte[]?> ReadAsync(string fileName, CancellationToken ct)
    {
        var c = await Client(ct);
        var path = _dir + fileName;
        return await Task.Run(() =>
        {
            if (!c.Exists(path)) return null;
            using var ms = new MemoryStream();
            c.DownloadFile(path, ms);
            return ms.ToArray();
        }, ct);
    }

    public async Task WriteAsync(string fileName, byte[] data, CancellationToken ct)
    {
        var c = await Client(ct);
        var target = _dir + fileName;
        var tmp = target + TempSuffix;
        await Task.Run(() =>
        {
            using (var ms = new MemoryStream(data, writable: false))
                c.UploadFile(ms, tmp, canOverride: true);
            if (c.Exists(target)) c.DeleteFile(target);
            c.RenameFile(tmp, target);
        }, ct);
    }

    public async Task DeleteAsync(string fileName, CancellationToken ct)
    {
        var c = await Client(ct);
        var path = _dir + fileName;
        await Task.Run(() => { if (c.Exists(path)) c.DeleteFile(path); }, ct);
    }

    public ValueTask DisposeAsync()
    {
        try { if (_client.IsConnected) _client.Disconnect(); } catch (Exception) { /* closing anyway */ }
        _client.Dispose();
        return ValueTask.CompletedTask;
    }
}

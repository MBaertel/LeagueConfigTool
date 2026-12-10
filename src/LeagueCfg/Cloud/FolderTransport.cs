using LeagueCfg.Core;

namespace LeagueCfg.Cloud;

/// <summary>"onedrive" provider: plain file I/O in a local folder that the OneDrive client syncs.</summary>
public sealed class FolderTransport : ICloudTransport
{
    private const string TempSuffix = ".uploading";
    private readonly string _folder;

    public FolderTransport(string folder)
    {
        _folder = Path.GetFullPath(Environment.ExpandEnvironmentVariables(folder));
        if (!Directory.Exists(_folder))
            throw new LeagueCfgException(ExitCode.CloudError,
                $"Cloud folder not found: {_folder}. Create it, or change it with: leaguecfg set cloud.path <folder>");
    }

    public string Description => _folder;

    public Task<IReadOnlyList<(string FileName, long Size)>> ListAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<(string, long)>>(
            new DirectoryInfo(_folder).EnumerateFiles().Select(f => (f.Name, f.Length)).ToList());

    public async Task<byte[]?> ReadAsync(string fileName, CancellationToken ct)
    {
        var path = Path.Combine(_folder, fileName);
        return File.Exists(path) ? await File.ReadAllBytesAsync(path, ct) : null;
    }

    public async Task WriteAsync(string fileName, byte[] data, CancellationToken ct)
    {
        var target = Path.Combine(_folder, fileName);
        var tmp = target + TempSuffix;
        await File.WriteAllBytesAsync(tmp, data, ct);
        File.Move(tmp, target, overwrite: true);
    }

    public Task DeleteAsync(string fileName, CancellationToken ct)
    {
        File.Delete(Path.Combine(_folder, fileName));
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

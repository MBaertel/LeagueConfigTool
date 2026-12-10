using LeagueCfg.Core;
using LeagueCfg.Profiles;

namespace LeagueCfg.Switching;

/// <summary>
/// Writes files into the live Config folder (SPEC §5 step 7): every file goes to a temp file in the
/// same folder first, then all are swapped in with File.Replace/File.Move, keeping the window short.
/// </summary>
public static class LiveConfigWriter
{
    public static void Write(string configDir, IReadOnlyList<(string Path, byte[] Data)> files, string recoveryHint)
    {
        var root = Path.GetFullPath(configDir).TrimEnd('\\') + "\\";
        var pending = new List<(string Rel, string Tmp, string Target)>();
        try
        {
            foreach (var (rel, data) in files)
            {
                if (ConfigSnapshot.IsPersistedSettings(rel))
                    throw new InvalidOperationException("PersistedSettings.json must never be written.");
                var target = Path.GetFullPath(Path.Combine(root, rel.Replace('/', '\\')));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Path escapes the Config folder: {rel}");
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var tmp = target + ConfigSnapshot.TempSuffix;
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    fs.Write(data);
                    fs.Flush(flushToDisk: true);
                }
                pending.Add((rel, tmp, target));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            foreach (var p in pending) AtomicFile.TryDelete(p.Tmp);
            throw new LeagueCfgException(ExitCode.GeneralError, $"Preparing the new files failed: {ex.Message} Nothing was changed.", ex);
        }

        var written = 0;
        foreach (var (rel, tmp, target) in pending)
        {
            try
            {
                Retry(() =>
                {
                    if (File.Exists(target)) File.Replace(tmp, target, destinationBackupFileName: null, ignoreMetadataErrors: true);
                    else File.Move(tmp, target);
                });
                written++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                foreach (var p in pending.Skip(written)) AtomicFile.TryDelete(p.Tmp);
                throw new LeagueCfgException(ExitCode.GeneralError,
                    $"Writing {Display.Path(rel)} failed: {ex.Message} {written} of {pending.Count} files were written. {recoveryHint}", ex);
            }
        }
    }

    /// <summary>Antivirus and sync clients can hold files briefly; retry a few times.</summary>
    internal static void Retry(Action action, int attempts = 5, int delayMs = 200)
    {
        for (var i = 1; ; i++)
        {
            try { action(); return; }
            catch (Exception ex) when (i < attempts && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(delayMs);
            }
        }
    }
}

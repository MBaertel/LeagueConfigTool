using System.Globalization;

namespace LeagueCfg.Logging;

/// <summary>
/// Appends to &lt;storage&gt;\logs\leaguecfg-&lt;date&gt;.log.
/// Callers must never pass file contents, accountId or credentials (CLAUDE.md rule 5).
/// Logging never throws.
/// </summary>
public sealed class FileLogger(string? logsDir)
{
    public static readonly FileLogger None = new(null);

    public void Info(string message) => Write("INFO ", message);

    public void Warn(string message) => Write("WARN ", message);

    public void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex == null ? message : $"{message}{Environment.NewLine}{ex}");

    private void Write(string level, string message)
    {
        if (logsDir == null) return;
        try
        {
            Directory.CreateDirectory(logsDir);
            var now = DateTime.Now;
            var file = Path.Combine(logsDir, $"leaguecfg-{now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.log");
            var line = $"{now.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture)} [{Environment.ProcessId}] {level} {message}{Environment.NewLine}";
            File.AppendAllText(file, line);
        }
        catch (Exception)
        {
            // Logging must never break a command.
        }
    }
}

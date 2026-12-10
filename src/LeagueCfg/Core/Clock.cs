namespace LeagueCfg.Core;

public interface IClock
{
    /// <summary>Current UTC time, truncated to milliseconds so it survives a JSON round trip unchanged.</summary>
    DateTime UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public static readonly SystemClock Instance = new();

    public DateTime UtcNow
    {
        get
        {
            var now = DateTime.UtcNow;
            return new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
        }
    }
}

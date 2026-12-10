namespace LeagueCfg.Core;

/// <summary>Process exit codes (SPEC §2).</summary>
public enum ExitCode
{
    Success = 0,
    GeneralError = 1,
    InvalidArguments = 2,
    LeagueRunning = 3,
    ProfileNotFound = 4,
    Cancelled = 5,
    CloudError = 6,
}

/// <summary>An expected failure with a user-facing message and a specific exit code.</summary>
public sealed class LeagueCfgException(ExitCode code, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public ExitCode Code { get; } = code;

    public static LeagueCfgException NotFound(string name) =>
        new(ExitCode.ProfileNotFound, $"Profile \"{name}\" not found.");

    public static LeagueCfgException Cancelled() =>
        new(ExitCode.Cancelled, "Cancelled.");
}

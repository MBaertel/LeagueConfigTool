namespace LeagueCfg.Core;

/// <summary>Profile name rules (SPEC §2 "Profile names").</summary>
public static class ProfileName
{
    public const int MaxLength = 64;

    /// <summary>Folder name used under backups\ when no profile was active.</summary>
    public const string NoneFolder = "_none";

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static StringComparer Comparer => StringComparer.OrdinalIgnoreCase;

    public static bool NameEquals(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Returns null if the name is valid, otherwise the reason it is not.</summary>
    public static string? GetError(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "Profile name must not be empty.";
        if (name.Length > MaxLength) return $"Profile name must be at most {MaxLength} characters.";
        foreach (var c in name)
        {
            if (!(char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.'))
                return $"Profile name contains an invalid character '{c}'. Allowed: letters, digits, space, '-', '_', '.'.";
        }
        if (name[0] == ' ' || name[^1] == ' ') return "Profile name must not start or end with a space.";
        if (name[^1] == '.') return "Profile name must not end with '.'.";
        if (name.All(c => c == '.')) return "Profile name must not consist of dots only.";
        var stem = name.Split('.')[0].TrimEnd();
        if (Reserved.Contains(stem)) return $"\"{name}\" is a reserved Windows file name.";
        if (NameEquals(name, NoneFolder)) return $"\"{NoneFolder}\" is reserved.";
        return null;
    }

    public static string Validate(string? name)
    {
        var error = GetError(name);
        if (error != null) throw new LeagueCfgException(ExitCode.InvalidArguments, error);
        return name!;
    }
}

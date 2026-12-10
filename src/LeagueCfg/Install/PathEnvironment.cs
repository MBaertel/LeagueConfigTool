namespace LeagueCfg.Install;

/// <summary>Pure helpers for editing a PATH string (';'-separated).</summary>
public static class PathEnvironment
{
    public static bool Contains(string path, string dir) =>
        Split(path).Any(e => Same(e, dir));

    public static string Add(string path, string dir)
    {
        if (Contains(path, dir)) return path;
        var trimmed = path.TrimEnd(';');
        return trimmed.Length == 0 ? dir : trimmed + ";" + dir;
    }

    public static string Remove(string path, string dir) =>
        string.Join(";", path.Split(';').Where(e => !Same(e, dir)));

    private static IEnumerable<string> Split(string path) =>
        path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool Same(string entry, string dir) =>
        string.Equals(Normalize(entry), Normalize(dir), StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string p) =>
        Environment.ExpandEnvironmentVariables(p.Trim().Trim('"')).TrimEnd('\\');
}

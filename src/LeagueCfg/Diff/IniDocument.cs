using System.Text;

namespace LeagueCfg.Diff;

public sealed record IniEntry(string Section, string Key, string Value);

/// <summary>
/// Read-only INI parser for game.cfg/input.ini: keeps order and casing, tolerates leading blank lines,
/// duplicate keys and lines it does not understand. Never used to write files.
/// </summary>
public sealed class IniDocument
{
    public IReadOnlyList<IniEntry> Entries { get; }

    private IniDocument(List<IniEntry> entries) => Entries = entries;

    public static IniDocument Parse(byte[] bytes) => Parse(Decode(bytes));

    public static IniDocument Parse(string text)
    {
        var entries = new List<IniEntry>();
        var section = "";
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r').Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line[0] == '[' && line[^1] == ']')
            {
                section = line[1..^1].Trim();
                continue;
            }
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            entries.Add(new IniEntry(section, line[..eq].Trim(), line[(eq + 1)..].Trim()));
        }
        return new IniDocument(entries);
    }

    /// <summary>First value of a key (keys and sections are case-sensitive).</summary>
    public string? Get(string section, string key) =>
        Entries.FirstOrDefault(e => e.Section == section && e.Key == key)?.Value;

    private static string Decode(byte[] bytes)
    {
        // Detects UTF-8/UTF-16 BOMs; otherwise UTF-8 (the files are ASCII in practice).
        using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}

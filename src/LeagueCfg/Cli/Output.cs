namespace LeagueCfg.Cli;

/// <summary>Console output. Normal text goes to stdout, warnings and errors to stderr.</summary>
public sealed class Output(TextWriter stdout, TextWriter stderr)
{
    public static Output Console() => new(System.Console.Out, System.Console.Error);

    public TextWriter Out => stdout;

    public void Line(string text = "") => stdout.WriteLine(text);

    public void Warn(string text, IEnumerable<string>? details = null)
    {
        stderr.WriteLine("Warning: " + text);
        if (details != null)
            foreach (var d in details) stderr.WriteLine("  " + d);
    }

    public void Error(string text) => stderr.WriteLine("Error: " + text);
}

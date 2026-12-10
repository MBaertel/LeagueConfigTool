using LeagueCfg.Cli;
using LeagueCfg.Core;

namespace LeagueCfg.Diff;

public static class DiffRenderer
{
    public const int MaxKeyLines = 20;

    public static void Render(DiffResult diff, Output output, bool verbose, string arrow = "→")
    {
        foreach (var f in diff.Files.Where(f => f.Status != FileStatus.Unchanged))
        {
            var path = Display.Path(f.Path);
            if (f.Status == FileStatus.Added)
            {
                output.Line($"  {path}: added");
                continue;
            }
            if (f.KeyChanges is { Count: 0 })
            {
                output.Line($"  {path}: changed (formatting only)");
                continue;
            }
            output.Line($"  {path}: changed");
            if (f.KeyChanges == null) continue;

            var shown = verbose ? f.KeyChanges : f.KeyChanges.Take(MaxKeyLines);
            foreach (var k in shown) output.Line("    " + FormatKey(k, arrow));
            var hidden = f.KeyChanges.Count - (verbose ? f.KeyChanges.Count : Math.Min(MaxKeyLines, f.KeyChanges.Count));
            if (hidden > 0) output.Line($"    ... and {hidden} more (use --verbose to show all)");
        }

        var unchanged = diff.Files.Count(f => f.Status == FileStatus.Unchanged);
        if (unchanged > 0) output.Line($"  ({unchanged} file{(unchanged == 1 ? "" : "s")} unchanged)");
    }

    public static string FormatKey(KeyChange k, string arrow = "→") => k.Kind switch
    {
        KeyChangeKind.Changed => $"[{k.Section}] {k.Key}: {Show(k.Old)} {arrow} {Show(k.New)}",
        KeyChangeKind.Added => $"[{k.Section}] {k.Key}: added ({Show(k.New)})",
        _ => $"[{k.Section}] {k.Key}: removed (was {Show(k.Old)})",
    };

    private static string Show(string? v) => string.IsNullOrEmpty(v) ? "(empty)" : v;
}

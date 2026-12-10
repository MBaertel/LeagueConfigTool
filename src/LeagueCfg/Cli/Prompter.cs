using System.Text;

namespace LeagueCfg.Cli;

public interface IPrompter
{
    /// <summary>Asks a yes/no question; only "y"/"yes" is yes. Non-interactive sessions always get "no".</summary>
    bool Confirm(string question);

    /// <summary>Reads a secret without echoing it.</summary>
    string ReadSecret(string prompt);
}

public sealed class ConsolePrompter : IPrompter
{
    public bool Confirm(string question)
    {
        Console.Out.Write(question + " ");
        if (Console.IsInputRedirected)
        {
            Console.Out.WriteLine("(non-interactive: no)");
            return false;
        }
        var answer = Console.ReadLine()?.Trim().ToLowerInvariant();
        return answer is "y" or "yes";
    }

    public string ReadSecret(string prompt)
    {
        Console.Out.Write(prompt);
        if (Console.IsInputRedirected)
            return Console.ReadLine() ?? "";

        var sb = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace)
            {
                if (sb.Length > 0) sb.Length--;
                continue;
            }
            if (!char.IsControl(key.KeyChar)) sb.Append(key.KeyChar);
        }
        Console.Out.WriteLine();
        return sb.ToString();
    }
}

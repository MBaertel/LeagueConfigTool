using System.Diagnostics;

namespace LeagueCfg.League;

public interface IProcessChecker
{
    /// <summary>Names of running League processes; empty when none run.</summary>
    IReadOnlyList<string> RunningLeagueProcesses();
}

public sealed class LeagueProcessChecker : IProcessChecker
{
    public static readonly string[] ProcessNames = ["LeagueClient", "LeagueClientUx", "League of Legends"];

    public IReadOnlyList<string> RunningLeagueProcesses()
    {
        var running = new List<string>();
        foreach (var name in ProcessNames)
        {
            var procs = Process.GetProcessesByName(name);
            if (procs.Length > 0) running.Add(name);
            foreach (var p in procs) p.Dispose();
        }
        return running;
    }
}

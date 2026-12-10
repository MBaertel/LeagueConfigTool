using System.Text;
using LeagueCfg.Cli;
using LeagueCfg.Core;
using LeagueCfg.League;
using LeagueCfg.Logging;
using LeagueCfg.Services;
using LeagueCfg.Storage;

namespace LeagueCfg.Tests;

public sealed class ScriptedPrompter : IPrompter
{
    private readonly Queue<bool> _answers = new();
    public List<string> Questions { get; } = [];
    public string Secret { get; set; } = "";

    public ScriptedPrompter Answer(params bool[] answers)
    {
        foreach (var a in answers) _answers.Enqueue(a);
        return this;
    }

    public bool Confirm(string question)
    {
        Questions.Add(question);
        return _answers.Count > 0 && _answers.Dequeue();
    }

    public string ReadSecret(string prompt) => Secret;
}

public sealed class FakeProcesses : IProcessChecker
{
    public List<string> Running { get; } = [];
    public IReadOnlyList<string> RunningLeagueProcesses() => Running;
}

public sealed class FakeClock : IClock
{
    public DateTime UtcNow { get; set; } = new(2026, 12, 10, 20, 0, 0, DateTimeKind.Utc);
    public void Advance(TimeSpan by) => UtcNow += by;
}

/// <summary>A temp folder with a fake League install (synthetic config, no real account data) and a storage root.</summary>
public sealed class TestEnv : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "leaguecfg-tests", Guid.NewGuid().ToString("N"));
    public string LeagueRoot => Path.Combine(Root, "League of Legends");
    public string ConfigDir => Path.Combine(LeagueRoot, "Config");
    public StoragePaths Paths { get; }
    public ScriptedPrompter Prompter { get; } = new();
    public FakeProcesses Processes { get; } = new();
    public FakeClock Clock { get; } = new();
    public StringWriter Out { get; } = new();
    public StringWriter Err { get; } = new();

    public TestEnv(bool withConfig = true)
    {
        Paths = new StoragePaths(Path.Combine(Root, "storage"));
        Directory.CreateDirectory(Paths.Root);
        new SettingsStore(Paths).Save(new Settings { LeaguePath = LeagueRoot });
        if (withConfig) WriteDefaultConfig();
    }

    public ToolContext Ctx() => new(Paths, new Output(Out, Err), Prompter, Processes, Clock, FileLogger.None)
    {
        LeagueMetadataFile = Path.Combine(Root, "no-metadata.yaml"),
    };

    public static string GameCfg(int width = 1920, string cfgVersion = "15.24.1", string extra = "") =>
        "\r\n\r\n[General]\r\n" +
        $"Width={width}\r\nHeight=1080\r\nWindowMode=2\r\nCfgVersion={cfgVersion}\r\n" +
        "[Volume]\r\nMasterVolume=0.5000\r\n" + extra;

    public static string InputIni(string q = "[q]") =>
        $"[GameEvents]\r\nevtCastSpell1={q}\r\nevtUseItem1=[1]\r\nevtToggleMinionHealthBars=\r\n[HUDEvents]\r\nevtSysMenu=[Esc]\r\n";

    public void WriteDefaultConfig()
    {
        Write("game.cfg", GameCfg());
        Write("input.ini", InputIni());
        Write("PersistedSettings.json", "{\"description\":\"live\",\"files\":[]}");
        Write("LCULocalPreferences.yaml", "lol-audio:\n    data:\n        masterVolume: 0.5\n    schemaVersion: 1\n");
        Write("ItemSets.json", "{\"accountId\":1,\"itemSets\":[],\"timestamp\":0}");
        Write("Global/Recommended/set.json", "{}");
    }

    public void Write(string rel, string content)
    {
        var path = Path.Combine(ConfigDir, rel.Replace('/', '\\'));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal);
        File.WriteAllText(path, content, new UTF8Encoding(false));
    }

    public string Read(string rel) => File.ReadAllText(Path.Combine(ConfigDir, rel.Replace('/', '\\')));

    public bool Exists(string rel) => File.Exists(Path.Combine(ConfigDir, rel.Replace('/', '\\')));

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException) { }
    }
}

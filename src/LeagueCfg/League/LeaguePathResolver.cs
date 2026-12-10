using System.Text.RegularExpressions;
using LeagueCfg.Core;

namespace LeagueCfg.League;

public sealed record LeagueInstall(string Root, string Source)
{
    public string ConfigDir => Path.Combine(Root, "Config");
}

/// <summary>League path detection (SPEC §9).</summary>
public sealed partial class LeaguePathResolver(string? configuredPath, string? metadataFile = null, string? defaultPath = null)
{
    public const string DefaultMetadataFile =
        @"C:\ProgramData\Riot Games\Metadata\league_of_legends.live\league_of_legends.live.product_settings.yaml";

    public const string DefaultInstallPath = @"C:\Riot Games\League of Legends";

    [GeneratedRegex(@"^\s*product_install_full_path\s*:\s*[""']?(?<path>[^""'\r\n]+?)[""']?\s*$", RegexOptions.Multiline)]
    private static partial Regex InstallPathLine();

    public LeagueInstall Resolve()
    {
        var candidate = Candidate();
        if (!File.Exists(Path.Combine(candidate.ConfigDir, "game.cfg")))
        {
            throw new LeagueCfgException(ExitCode.GeneralError,
                $"No League config found at \"{candidate.ConfigDir}\" (from {candidate.Source}). " +
                "Set the install folder with: leaguecfg set leaguePath <path>");
        }
        return candidate;
    }

    public LeagueInstall Candidate()
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
            return new LeagueInstall(Normalize(Environment.ExpandEnvironmentVariables(configuredPath)), "setting leaguePath");

        var fromMetadata = ReadMetadata(metadataFile ?? DefaultMetadataFile);
        if (fromMetadata != null)
            return new LeagueInstall(fromMetadata, "Riot Client metadata");

        return new LeagueInstall(Normalize(defaultPath ?? DefaultInstallPath), "default path");
    }

    internal static string? ReadMetadata(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var m = InstallPathLine().Match(File.ReadAllText(file));
            return m.Success ? Normalize(m.Groups["path"].Value) : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private static string Normalize(string path) =>
        Path.GetFullPath(path.Trim().Replace('/', '\\')).TrimEnd('\\');
}

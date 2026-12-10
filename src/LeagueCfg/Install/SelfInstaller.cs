using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using LeagueCfg.Cli;
using LeagueCfg.Core;
using LeagueCfg.Logging;
using LeagueCfg.Storage;
using Microsoft.Win32;

namespace LeagueCfg.Install;

/// <summary>Silent machine-wide self-install, upgrade and uninstall (SPEC §8).</summary>
public static class SelfInstaller
{
    private const string EnvironmentKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment";
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\leaguecfg";
    public const string InstallCommand = "install";
    public const string UninstallCommand = "uninstall";

    /// <summary>Hidden option for the elevated part of uninstall.</summary>
    public const string SystemOnlyOption = "--system-only";

    public static string InstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "leaguecfg");

    public static string InstalledExe => Path.Combine(InstallDir, "leaguecfg.exe");

    public static bool IsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public static Version? InstalledVersion(string exe)
    {
        if (!File.Exists(exe)) return null;
        var info = FileVersionInfo.GetVersionInfo(exe);
        return Version.TryParse(info.FileVersion, out var v) ? v : new Version(0, 0);
    }

    /// <summary>True when nothing is installed or the installed exe is older.</summary>
    public static bool NeedsInstall(Version current, Version? installed) =>
        installed == null || Normalize(installed) < Normalize(current);

    private static Version Normalize(Version v) =>
        new(v.Major, Math.Max(v.Minor, 0), Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    private static bool IsInInstallDir(string exe) =>
        string.Equals(Path.GetDirectoryName(Path.GetFullPath(exe))?.TrimEnd('\\'), InstallDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Runs before every command: installs or upgrades in an elevated child process when needed.
    /// Never blocks the requested command; a declined UAC prompt just means "try again next run".
    /// </summary>
    public static void OnStartup(string[] args, Output output, FileLogger log)
    {
#if DEBUG
        // Development builds never self-install; otherwise every run would show a UAC prompt.
        _ = args; _ = output; _ = log;
        return;
#else
        if (args.Length > 0 && args[0] is InstallCommand or UninstallCommand) return;
        var exe = Environment.ProcessPath;
        if (exe == null || IsInInstallDir(exe)) return;

        var installed = InstalledVersion(InstalledExe);
        if (!NeedsInstall(ToolInfo.ParsedVersion, installed)) return;

        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = $"{InstallCommand} --from \"{exe}\" --quiet",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (p == null) return;
            if (!p.WaitForExit(TimeSpan.FromSeconds(60)))
            {
                log.Warn("self-install did not finish within 60 s");
                return;
            }
            log.Info($"self-install exit code {p.ExitCode}");
            if (p.ExitCode == 0 && installed == null)
                output.Line("Installed. Open a new terminal to use 'leaguecfg' from anywhere.");
        }
        catch (Win32Exception ex)
        {
            log.Info($"self-install not run: {ex.Message}"); // UAC declined or not available
        }
#endif
    }

    /// <summary>install [--from path]: copy the exe, add PATH, register in Apps &amp; Features.</summary>
    public static ExitCode Install(string? from, bool quiet, Output output, FileLogger log)
    {
        var source = Path.GetFullPath(from ?? Environment.ProcessPath ?? throw new InvalidOperationException("Unknown exe path."));
        if (!IsElevated)
        {
            var elevated = RunElevated($"{InstallCommand} --from \"{source}\" --quiet", output);
            if (elevated == ExitCode.Success && !quiet)
                output.Line($"Installed leaguecfg {ToolInfo.Version} to {InstallDir}. Open a new terminal to use 'leaguecfg' from anywhere.");
            return elevated;
        }

        Directory.CreateDirectory(InstallDir);
        if (!string.Equals(source, InstalledExe, StringComparison.OrdinalIgnoreCase))
        {
            var staged = InstalledExe + ".new";
            File.Copy(source, staged, overwrite: true);
            try
            {
                Retry(() =>
                {
                    if (File.Exists(InstalledExe)) File.Replace(staged, InstalledExe, null, ignoreMetadataErrors: true);
                    else File.Move(staged, InstalledExe);
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Another instance is running the installed exe; try again next run.
                AtomicFile.TryDelete(staged);
                log.Warn($"install: exe in use, giving up: {ex.Message}");
                if (!quiet) output.Error($"The installed leaguecfg.exe is in use: {ex.Message}");
                return ExitCode.GeneralError;
            }
        }

        AddToSystemPath(InstallDir);
        RegisterUninstallEntry();
        BroadcastEnvironmentChange();
        log.Info($"installed {ToolInfo.Version} to {InstallDir}");
        if (!quiet)
            output.Line($"Installed leaguecfg {ToolInfo.Version} to {InstallDir}. Open a new terminal to use 'leaguecfg' from anywhere.");
        return ExitCode.Success;
    }

    /// <summary>uninstall: asks about the storage folder, then removes exe, PATH entry and Apps &amp; Features entry (elevated).</summary>
    public static ExitCode Uninstall(bool systemOnly, IPrompter prompter, Output output, FileLogger log)
    {
        if (systemOnly)
            return RemoveSystemParts(log);

        var storage = StorageLocator.Resolve().Root;
        var deleteStorage = prompter.Confirm($"Also delete your profiles, backups and settings in {storage}? [y/N]");

        var result = IsElevated ? RemoveSystemParts(log) : RunElevated($"{UninstallCommand} {SystemOnlyOption}", output);
        if (result != ExitCode.Success) return result;

        if (deleteStorage)
        {
            foreach (var dir in new[] { storage, StorageLocator.LocationDir }.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    output.Warn($"Could not delete {dir}: {ex.Message}");
                }
            }
        }
        output.Line("leaguecfg was uninstalled." + (deleteStorage ? "" : $" Your profiles are still in {storage}."));
        return ExitCode.Success;
    }

    private static ExitCode RemoveSystemParts(FileLogger log)
    {
        using (var env = Registry.LocalMachine.OpenSubKey(EnvironmentKey, writable: true))
        {
            if (env?.GetValue("Path", "", RegistryValueOptions.DoNotExpandEnvironmentNames) is string path
                && PathEnvironment.Contains(path, InstallDir))
            {
                env.SetValue("Path", PathEnvironment.Remove(path, InstallDir), env.GetValueKind("Path"));
            }
        }
        Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        BroadcastEnvironmentChange();

        if (Directory.Exists(InstallDir))
        {
            // The installed exe may be running (this process or its parent): delete it after a short delay.
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 6 127.0.0.1 >nul & rmdir /s /q \"{InstallDir}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WorkingDirectory = Path.GetTempPath(),
            })?.Dispose();
        }
        log.Info("uninstalled");
        return ExitCode.Success;
    }

    private static ExitCode RunElevated(string arguments, Output output)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Unknown exe path.");
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = arguments,
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (p == null) return ExitCode.GeneralError;
            p.WaitForExit();
            return p.ExitCode == 0 ? ExitCode.Success : (ExitCode)p.ExitCode;
        }
        catch (Win32Exception)
        {
            output.Error("Administrator rights are needed for this. The Windows prompt was declined.");
            return ExitCode.Cancelled;
        }
    }

    private static void AddToSystemPath(string dir)
    {
        using var env = Registry.LocalMachine.OpenSubKey(EnvironmentKey, writable: true)
            ?? throw new InvalidOperationException("System environment key not found.");
        var path = env.GetValue("Path", "", RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "";
        if (PathEnvironment.Contains(path, dir)) return;
        var kind = env.GetValueNames().Contains("Path", StringComparer.OrdinalIgnoreCase) ? env.GetValueKind("Path") : RegistryValueKind.ExpandString;
        env.SetValue("Path", PathEnvironment.Add(path, dir), kind);
    }

    private static void RegisterUninstallEntry()
    {
        using var key = Registry.LocalMachine.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "leaguecfg");
        key.SetValue("DisplayVersion", ToolInfo.Version);
        key.SetValue("Publisher", "leaguecfg");
        key.SetValue("InstallLocation", InstallDir);
        key.SetValue("DisplayIcon", InstalledExe);
        key.SetValue("UninstallString", $"\"{InstalledExe}\" {UninstallCommand}");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        if (File.Exists(InstalledExe))
            key.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
    }

    private static void Retry(Action action)
    {
        for (var i = 1; ; i++)
        {
            try { action(); return; }
            catch (Exception ex) when (i < 10 && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(500);
            }
        }
    }

    private const uint WmSettingChange = 0x001A;
    private const uint SmtoAbortIfHung = 0x0002;
    private static readonly IntPtr HwndBroadcast = new(0xFFFF);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam,
        uint flags, uint timeoutMs, out UIntPtr result);

    private static void BroadcastEnvironmentChange() =>
        SendMessageTimeout(HwndBroadcast, WmSettingChange, UIntPtr.Zero, "Environment", SmtoAbortIfHung, 5000, out _);
}

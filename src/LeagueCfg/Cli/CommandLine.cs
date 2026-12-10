using System.CommandLine;
using LeagueCfg.Cloud;
using LeagueCfg.Core;
using LeagueCfg.Install;
using LeagueCfg.Services;
using LeagueCfg.Switching;

namespace LeagueCfg.Cli;

/// <summary>Command tree (SPEC §2). Each action maps exceptions to exit codes.</summary>
public static class CommandLine
{
    public static async Task<int> RunAsync(string[] args, Func<ToolContext>? contextFactory = null)
    {
        var root = Build(contextFactory ?? ToolContext.CreateDefault);
        var parsed = root.Parse(args.Length == 0 ? ["--help"] : args);
        if (parsed.Errors.Count > 0)
        {
            var errors = parsed.Errors.Select(e => e.Message).ToList();
            if (errors.Count > 1) errors.RemoveAll(m => m.StartsWith("Required command", StringComparison.Ordinal));
            foreach (var e in errors) Console.Error.WriteLine("Error: " + e);
            Console.Error.WriteLine("Run 'leaguecfg --help' for usage.");
            return (int)ExitCode.InvalidArguments;
        }
        return await parsed.InvokeAsync();
    }

    public static RootCommand Build(Func<ToolContext> contextFactory)
    {
        var root = new RootCommand("leaguecfg: save, switch and share League of Legends configuration profiles.\n" +
                                   "Close the League client before switching profiles.");

        Func<ParseResult, CancellationToken, Task<int>> Act(Func<ParseResult, ToolContext, CancellationToken, Task<ExitCode>> body) =>
            async (pr, ct) =>
            {
                ToolContext? ctx = null;
                try
                {
                    ctx = contextFactory();
                    ctx.Log.Info("command: " + pr.CommandResult.Command.Name);
                    var code = await body(pr, ctx, ct);
                    ctx.Log.Info($"exit {(int)code}");
                    return (int)code;
                }
                catch (LeagueCfgException ex)
                {
                    if (ex.Code != ExitCode.Cancelled) Console.Error.WriteLine("Error: " + ex.Message);
                    else Console.Error.WriteLine(ex.Message);
                    ctx?.Log.Warn($"exit {(int)ex.Code}: {ex.Message}");
                    return (int)ex.Code;
                }
                catch (OperationCanceledException)
                {
                    Console.Error.WriteLine("Cancelled.");
                    return (int)ExitCode.Cancelled;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("Error: " + ex.Message);
                    ctx?.Log.Error("unexpected error", ex);
                    return (int)ExitCode.GeneralError;
                }
            };

        Func<ParseResult, CancellationToken, Task<int>> Sync(Func<ParseResult, ToolContext, ExitCode> body) =>
            Act((pr, ctx, _) => Task.FromResult(body(pr, ctx)));

        Argument<string> NameArg(string description = "Profile name") => new("name") { Description = description };

        // list
        {
            var backups = new Option<string?>("--backups")
            {
                Description = "List safety backups (of all profiles, or of one) with their index",
                Arity = ArgumentArity.ZeroOrOne,
                HelpName = "name",
            };
            var cmd = new Command("list", "List local profiles") { backups };
            cmd.SetAction(Sync((pr, ctx) => pr.GetResult(backups) != null
                ? new ProfileService(ctx).ListBackups(pr.GetValue(backups))
                : new ProfileService(ctx).List()));
            root.Subcommands.Add(cmd);
        }

        // create / backup
        {
            var name = NameArg();
            var cmd = new Command("create", "Save the live Config folder as a profile") { name };
            cmd.Aliases.Add("backup");
            cmd.SetAction(Sync((pr, ctx) => new ProfileService(ctx).Create(pr.GetValue(name)!)));
            root.Subcommands.Add(cmd);
        }

        // switch / restore
        {
            var name = NameArg("Profile name (with --backup: the profile whose safety backups to use, or _none)");
            var backup = new Option<int?>("--backup")
            {
                Description = "Apply safety backup n of that profile instead (1 = newest, the default)",
                Arity = ArgumentArity.ZeroOrOne,
                HelpName = "n",
            };
            var verbose = new Option<bool>("--verbose", "-v") { Description = "Show all changed keys" };
            var cmd = new Command("switch", "Apply a profile to the live Config folder") { name, backup, verbose };
            cmd.Aliases.Add("restore");
            cmd.SetAction(Sync((pr, ctx) =>
            {
                int? index = pr.GetResult(backup) != null ? pr.GetValue(backup) ?? 1 : null;
                return new SwitchService(ctx).Run(pr.GetValue(name)!, index, pr.GetValue(verbose));
            }));
            root.Subcommands.Add(cmd);
        }

        // delete
        {
            var name = NameArg();
            var remote = new Option<bool>("--remote") { Description = "Also delete the cloud copy" };
            var cmd = new Command("delete", "Delete a profile") { name, remote };
            cmd.SetAction(Act((pr, ctx, ct) =>
                new DeleteService(ctx, new SyncService(ctx)).RunAsync(pr.GetValue(name)!, pr.GetValue(remote), ct)));
            root.Subcommands.Add(cmd);
        }

        // status
        {
            var cmd = new Command("status", "Show paths, active profile, drift, League and cloud state");
            cmd.SetAction(Sync((_, ctx) => new ProfileService(ctx).Status()));
            root.Subcommands.Add(cmd);
        }

        // export
        {
            var name = NameArg();
            var output = new Option<string?>("--out") { Description = "Target folder (default: setting exportPath, else the Desktop)", HelpName = "dir" };
            var cmd = new Command("export", "Copy a profile zip to a folder") { name, output };
            cmd.SetAction(Sync((pr, ctx) => new ProfileService(ctx).Export(pr.GetValue(name)!, pr.GetValue(output))));
            root.Subcommands.Add(cmd);
        }

        // import
        {
            var zip = new Argument<string>("zip") { Description = "Path of a profile zip" };
            var newName = new Option<string?>("--name") { Description = "Profile name (default: the name in the zip)", HelpName = "name" };
            var cmd = new Command("import", "Add a profile zip as a local profile") { zip, newName };
            cmd.SetAction(Sync((pr, ctx) => new ProfileService(ctx).Import(pr.GetValue(zip)!, pr.GetValue(newName))));
            root.Subcommands.Add(cmd);
        }

        // push / pull / remote
        {
            var name = NameArg();
            var cmd = new Command("push", "Upload a profile to the cloud folder (newer wins)") { name };
            cmd.SetAction(Act((pr, ctx, ct) => new SyncService(ctx).PushAsync(pr.GetValue(name)!, ct)));
            root.Subcommands.Add(cmd);
        }
        {
            var name = NameArg();
            var cmd = new Command("pull", "Download a profile from the cloud folder (newer wins); does not change live settings") { name };
            cmd.SetAction(Act((pr, ctx, ct) => new SyncService(ctx).PullAsync(pr.GetValue(name)!, ct)));
            root.Subcommands.Add(cmd);
        }
        {
            var cmd = new Command("remote", "List profiles in the cloud folder and compare them with local copies");
            cmd.SetAction(Act((_, ctx, ct) => new SyncService(ctx).RemoteAsync(ct)));
            root.Subcommands.Add(cmd);
        }

        // get / set
        {
            var key = new Argument<string?>("key") { Description = "Setting name (omit to show all)", Arity = ArgumentArity.ZeroOrOne };
            var cmd = new Command("get", "Show tool settings") { key };
            cmd.SetAction(Sync((pr, ctx) => new SettingsService(ctx).Get(pr.GetValue(key))));
            root.Subcommands.Add(cmd);
        }
        {
            var key = new Argument<string>("key") { Description = "Setting name" };
            var value = new Argument<string?>("value")
            {
                Description = "New value; \"\" clears it. Omit for cloud.password to type it hidden.",
                Arity = ArgumentArity.ZeroOrOne,
            };
            var cmd = new Command("set", "Change a tool setting") { key, value };
            cmd.SetAction(Sync((pr, ctx) => new SettingsService(ctx).Set(pr.GetValue(key)!, pr.GetValue(value))));
            root.Subcommands.Add(cmd);
        }

        // install / uninstall
        {
            var from = new Option<string?>("--from") { Description = "Exe to install (default: this one)", HelpName = "path" };
            var quiet = new Option<bool>("--quiet") { Hidden = true };
            var cmd = new Command(SelfInstaller.InstallCommand, "Install leaguecfg to Program Files and add it to PATH") { from, quiet };
            cmd.SetAction(Sync((pr, ctx) => SelfInstaller.Install(pr.GetValue(from), pr.GetValue(quiet), ctx.Output, ctx.Log)));
            root.Subcommands.Add(cmd);
        }
        {
            var systemOnly = new Option<bool>(SelfInstaller.SystemOnlyOption) { Hidden = true };
            var cmd = new Command(SelfInstaller.UninstallCommand, "Remove the installed exe and the PATH entry") { systemOnly };
            cmd.SetAction(Sync((pr, ctx) => SelfInstaller.Uninstall(pr.GetValue(systemOnly), ctx.Prompter, ctx.Output, ctx.Log)));
            root.Subcommands.Add(cmd);
        }

        return root;
    }
}

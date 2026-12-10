using System.Text;
using LeagueCfg.Cli;
using LeagueCfg.Install;
using LeagueCfg.Logging;
using LeagueCfg.Storage;

Console.OutputEncoding = Encoding.UTF8;

FileLogger log;
try
{
    log = new FileLogger(StorageLocator.Resolve().LogsDir);
}
catch (Exception)
{
    log = FileLogger.None;
}

SelfInstaller.OnStartup(args, Output.Console(), log);
return await CommandLine.RunAsync(args);

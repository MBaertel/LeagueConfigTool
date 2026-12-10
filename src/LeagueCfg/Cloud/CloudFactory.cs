using System.Security.Cryptography;
using LeagueCfg.Core;
using LeagueCfg.Services;

namespace LeagueCfg.Cloud;

public static class CloudFactory
{
    public static IndexedCloudProvider Create(ToolContext ctx)
    {
        var c = ctx.Settings.Cloud;
        switch (c.Provider)
        {
            case "onedrive":
                return new IndexedCloudProvider(new FolderTransport(Require(c.Path, "cloud.path")));

            case "ftps":
                return new IndexedCloudProvider(new FtpsTransport(
                    Require(c.Host, "cloud.host"), c.Port, Require(c.User, "cloud.user"), Password(ctx), c.Path));

            case "sftp":
                return new IndexedCloudProvider(new SftpTransport(
                    Require(c.Host, "cloud.host"), c.Port, Require(c.User, "cloud.user"), Password(ctx), c.Path,
                    c.SftpHostKey,
                    confirmNewKey: fp => ctx.Prompter.Confirm(
                        $"The SFTP server's host key fingerprint is {fp}. Trust it and pin it for future connections? [y/N]"),
                    pinKey: fp =>
                    {
                        ctx.Settings.Cloud.SftpHostKey = fp;
                        ctx.SaveSettings();
                        ctx.Output.Line("Host key pinned (cloud.sftpHostKey).");
                    }));

            default:
                throw new LeagueCfgException(ExitCode.CloudError,
                    "No cloud provider configured. Set one with: leaguecfg set cloud.provider onedrive|ftps|sftp");
        }
    }

    private static string Require(string? value, string key) =>
        string.IsNullOrWhiteSpace(value)
            ? throw new LeagueCfgException(ExitCode.CloudError, $"{key} is not set. Set it with: leaguecfg set {key} <value>")
            : value;

    private static string Password(ToolContext ctx)
    {
        try
        {
            return ctx.Settings.CloudPassword()
                ?? throw new LeagueCfgException(ExitCode.CloudError, "cloud.password is not set. Set it with: leaguecfg set cloud.password");
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            throw new LeagueCfgException(ExitCode.CloudError,
                "cloud.password cannot be decrypted (it was saved by another Windows user or PC). Set it again with: leaguecfg set cloud.password", ex);
        }
    }
}

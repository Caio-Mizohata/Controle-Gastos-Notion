using Microsoft.AspNetCore.DataProtection;

namespace ControleGastos.Api.Common.Security;

public static class DataProtectionSetup
{
    /// <summary>
    /// Keeps the keys in a known folder (DataProtection:KeysPath). Losing them makes the saved
    /// Notion tokens unreadable, so the folder must survive deploys and be backed up.
    /// </summary>
    public static IServiceCollection AddPersistentDataProtection(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var configured = configuration["DataProtection:KeysPath"];
        var path = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".controle-gastos", "keys")
            : configured;

        var builder = services.AddDataProtection()
            .SetApplicationName("ControleGastos")
            .PersistKeysToFileSystem(new DirectoryInfo(path));

        if (OperatingSystem.IsWindows())
        {
            builder.ProtectKeysWithDpapi();
        }

        return services;
    }
}

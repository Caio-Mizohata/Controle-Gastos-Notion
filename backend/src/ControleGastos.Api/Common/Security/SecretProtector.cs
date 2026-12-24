using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace ControleGastos.Api.Common.Security;

public interface ISecretProtector
{
    string Protect(Guid userId, string plaintext);

    /// <summary>Returns null when there is no value or it cannot be decrypted for this user.</summary>
    string? Unprotect(Guid userId, string? protectedValue);
}

public sealed class DataProtectionSecretProtector(
    IDataProtectionProvider provider,
    ILogger<DataProtectionSecretProtector> logger) : ISecretProtector
{
    public string Protect(Guid userId, string plaintext) => CreateProtector(userId).Protect(plaintext);

    public string? Unprotect(Guid userId, string? protectedValue)
    {
        if (string.IsNullOrWhiteSpace(protectedValue))
        {
            return null;
        }

        try
        {
            return CreateProtector(userId).Unprotect(protectedValue);
        }
        catch (CryptographicException ex)
        {
            logger.LogError(ex, "Segredo do usuário {UserId} não pôde ser decifrado", userId);
            return null;
        }
    }

    // The user id is part of the purpose, so a value copied to another account does not decrypt.
    private IDataProtector CreateProtector(Guid userId) =>
        provider.CreateProtector("ControleGastos.Secrets.v2", userId.ToString("D"));
}

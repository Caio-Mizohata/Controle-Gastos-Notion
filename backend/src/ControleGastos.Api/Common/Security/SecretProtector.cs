using Microsoft.AspNetCore.DataProtection;

namespace ControleGastos.Api.Common.Security;

public interface ISecretProtector
{
    string Protect(string plaintext);
    string? Unprotect(string? protectedValue);
}

public sealed class DataProtectionSecretProtector(IDataProtectionProvider provider) : ISecretProtector
{
    private readonly IDataProtector _protector = provider.CreateProtector("ControleGastos.Secrets.v1");

    public string Protect(string plaintext) => _protector.Protect(plaintext);

    public string? Unprotect(string? protectedValue)
    {
        if (string.IsNullOrWhiteSpace(protectedValue))
        {
            return null;
        }

        try
        {
            return _protector.Unprotect(protectedValue);
        }
        catch
        {
            return null;
        }
    }
}

namespace ControleGastos.Api.Common.Security;

public static class PasswordPolicy
{
    public const int MinLength = 8;
    public const int MaxLength = 128;

    // 10 mil senhas mais comuns com 8+ caracteres (SecLists / NCSC, licença MIT).
    private static readonly Lazy<HashSet<string>> CommonPasswords = new(LoadCommonPasswords);

    /// <summary>Returns the error message, or null when the password is acceptable.</summary>
    public static string? Validate(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < MinLength)
        {
            return $"A senha deve ter pelo menos {MinLength} caracteres.";
        }

        if (password.Length > MaxLength)
        {
            return $"A senha deve ter no máximo {MaxLength} caracteres.";
        }

        return CommonPasswords.Value.Contains(password)
            ? "Esta senha é muito comum. Escolha outra."
            : null;
    }

    private static HashSet<string> LoadCommonPasswords()
    {
        using var stream = typeof(PasswordPolicy).Assembly.GetManifestResourceStream("common-passwords.txt")
            ?? throw new InvalidOperationException("Embedded resource common-passwords.txt not found.");
        using var reader = new StreamReader(stream);

        var passwords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is { } line)
        {
            passwords.Add(line);
        }

        return passwords;
    }
}

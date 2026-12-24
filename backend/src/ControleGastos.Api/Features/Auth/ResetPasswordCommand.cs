using System.Text;
using ControleGastos.Api.Common.Security;

namespace ControleGastos.Api.Features.Auth;

/// <summary>
/// Local recovery: dotnet run -- reset-password usuario@exemplo.com
/// The password is typed in the terminal, never passed as an argument.
/// </summary>
public static class ResetPasswordCommand
{
    public const string Name = "reset-password";

    public static async Task<int> RunAsync(IServiceProvider services, string email)
    {
        using var scope = services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IAuthRepository>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHashingService>();

        var user = await repository.FindByEmailAsync(email);
        if (user is null)
        {
            Console.Error.WriteLine("Conta não encontrada.");
            return 1;
        }

        var password = ReadHidden("Nova senha: ");
        if (PasswordPolicy.Validate(password) is { } error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }

        if (ReadHidden("Repita a nova senha: ") != password)
        {
            Console.Error.WriteLine("As senhas não conferem.");
            return 1;
        }

        await repository.UpdatePasswordAsync(user.Id, await hasher.HashAsync(password), keepTokenHash: null);
        Console.WriteLine("Senha redefinida. Todas as sessões da conta foram encerradas.");
        return 0;
    }

    private static string ReadHidden(string prompt)
    {
        Console.Write(prompt);
        if (Console.IsInputRedirected)
        {
            return Console.ReadLine() ?? string.Empty;
        }

        var text = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return text.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (text.Length > 0)
                {
                    text.Length--;
                }
            }
            else if (!char.IsControl(key.KeyChar))
            {
                text.Append(key.KeyChar);
            }
        }
    }
}

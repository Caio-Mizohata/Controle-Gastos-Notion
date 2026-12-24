namespace ControleGastos.Api.Features.Auth;

public sealed record RegisterRequest(string? Name, string? Email, string? Password);
public sealed record LoginRequest(string? Email, string? Password);
public sealed record ChangeEmailRequest(string? CurrentPassword, string? NewEmail);

public sealed record AuthUserDto(Guid Id, string Name, string Email);

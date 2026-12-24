using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Common.Security;
using ControleGastos.Api.Features.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ControleGastos.Api.Tests;

public sealed class AuthEndpointsTests : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Origin = "https://app.exemplo.com";
    private const string Email = "ana@exemplo.com";
    private const string Password = "girassol no telhado";

    private readonly InMemoryAuthRepository _repository = new();
    private readonly MutableClock _clock = new();
    private readonly LogSink _logs = new();
    private readonly WebApplicationFactory<Program> _baseFactory;
    private readonly WebApplicationFactory<Program> _factory;

    public AuthEndpointsTests(WebApplicationFactory<Program> factory)
    {
        _baseFactory = factory;
        _factory = CreateFactory(allowRegistration: true);
    }

    [Fact]
    public async Task Register_StartsSessionWithProtectedCookieAndNoTokenInBody()
    {
        using var client = CreateClient();

        var response = await RegisterAsync(client, "  Ana@Exemplo.com ");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith($"{TestAuth.CookieName}=", cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);

        var token = ReadToken(response);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(token, body);
        Assert.DoesNotContain("argon2", body);
        Assert.Equal(SessionManager.HashToken(token), Assert.Single(_repository.Sessions).Key);
        Assert.StartsWith("$argon2id$", Assert.Single(_repository.Users).Value.PasswordHash);

        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal(Email, me.GetProperty("email").GetString());
    }

    [Fact]
    public async Task Register_WhenClosed_Returns403()
    {
        using var closed = CreateFactory(allowRegistration: false);
        using var client = CreateClient(closed);

        var response = await RegisterAsync(client);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(_repository.Users);
        var health = await client.GetFromJsonAsync<JsonElement>("/api/health");
        Assert.False(health.GetProperty("registrationOpen").GetBoolean());
    }

    [Theory]
    [InlineData("", Email, Password)]
    [InlineData("Ana", "sem-arroba", Password)]
    [InlineData("Ana", "Ana <ana@exemplo.com>", Password)]
    [InlineData("Ana", Email, "curta")]
    [InlineData("Ana", Email, "password1")]
    public async Task Register_RejectsInvalidData(string name, string email, string password)
    {
        using var client = CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/register", new { name, email, password });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_repository.Users);
    }

    [Fact]
    public async Task Register_DuplicateEmail_Returns409()
    {
        using var client = CreateClient();
        await RegisterAsync(client);

        var response = await RegisterAsync(client, "ANA@exemplo.com");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Login_FailsIdenticallyForUnknownEmailAndWrongPassword()
    {
        using var client = CreateClient();
        await RegisterAsync(client);

        var wrongPassword = await LoginAsync(client, Email, "outra senha errada");
        var unknownEmail = await LoginAsync(client, "ninguem@exemplo.com", "outra senha errada");
        var tooLong = await LoginAsync(client, Email, new string('x', 10_000));

        foreach (var response in new[] { wrongPassword, unknownEmail, tooLong })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.False(response.Headers.Contains("Set-Cookie"));
            Assert.Equal(
                await wrongPassword.Content.ReadAsStringAsync(),
                await response.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task Login_ReplacesPreviousSession_AndLogoutRevokesOnServer()
    {
        using var client = CreateClient();
        var first = ReadToken(await RegisterAsync(client));
        var second = ReadToken(await LoginAsync(client));

        Assert.NotEqual(first, second);
        Assert.Equal(HttpStatusCode.Unauthorized, await GetMeStatusAsync(first));
        Assert.Equal(HttpStatusCode.OK, await GetMeStatusAsync(second));

        var logout = await client.PostAsync("/api/auth/logout", null);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await GetMeStatusAsync(second));
    }

    [Fact]
    public async Task LogoutAll_RevokesEveryDevice()
    {
        using var client = CreateClient();
        using var otherDevice = CreateClient();
        await RegisterAsync(client);
        await LoginAsync(otherDevice);

        var response = await client.PostAsync("/api/auth/logout-all", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(_repository.Sessions);
    }

    [Fact]
    public async Task Session_ExpiresWhenIdle()
    {
        using var client = CreateClient();
        var token = ReadToken(await RegisterAsync(client));

        _clock.Advance(TimeSpan.FromDays(7));

        Assert.Equal(HttpStatusCode.Unauthorized, await GetMeStatusAsync(token));
    }

    [Fact]
    public async Task Session_RenewsAtMostOnceADay_AndEndsAtAbsoluteLimit()
    {
        using var client = CreateClient();
        await RegisterAsync(client);

        _clock.Advance(TimeSpan.FromHours(23));
        Assert.False((await client.GetAsync("/api/auth/me")).Headers.Contains("Set-Cookie"));

        _clock.Advance(TimeSpan.FromHours(1));
        Assert.True((await client.GetAsync("/api/auth/me")).Headers.Contains("Set-Cookie"));

        for (var day = 2; day < 30; day++)
        {
            _clock.Advance(TimeSpan.FromDays(1));
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me")).StatusCode);
        }

        _clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task ChangePassword_RequiresCurrentPasswordAndRevokesOtherSessions()
    {
        const string newPassword = "novo girassol amarelo";
        using var client = CreateClient();
        using var otherDevice = CreateClient();
        await RegisterAsync(client);
        await LoginAsync(otherDevice);

        foreach (var currentPassword in new[] { null, "", "senha errada mesmo" })
        {
            var rejected = await client.PutAsJsonAsync("/api/settings/password", new { currentPassword, newPassword });
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        }

        var weak = await client.PutAsJsonAsync(
            "/api/settings/password", new { currentPassword = Password, newPassword = "12345678" });
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);

        var changed = await client.PutAsJsonAsync(
            "/api/settings/password", new { currentPassword = Password, newPassword });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await otherDevice.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(otherDevice)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(otherDevice, Email, newPassword)).StatusCode);
    }

    [Fact]
    public async Task ChangeEmail_RequiresPasswordRejectsTakenAndRevokesOtherSessions()
    {
        using var client = CreateClient();
        using var otherDevice = CreateClient();
        using var bruno = CreateClient();
        await RegisterAsync(client);
        await LoginAsync(otherDevice);
        await RegisterAsync(bruno, "bruno@exemplo.com");

        var wrong = await client.PutAsJsonAsync(
            "/api/auth/email", new { currentPassword = "errada demais", newEmail = "nova@exemplo.com" });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);

        var taken = await client.PutAsJsonAsync(
            "/api/auth/email", new { currentPassword = Password, newEmail = "bruno@exemplo.com" });
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await otherDevice.GetAsync("/api/auth/me")).StatusCode);

        var changed = await client.PutAsJsonAsync(
            "/api/auth/email", new { currentPassword = Password, newEmail = "nova@exemplo.com" });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal("nova@exemplo.com", me.GetProperty("email").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await otherDevice.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await bruno.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Login_ThrottlesByAccountWithoutAffectingOthers()
    {
        using var client = CreateClient();
        for (var i = 0; i < AccountAttemptLimiter.MaxAttempts; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client)).StatusCode);
        }

        var limited = await LoginAsync(client);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.Contains("Retry-After"));
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await LoginAsync(client, "outra@exemplo.com", Password)).StatusCode);
    }

    [Fact]
    public async Task Login_ThrottlesByIp()
    {
        using var client = CreateClient();
        for (var i = 0; i < AuthRateLimiting.MaxRequestsPerIp; i++)
        {
            // Invalid e-mail: counted by IP, without the cost of a hash.
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client, "invalido", "x")).StatusCode);
        }

        var limited = await LoginAsync(client, "invalido", "x");

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.True(limited.Headers.Contains("Retry-After"));
    }

    [Theory]
    [InlineData(false, null, HttpStatusCode.Forbidden)]
    [InlineData(false, Origin, HttpStatusCode.Forbidden)]
    [InlineData(true, "https://malicioso.exemplo", HttpStatusCode.Forbidden)]
    [InlineData(true, "null", HttpStatusCode.Forbidden)]
    [InlineData(true, Origin, HttpStatusCode.NoContent)]
    [InlineData(true, null, HttpStatusCode.NoContent)]
    public async Task Writes_RequireClientHeaderAndTrustedOrigin(
        bool sendHeader,
        string? origin,
        HttpStatusCode expected)
    {
        using var client = CreateClient();
        await RegisterAsync(client);
        client.DefaultRequestHeaders.Remove(ClientRequestMiddleware.HeaderName);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        if (sendHeader)
        {
            request.Headers.Add(ClientRequestMiddleware.HeaderName, "web");
        }

        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        Assert.Equal(expected, (await client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Logs_NeverContainEmailPasswordOrToken()
    {
        using var client = CreateClient();
        var token = ReadToken(await RegisterAsync(client));
        await LoginAsync(client, Email, "tentativa incorreta");
        await client.PostAsync("/api/auth/logout", null);

        var all = string.Join('\n', _logs.Messages);
        Assert.Contains("Falha de login", all);
        foreach (var secret in new[] { Email, Password, "tentativa incorreta", token, SessionManager.HashToken(token) })
        {
            Assert.DoesNotContain(secret, all);
        }
    }

    private WebApplicationFactory<Program> CreateFactory(bool allowRegistration) =>
        _baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("Auth:AllowRegistration", allowRegistration.ToString());
            builder.UseSetting("Auth:AllowedOrigins:0", Origin);
            builder.ConfigureLogging(logging => logging.AddProvider(_logs));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IDatabaseConnectionFactory>();
                services.RemoveAll<IAuthRepository>();
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<IDatabaseConnectionFactory, NoDbFactory>();
                services.AddSingleton<IAuthRepository>(_repository);
                services.AddSingleton<TimeProvider>(_clock);
            });
        });

    private HttpClient CreateClient(WebApplicationFactory<Program>? factory = null)
    {
        // Secure cookies only travel over https.
        var client = (factory ?? _factory).CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
        });
        client.DefaultRequestHeaders.Add(ClientRequestMiddleware.HeaderName, "test");
        return client;
    }

    private static Task<HttpResponseMessage> RegisterAsync(HttpClient client, string email = Email) =>
        client.PostAsJsonAsync("/api/auth/register", new { name = "Ana", email, password = Password });

    private static Task<HttpResponseMessage> LoginAsync(
        HttpClient client,
        string email = Email,
        string password = Password) =>
        client.PostAsJsonAsync("/api/auth/login", new { email, password });

    private static string ReadToken(HttpResponseMessage response) =>
        response.Headers.GetValues("Set-Cookie").Last().Split(';')[0].Split('=')[1];

    private async Task<HttpStatusCode> GetMeStatusAsync(string token)
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        client.DefaultRequestHeaders.Add("Cookie", $"{TestAuth.CookieName}={token}");
        return (await client.GetAsync("/api/auth/me")).StatusCode;
    }

    // Starts at the real time because CookieContainer compares Expires with the system clock.
    private sealed class MutableClock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class LogSink : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Messages { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Messages.Enqueue($"{formatter(state, exception)} {exception}");
        public void Dispose() { }
    }

    private sealed class NoDbFactory : IDatabaseConnectionFactory
    {
        public bool IsConfigured => false;
        public Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<DatabaseHealthStatus> CheckHealthAsync(CancellationToken ct = default) =>
            Task.FromResult(new DatabaseHealthStatus("not_configured"));
    }
}

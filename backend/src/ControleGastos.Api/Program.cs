using System.Text.Json;
using System.Text.Json.Serialization;
using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Common.Logging;
using ControleGastos.Api.Common.Security;
using ControleGastos.Api.Features.Auth;
using ControleGastos.Api.Features.Categories;
using ControleGastos.Api.Features.Dashboard;
using ControleGastos.Api.Features.Loans;
using ControleGastos.Api.Features.Notion;
using ControleGastos.Api.Features.Settings;
using ControleGastos.Api.Features.Transactions;

DotEnvLoader.LoadIfExists(
    Path.Combine(Directory.GetCurrentDirectory(), ".env"),
    Path.Combine(Directory.GetCurrentDirectory(), "backend", ".env"),
    Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", ".env")));

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options =>
{
    options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
    options.UseUtcTimestamp = true;
});

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DatabaseUnavailableExceptionHandler>();
builder.Services.AddMemoryCache();
builder.Services.AddPersistentDataProtection(builder.Configuration);

builder.Services.AddHttpClient("Notion", client =>
{
    client.BaseAddress = new Uri("https://api.notion.com/v1/");
    client.Timeout = TimeSpan.FromSeconds(15);
});

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("FrontendDev", policy =>
    {
        policy
            .WithOrigins("http://localhost:4200")
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

builder.Services.AddSingleton<IDatabaseConnectionFactory, NpgsqlConnectionFactory>();
builder.Services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
builder.Services.AddSingleton<IPasswordHashingService, Argon2idPasswordHasher>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<IAuthRepository, AuthRepository>();
builder.Services.AddScoped<SessionManager>();
builder.Services.AddScoped<INotionApiClient, NotionApiClient>();
builder.Services.AddScoped<INotionSyncService, NotionSyncService>();
builder.Services.AddScoped<INotionPageWriter, NotionPageWriter>();
builder.Services.AddScoped<INotionOutboxRepository, NotionOutboxRepository>();
builder.Services.AddScoped<INotionOutboxService, NotionOutboxService>();
builder.Services.AddScoped<NotionOutboxProcessor>();
builder.Services.AddSingleton<INotionUserLock, NotionUserLock>();
builder.Services.AddSingleton<NotionOutboxSignal>();
builder.Services.AddSingleton<NotionSchemaCache>();
if (builder.Configuration.GetValue("Notion:SyncWorkerEnabled", true))
{
    builder.Services.AddHostedService<NotionSyncWorker>();
}

builder.Services.AddScoped<IDashboardRepository, DashboardRepository>();
builder.Services.AddScoped<ITransactionsRepository, TransactionsRepository>();
builder.Services.AddScoped<ICategoriesRepository, CategoriesRepository>();
builder.Services.AddScoped<ILoansRepository, LoansRepository>();
builder.Services.AddScoped<ISettingsRepository, SettingsRepository>();
builder.Services.AddScoped<IUserSettingsStore, UserSettingsStore>();

builder.Services.AddAuthentication(SessionAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(
        SessionAuthenticationHandler.SchemeName, configureOptions: null);

// Every route requires a session unless it opts out with AllowAnonymous.
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
builder.Services.AddAuthRateLimiting();

// X-Forwarded-* is only honored from the proxies listed in configuration; otherwise it is forgeable.
var knownProxies = builder.Configuration.GetSection("Auth:KnownProxies").Get<string[]>() ?? [];
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
    foreach (var proxy in knownProxies)
    {
        options.KnownProxies.Add(IPAddress.Parse(proxy));
    }
});

var app = builder.Build();

if (args is [ResetPasswordCommand.Name, var resetEmail])
{
    return await ResetPasswordCommand.RunAsync(app.Services, resetEmail);
}

if (knownProxies.Length > 0)
{
    app.UseForwardedHeaders();
}

app.UseRouting();
app.UseMiddleware<RequestLoggingMiddleware>();
app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.UseCors("FrontendDev");
}
else
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseMiddleware<ClientRequestMiddleware>();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

var api = app.MapGroup("/api");

api.MapGet("/health", async (
    IDatabaseConnectionFactory db,
    IConfiguration configuration,
    CancellationToken ct) =>
{
    var dbStatus = await db.CheckHealthAsync(ct);
    return Results.Ok(new
    {
        status = "ok",
        database = dbStatus.State,
        registrationOpen = AuthEndpoints.IsRegistrationOpen(configuration),
    });
})
.AllowAnonymous()
.WithName("GetHealth");

api.MapAuthEndpoints();
api.MapDashboardEndpoints();
api.MapTransactionsEndpoints();
api.MapCategoriesEndpoints();
api.MapLoansEndpoints();
api.MapSettingsEndpoints();
api.MapNotionEndpoints();

await app.RunAsync();
return 0;

public partial class Program;

using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Common.Logging;
using ControleGastos.Api.Common.Security;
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
builder.Services.AddDataProtection();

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
builder.Services.AddSingleton<IAppStateStore, FileAppStateStore>();
builder.Services.AddSingleton<IPasswordHasher<string>, PasswordHasher<string>>();
builder.Services.AddScoped<INotionApiClient, NotionApiClient>();
builder.Services.AddScoped<INotionSyncService, NotionSyncService>();
builder.Services.AddScoped<IDashboardRepository, DashboardRepository>();
builder.Services.AddScoped<ITransactionsRepository, TransactionsRepository>();
builder.Services.AddScoped<ICategoriesRepository, CategoriesRepository>();
builder.Services.AddScoped<ILoansRepository, EmptyLoansRepository>();
builder.Services.AddScoped<ISettingsRepository, SettingsRepository>();

var app = builder.Build();

app.UseRouting();
app.UseMiddleware<RequestLoggingMiddleware>();
app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseCors("FrontendDev");
}

var api = app.MapGroup("/api");

api.MapGet("/health", async (IDatabaseConnectionFactory db, CancellationToken ct) =>
{
    var dbStatus = await db.CheckHealthAsync(ct);
    return Results.Ok(new
    {
        status = "ok",
        database = dbStatus.State,
        detail = dbStatus.Detail,
    });
})
.WithName("GetHealth");

api.MapDashboardEndpoints();
api.MapTransactionsEndpoints();
api.MapCategoriesEndpoints();
api.MapLoansEndpoints();
api.MapSettingsEndpoints();
api.MapNotionEndpoints();

app.Run();

public partial class Program;

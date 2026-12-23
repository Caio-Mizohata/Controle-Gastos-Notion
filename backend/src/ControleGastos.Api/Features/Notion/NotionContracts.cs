namespace ControleGastos.Api.Features.Notion;

public sealed record NotionTokenRequest(string Token);

public sealed record NotionConnectionResponse(
    bool Ok,
    string Message,
    string? WorkspaceName = null,
    string? DatabaseName = null);

public sealed record NotionDatabaseSummary(
    string Id,
    string Title);

public sealed record NotionDatabasesResponse(
    bool Ok,
    string Message,
    IReadOnlyList<NotionDatabaseSummary> Databases);

public sealed record SelectNotionDatabaseRequest(
    string DatabaseId,
    string? DatabaseName = null);

public sealed record NotionPropertyInfo(
    string Id,
    string Name,
    string Type,
    IReadOnlyList<string> Options);

public sealed record NotionColumnMapping(
    string DescriptionPropertyId,
    string DatePropertyId,
    string AmountPropertyId,
    string? TypePropertyId = null,
    string? BankPropertyId = null,
    string? CategoryPropertyId = null,
    IReadOnlyList<string>? IncomeTypeValues = null);

public sealed record NotionDatabasePropertiesResponse(
    bool Ok,
    string Message,
    IReadOnlyList<NotionPropertyInfo> Properties,
    NotionColumnMapping? SuggestedMapping = null);

public sealed record NotionPullResult(
    bool Ok,
    string Message,
    int ReadFromNotion = 0,
    int Inserted = 0,
    int IgnoredExisting = 0,
    int SkippedInvalid = 0);

public sealed record ParsedNotionTransaction(
    Guid NotionPageId,
    DateOnly? DataTransacao,
    string Descricao,
    string Tipo,
    decimal Valor,
    string Banco,
    string Categoria,
    DateTimeOffset? NotionCreatedAt,
    DateTimeOffset? NotionLastEditedAt);

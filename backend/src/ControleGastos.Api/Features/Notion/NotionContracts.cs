using System.Text.Json.Serialization;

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
    IReadOnlyList<string>? IncomeTypeValues = null,

    // Loans only.
    string? PersonPropertyId = null,
    string? StatusPropertyId = null,
    string? PaymentMethodPropertyId = null);

/// <summary>The Notion database of one entity.</summary>
public sealed record NotionBinding(
    string? DatabaseId = null,
    string? DatabaseName = null,
    NotionColumnMapping? ColumnMapping = null,
    bool PushEnabled = false);

public sealed record NotionDatabasePropertiesResponse(
    bool Ok,
    string Message,
    IReadOnlyList<NotionPropertyInfo> Properties,
    NotionColumnMapping? SuggestedMapping = null,
    [property: JsonIgnore] int? ErrorStatusCode = null);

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
    DateTimeOffset? NotionLastEditedAt,
    string? Pessoa = null,
    string? Situacao = null,
    string? FormaPagamento = null);

public sealed record NotionPushRequest(bool Enabled);

/// <summary>A conflict or failure waiting for the user.</summary>
public sealed record NotionOutboxItem(
    long JobId,
    string Operation,
    string Status,
    string? Title,
    string? Error,
    string UpdatedAt,
    string Entity = NotionEntity.Transaction);

public sealed record NotionOutboxSummary(
    long Pending,
    long Paused,
    long Failed,
    long Conflicts,
    string? LastSentAt,
    IReadOnlyList<NotionOutboxItem> Items);

/// <summary>One side of a comparison. Null fields are unknown.</summary>
public sealed record NotionVersionDto(
    string Title,
    string? Date,
    long AmountCents,
    string? Type = null,
    string? Bank = null,
    string? Category = null,
    string? Person = null,
    bool? Paid = null);

/// <summary>App is null when the entry no longer exists; Notion, when the page is gone.</summary>
public sealed record NotionOutboxComparison(
    long JobId,
    string Operation,
    string Status,
    string? Error,
    NotionVersionDto? App,
    NotionVersionDto? Notion);

public sealed record ResolveNotionConflictRequest(string Choice);

/// <summary>A linked transaction with the same amount and a different name on each side.</summary>
public sealed record NotionNameDifference(
    long TransactionId,
    string Date,
    long AmountCents,
    string AppTitle,
    string NotionTitle);

public sealed record NotionNamesResult(bool Ok, string? Message, IReadOnlyList<NotionNameDifference> Items);

public sealed record NotionNameChoice(long TransactionId, string AppTitle, string NotionTitle);

public sealed record ApplyNotionNamesRequest(string Choice, IReadOnlyList<NotionNameChoice> Items);

public sealed record NotionActionResult(bool Ok, string Message);

namespace ControleGastos.Api.Features.Categories;

public sealed record CategoryDto(
    string Id,
    string Name,
    string Scope,
    string Kind);

public sealed record CategorySummaryDto(
    CategoryDto Category,
    long TotalCents,
    int Count);

public sealed record UpsertCategoryRequest(
    string Name,
    string Scope,
    string Kind);

public sealed record CategoryWriteCommand(
    string Id,
    string Name,
    string Scope,
    string Kind);

public enum CategoryWriteStatus
{
    Ok,
    NotFound,
    Conflict,
}

public sealed record CategoryWriteResult(
    CategoryWriteStatus Status,
    CategoryDto? Category = null,
    string? Error = null);

public sealed record CategoryDeleteResult(
    CategoryWriteStatus Status,
    string? Error = null);

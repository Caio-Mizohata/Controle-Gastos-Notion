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

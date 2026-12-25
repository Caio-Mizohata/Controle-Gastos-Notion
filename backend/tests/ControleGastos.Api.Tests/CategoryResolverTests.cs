using ControleGastos.Api.Features.Categories;

namespace ControleGastos.Api.Tests;

public sealed class CategoryResolverTests
{
    // Same order as ListAsync: by scope, then by name.
    private static readonly CategoryDto[] Categories =
    [
        new("cat-servicos", "Servicos", "loan", "expense"),
        new("cat-cat-servicos", "cat-servicos", "transaction", "expense"),
        new("cat-servicos", "Serviços", "transaction", "expense"),
    ];

    [Theory]
    [InlineData("cat-servicos", "transaction", "Serviços")]
    [InlineData("cat-servicos", "loan", "Servicos")]
    [InlineData("serviços", "transaction", "Serviços")]
    [InlineData("cat-sem-categoria", "transaction", "Sem categoria")]
    [InlineData("Casa", "transaction", "Casa")]
    [InlineData("cat-antiga", "transaction", null)]
    public void ResolveName_NeverReturnsAnIdAsName(string requested, string scope, string? expected) =>
        Assert.Equal(expected, CategoryResolver.ResolveName(Categories, requested, scope));

    [Fact]
    public void ResolveName_RejectsMissingId_EvenWhenACategoryHasThatName() =>
        Assert.Null(CategoryResolver.ResolveName([Categories[1]], "cat-servicos", "transaction"));
}

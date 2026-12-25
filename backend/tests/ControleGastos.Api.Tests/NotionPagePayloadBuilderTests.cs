using System.Text.Json;
using System.Text.Json.Nodes;
using ControleGastos.Api.Features.Notion;

namespace ControleGastos.Api.Tests;

public sealed class NotionPagePayloadBuilderTests
{
    private static readonly NotionColumnMapping Mapping = new("t", "d", "v", "k", "b", "c", ["Receita"]);

    private static readonly NotionTransactionData Data = new(
        "Mercado", new DateOnly(2026, 12, 20), "Despesa", 45.90m, "C6 Bank", "Comida");

    [Fact]
    public void BuildCreate_WritesEveryColumn()
    {
        var payload = NotionPagePayloadBuilder.BuildCreate(Data, Mapping, Schema());

        AssertJson(
            """
            {
              "Item": { "title": [{ "type": "text", "text": { "content": "Mercado" } }] },
              "Data": { "date": { "start": "2026-12-20" } },
              "Valor": { "number": 45.90 },
              "Tipo": { "select": { "name": "Despesa" } },
              "Banco": { "select": { "name": "C6 Bank" } },
              "Categoria": { "select": { "name": "Comida" } }
            }
            """,
            payload);
        Assert.Empty(payload.SkippedFields);
    }

    [Theory]
    [InlineData("rich_text", """{ "rich_text": [{ "type": "text", "text": { "content": "Comida" } }] }""")]
    [InlineData("multi_select", """{ "multi_select": [{ "name": "Comida" }] }""")]
    [InlineData("status", """{ "status": { "name": "Comida" } }""")]
    public void BuildCreate_FollowsTheColumnType(string type, string expected)
    {
        var payload = NotionPagePayloadBuilder.BuildCreate(Data, Mapping, Schema(type, "Comida"));

        Assert.True(JsonElement.DeepEquals(Json(expected), Json(payload.Properties["Categoria"]!.ToJsonString())));
    }

    [Theory]
    [InlineData("status")]
    [InlineData("formula")]
    public void BuildCreate_SkipsWhatTheColumnCannotReceive(string type)
    {
        var payload = NotionPagePayloadBuilder.BuildCreate(Data, Mapping, Schema(type, "Outra"));

        Assert.False(payload.Properties.ContainsKey("Categoria"));
        Assert.Equal([NotionFields.Category], payload.SkippedFields);
    }

    [Fact]
    public void BuildCreate_OmitsEmptyValues_AndRestoresTheAccent()
    {
        var empty = NotionPagePayloadBuilder.BuildCreate(
            Data with { Banco = "Não informado", Categoria = "Sem categoria" }, Mapping, Schema());
        var transfer = NotionPagePayloadBuilder.BuildCreate(
            Data with { Categoria = "Transferencia" }, Mapping, Schema());

        Assert.False(empty.Properties.ContainsKey("Banco"));
        Assert.False(empty.Properties.ContainsKey("Categoria"));
        Assert.Equal("Transferência", (string?)transfer.Properties["Categoria"]!["select"]!["name"]);
    }

    [Theory]
    [InlineData("Transferencia", "Transferencia")]
    [InlineData("Transferencia,Transferência", "Transferência")]
    [InlineData("Transporte", "Transferência")]
    public void BuildCreate_ReusesTheOptionThatDiffersOnlyInAccents(string options, string expected)
    {
        var payload = NotionPagePayloadBuilder.BuildCreate(
            Data with { Categoria = "Transferencia" }, Mapping, Schema("select", options));

        Assert.Equal(expected, (string?)payload.Properties["Categoria"]!["select"]!["name"]);
    }

    [Theory]
    [InlineData("Receita", "Entrada", "Investimento,Entrada", "Entrada")]
    [InlineData("Receita", "Ganho", "Investimento", "Ganho")]
    [InlineData("Despesa", "Entrada", "Entrada,Investimento,Saída", "Saída")]
    [InlineData("Despesa", "Entrada", "Entrada,Investimento", "Investimento")]
    [InlineData("Despesa", "Entrada", "", "Despesa")]
    public void BuildCreate_ChoosesTheTypeOption(string type, string incomeValue, string options, string expected)
    {
        var schema = Schema(typeOptions: options.Split(',', StringSplitOptions.RemoveEmptyEntries));

        var payload = NotionPagePayloadBuilder.BuildCreate(
            Data with { Tipo = type }, Mapping with { IncomeTypeValues = [incomeValue] }, schema);

        Assert.Equal(expected, (string?)payload.Properties["Tipo"]!["select"]!["name"]);
    }

    [Fact]
    public void BuildCreate_WithoutARequiredColumn_ExplainsWhichOne()
    {
        var schema = Schema().Where(p => p.Id != "v").ToList();

        var error = Assert.Throws<NotionMappingException>(
            () => NotionPagePayloadBuilder.BuildCreate(Data, Mapping, schema));

        Assert.Contains("Valor", error.Message);
    }

    [Fact]
    public void BuildCreate_SplitsLongText()
    {
        var payload = NotionPagePayloadBuilder.BuildCreate(
            Data with { Descricao = new string('a', 2001) }, Mapping, Schema());

        Assert.Equal(2, payload.Properties["Item"]!["title"]!.AsArray().Count);
    }

    [Fact]
    public void BuildUpdate_SendsOnlyEditedFieldsThatDiffer()
    {
        // Name, amount and bank differ; only amount and date were edited, and the date already matches.
        var page = Page(title: "Mercado do bairro", amount: "10", bank: "Santander");

        var payload = NotionPagePayloadBuilder.BuildUpdate(
            Data, page, [NotionFields.Amount, NotionFields.Date], Mapping, Schema());

        AssertJson("""{ "Valor": { "number": 45.90 } }""", payload);
    }

    [Theory]
    [InlineData("Investimento")]
    [InlineData("Despesa")]
    public void BuildUpdate_KeepsATypeWithTheSameMeaning(string current)
    {
        var payload = NotionPagePayloadBuilder.BuildUpdate(
            Data, Page(type: current), [NotionFields.Type], Mapping, Schema());

        Assert.Empty(payload.Properties);
    }

    [Theory]
    [InlineData("Lazer", """[{ "name": "Lazer" }, { "name": "Viagem" }]""")]
    [InlineData("Viagem", """[{ "name": "Viagem" }]""")]
    [InlineData("Sem categoria", """[{ "name": "Viagem" }]""")]
    public void BuildUpdate_ReplacesOnlyTheFirstMultiSelectItem(string category, string expected)
    {
        var page = Page(category: """{ "id": "c", "type": "multi_select", "multi_select": [{ "name": "Comida" }, { "name": "Viagem" }] }""");

        var payload = NotionPagePayloadBuilder.BuildUpdate(
            Data with { Categoria = category }, page, [NotionFields.Category], Mapping, Schema("multi_select"));

        Assert.True(JsonElement.DeepEquals(
            Json(expected), Json(payload.Properties["Categoria"]!["multi_select"]!.ToJsonString())));
    }

    [Fact]
    public void BuildUpdate_ClearsEmptiedValues()
    {
        var payload = NotionPagePayloadBuilder.BuildUpdate(
            Data with { Banco = "Não informado" }, Page(), [NotionFields.Bank], Mapping, Schema());

        AssertJson("""{ "Banco": { "select": null } }""", payload);
    }

    [Fact]
    public void BuildUpdate_UsesTheNameInThePage_WhenTheSchemaIsStale()
    {
        var schema = Schema().Select(p => p.Id == "v" ? p with { Name = "Nome antigo" } : p).ToList();

        var payload = NotionPagePayloadBuilder.BuildUpdate(
            Data, Page(amount: "1"), [NotionFields.Amount], Mapping, schema);

        Assert.True(payload.Properties.ContainsKey("Valor"));
    }

    [Theory]
    [InlineData("Despesa", "https://www.notion.so/icons/arrow-down_red.svg")]
    [InlineData("Receita", "https://www.notion.so/icons/arrow-up_green.svg")]
    public void BuildCreate_SetsTheIconOfTheType(string type, string expected)
    {
        var payload = NotionPagePayloadBuilder.BuildCreate(Data with { Tipo = type }, Mapping, Schema());

        Assert.Equal(expected, (string?)payload.Icon!["external"]!["url"]);
    }

    [Theory]
    [InlineData("null", true)]
    [InlineData("""{ "type": "icon", "icon": { "name": "arrow-down", "color": "red" } }""", true)]
    [InlineData("""{ "type": "external", "external": { "url": "https://www.notion.so/icons/arrow-down_red.svg" } }""", true)]
    [InlineData("""{ "type": "icon", "icon": { "name": "arrow-up", "color": "green" } }""", false)]
    [InlineData("""{ "type": "icon", "icon": { "name": "pizza", "color": "blue" } }""", false)]
    [InlineData("""{ "type": "emoji", "emoji": "🛒" }""", false)]
    public void BuildUpdate_ChangesOnlyItsOwnIcon_WhenTheTypeIsEdited(string icon, bool changes)
    {
        var page = JsonNode.Parse(Page().GetRawText())!;
        page["icon"] = JsonNode.Parse(icon);
        var income = Data with { Tipo = "Receita" };

        var edited = NotionPagePayloadBuilder.BuildUpdate(
            income, Json(page.ToJsonString()), [NotionFields.Type], Mapping, Schema());
        var other = NotionPagePayloadBuilder.BuildUpdate(
            income, Json(page.ToJsonString()), [NotionFields.Amount], Mapping, Schema());

        Assert.Equal(changes, edited.Icon is not null);
        Assert.Null(other.Icon);
    }

    private static List<NotionPropertyInfo> Schema(
        string categoryType = "select",
        string? categoryOption = null,
        string[]? typeOptions = null) =>
    [
        new("t", "Item", "title", []),
        new("d", "Data", "date", []),
        new("v", "Valor", "number", []),
        new("k", "Tipo", "select", typeOptions ?? ["Receita", "Investimento", "Despesa"]),
        new("b", "Banco", "select", ["C6 Bank"]),
        new("c", "Categoria", categoryType, categoryOption?.Split(',') ?? []),
    ];

    private static JsonElement Page(
        string title = "Mercado",
        string amount = "45.9",
        string bank = "C6 Bank",
        string type = "Despesa",
        string category = """{ "id": "c", "type": "select", "select": { "name": "Comida" } }""") => Json($$"""
        {
          "id": "11111111-2222-3333-4444-555555555555",
          "properties": {
            "Item": { "id": "t", "type": "title", "title": [{ "plain_text": "{{title}}" }] },
            "Data": { "id": "d", "type": "date", "date": { "start": "2026-12-20" } },
            "Valor": { "id": "v", "type": "number", "number": {{amount}} },
            "Tipo": { "id": "k", "type": "select", "select": { "name": "{{type}}" } },
            "Banco": { "id": "b", "type": "select", "select": { "name": "{{bank}}" } },
            "Categoria": {{category}}
          }
        }
        """);

    private static void AssertJson(string expected, NotionPayload payload) =>
        Assert.True(
            JsonElement.DeepEquals(Json(expected), Json(payload.Properties.ToJsonString())),
            payload.Properties.ToJsonString());

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;
}

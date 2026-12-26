using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace ControleGastos.Api.Tests;

/// <summary>A small in-memory Notion behind the real HTTP clients. Every database has the columns of transactions, except LoanDatabaseId.</summary>
internal sealed class FakeNotion : HttpMessageHandler
{
    public const string DatabaseId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";
    public const string OtherDatabaseId = "bbbbbbbb-bbbb-cccc-dddd-eeeeeeeeeeee";

    public const string LoanDatabaseId = "cccccccc-bbbb-cccc-dddd-eeeeeeeeeeee";

    private static readonly (string Name, string Id, string Type)[] TransactionColumns =
        [("Item", "t", "title"), ("Data", "d", "date"), ("Valor", "v", "number"), ("Categoria", "c", "select")];

    private static readonly (string Name, string Id, string Type)[] LoanColumns =
    [
        .. TransactionColumns, ("Pessoa", "p", "rich_text"), ("Situação", "s", "status"),
        ("Tipo de Pagamento", "f", "select"),
    ];

    /// <summary>Options of the loans' status column, which the API cannot create.</summary>
    public string[] StatusOptions { get; set; } = ["Pago", "Não pago"];

    private static (string Name, string Id, string Type)[] ColumnsOf(string databaseId) =>
        databaseId == LoanDatabaseId ? LoanColumns : TransactionColumns;

    public ConcurrentDictionary<Guid, JsonObject> Pages { get; } = [];
    public ConcurrentQueue<string> Requests { get; } = [];

    /// <summary>Runs before the request takes effect; a response returned here replaces it.</summary>
    public Func<string, Task<HttpResponseMessage?>>? Before { get; set; }

    /// <summary>Runs after the request took effect; throwing loses the response.</summary>
    public Func<string, Task>? After { get; set; }

    public IEnumerable<JsonObject> LivePages => Pages.Values.Where(p => !(bool)p["archived"]!);

    public Guid AddPage(string title, decimal amount, string databaseId = DatabaseId, string category = "Casa")
    {
        var page = NewPage(databaseId);
        page["properties"]!["Item"]!["title"] = new JsonArray(new JsonObject { ["plain_text"] = title });
        page["properties"]!["Data"]!["date"] = new JsonObject { ["start"] = "2026-12-15" };
        page["properties"]!["Valor"]!["number"] = amount;
        page["properties"]!["Categoria"]!["select"] = new JsonObject { ["name"] = category };
        return Guid.Parse((string)page["id"]!);
    }

    public static string Title(JsonObject page) => (string)page["properties"]!["Item"]!["title"]![0]!["plain_text"]!;
    public static decimal Amount(JsonObject page) => (decimal)page["properties"]!["Valor"]!["number"]!;
    public static string? Category(JsonObject page) => (string?)page["properties"]!["Categoria"]!["select"]?["name"];
    public static string? Status(JsonObject page) => (string?)page["properties"]!["Situação"]!["status"]?["name"];
    public static string? PaymentMethod(JsonObject page) =>
        (string?)page["properties"]!["Tipo de Pagamento"]!["select"]?["name"];
    public static string? Person(JsonObject page) =>
        (string?)page["properties"]!["Pessoa"]!["rich_text"]?[0]?["plain_text"];
    public static void SetAmount(JsonObject page, decimal amount) => page["properties"]!["Valor"]!["number"] = amount;
    public static void SetTitle(JsonObject page, string title) =>
        page["properties"]!["Item"]!["title"]![0]!["plain_text"] = title;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath["/v1/".Length..];
        var call = $"{request.Method} {path}";
        Requests.Enqueue(call);
        var body = request.Content is null
            ? []
            : JsonNode.Parse(await request.Content.ReadAsStringAsync(cancellationToken))!.AsObject();

        if (Before is not null && await Before(call) is { } replacement)
        {
            return replacement;
        }

        var response = Handle(request.Method, path.Split('/'), body);
        if (After is not null)
        {
            await After(call);
        }

        return response;
    }

    private HttpResponseMessage Handle(HttpMethod method, string[] path, JsonObject body)
    {
        switch (path[0])
        {
            case "users":
                return Json(new JsonObject { ["name"] = "Workspace" });
            case "databases" when method == HttpMethod.Get:
                var schema = new JsonObject();
                foreach (var (name, id, type) in ColumnsOf(path[1]))
                {
                    schema[name] = new JsonObject { ["id"] = id, ["name"] = name, ["type"] = type };
                    if (type == "status")
                    {
                        schema[name]!["status"] = new JsonObject
                        {
                            ["options"] = new JsonArray(
                                StatusOptions.Select(o => (JsonNode)new JsonObject { ["name"] = o }).ToArray()),
                        };
                    }
                }

                return Json(new JsonObject { ["properties"] = schema });
            case "databases":
                var since = (string?)body["filter"]?["created_time"]?["on_or_after"];
                var results = LivePages
                    .Where(p => (string)p["parent"]!["database_id"]! == path[1])
                    .Where(p => since is null ||
                        DateTimeOffset.Parse((string)p["created_time"]!) >= DateTimeOffset.Parse(since))
                    .Select(p => p.DeepClone())
                    .ToArray();
                return Json(new JsonObject { ["results"] = new JsonArray(results), ["has_more"] = false });
            case "pages" when method == HttpMethod.Post:
                var created = NewPage((string)body["parent"]!["database_id"]!);
                Apply(created, body);
                return Json(created);
        }

        if (!Pages.TryGetValue(Guid.Parse(path[1]), out var page))
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        if (method == HttpMethod.Patch)
        {
            Apply(page, body);
        }

        return Json(page);
    }

    private JsonObject NewPage(string databaseId)
    {
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var properties = new JsonObject();
        foreach (var (name, columnId, type) in ColumnsOf(databaseId))
        {
            properties[name] = new JsonObject
            {
                ["id"] = columnId,
                ["type"] = type,
                [type] = type == "title" ? new JsonArray() : null,
            };
        }

        // Notion rounds created_time down to the minute.
        return Pages[id] = new JsonObject
        {
            ["id"] = id.ToString(),
            ["archived"] = false,
            ["parent"] = new JsonObject { ["database_id"] = databaseId },
            ["created_time"] = now.ToString("yyyy-MM-ddTHH:mm:00.000Z"),
            ["last_edited_time"] = now.ToString("yyyy-MM-ddTHH:mm:00.000Z"),
            ["properties"] = properties,
        };
    }

    private static void Apply(JsonObject page, JsonObject body)
    {
        if (body["archived"] is { } archived)
        {
            page["archived"] = archived.DeepClone();
        }

        if (body["icon"] is { } icon)
        {
            page["icon"] = icon.DeepClone();
        }

        foreach (var (name, value) in body["properties"]?.AsObject() ?? [])
        {
            foreach (var (type, content) in value!.AsObject())
            {
                page["properties"]![name]![type] = type is "title" or "rich_text"
                    ? new JsonArray(new JsonObject { ["plain_text"] = (string)content![0]!["text"]!["content"]! })
                    : content?.DeepClone();
            }
        }
    }

    private static HttpResponseMessage Json(JsonObject body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
    };
}

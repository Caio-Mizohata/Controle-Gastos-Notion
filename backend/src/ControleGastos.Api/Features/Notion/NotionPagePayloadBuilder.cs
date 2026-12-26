using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ControleGastos.Api.Common.Data;
using ControleGastos.Api.Features.Loans;

namespace ControleGastos.Api.Features.Notion;

/// <summary>Names used in notion_outbox.changed_fields.</summary>
public static class NotionFields
{
    public const string Description = "descricao";
    public const string Date = "data";
    public const string Amount = "valor";
    public const string Type = "tipo";
    public const string Bank = "banco";
    public const string Category = "categoria";
    public const string Person = "pessoa";
    public const string Status = "situacao";
    public const string PaymentMethod = "forma_pagamento";

    /// <summary>Not a column: asks only for the icon of the type.</summary>
    public const string Icon = "icone";
}

/// <summary>A transaction or a loan. The last three fields belong to loans, which always have Situacao.</summary>
public sealed record NotionTransactionData(
    string Descricao,
    DateOnly Data,
    string Tipo,
    decimal Valor,
    string Banco,
    string Categoria,
    string? Pessoa = null,
    string? Situacao = null,
    string? FormaPagamento = null)
{
    public bool IsLoan => Situacao is not null;

    /// <summary>Fields whose meaning differs, ignoring spacing, sign and accent variants.</summary>
    public IReadOnlyList<string> DiffFrom(NotionTransactionData other)
    {
        var changed = new List<string>();
        AddIf(!string.Equals(Descricao.Trim(), other.Descricao.Trim(), StringComparison.Ordinal), NotionFields.Description);
        AddIf(Data != other.Data, NotionFields.Date);
        AddIf(DomainMappers.ToCents(Valor) != DomainMappers.ToCents(other.Valor), NotionFields.Amount);
        AddIf(
            DomainMappers.NormalizeTransactionType(Tipo) != DomainMappers.NormalizeTransactionType(other.Tipo),
            NotionFields.Type);
        AddIf(DomainMappers.NormalizeBank(Banco) != DomainMappers.NormalizeBank(other.Banco), NotionFields.Bank);
        AddIf(
            DomainMappers.NormalizeCategoryName(Categoria) != DomainMappers.NormalizeCategoryName(other.Categoria),
            NotionFields.Category);
        AddIf((Pessoa ?? string.Empty).Trim() != (other.Pessoa ?? string.Empty).Trim(), NotionFields.Person);
        AddIf(StatusOf(this) != StatusOf(other), NotionFields.Status);
        AddIf(PaymentOf(this) != PaymentOf(other), NotionFields.PaymentMethod);
        return changed;

        // An empty column differs from every value.
        static bool? StatusOf(NotionTransactionData data) =>
            string.IsNullOrWhiteSpace(data.Situacao) ? null : LoanFields.IsPaid(data.Situacao);
        static string? PaymentOf(NotionTransactionData data) =>
            string.IsNullOrWhiteSpace(data.FormaPagamento)
                ? null
                : LoansRepository.NormalizePaymentMethod(data.FormaPagamento);

        void AddIf(bool condition, string field)
        {
            if (condition)
            {
                changed.Add(field);
            }
        }
    }
}

/// <summary>SkippedFields: mapped fields that the column type or its options do not allow writing.</summary>
public sealed record NotionPayload(
    JsonObject Properties,
    IReadOnlyList<string> SkippedFields,
    JsonObject? Icon = null);

/// <summary>A required column is missing or cannot be written. The message is shown to the user.</summary>
public sealed class NotionMappingException(string message) : Exception(message);

public static class NotionPagePayloadBuilder
{
    private const int MaxTextLength = 2000;
    private static readonly string[] DefaultIncomeValues = ["Receita", "Entrada", "Income"];
    private static readonly string[] ExpenseValues = ["Despesa", "Saída", "Expense"];

    public static NotionPayload BuildCreate(
        NotionTransactionData data,
        NotionColumnMapping mapping,
        IReadOnlyList<NotionPropertyInfo> schema)
    {
        var properties = new JsonObject();
        var skipped = new List<string>();

        foreach (var (field, propertyId) in MappedColumns(mapping))
        {
            var column = FindColumn(schema, propertyId);
            EnsureRequiredColumn(field, column?.Type);
            if (column is null)
            {
                skipped.Add(field);
                continue;
            }

            var text = TextFor(field, data, mapping, column.Options);
            if (IsTextField(field) && text is null)
            {
                continue;
            }

            Add(properties, skipped, field, column.Name, column.Type, column.Options, data, text, current: null);
        }

        return new NotionPayload(properties, skipped, data.IsLoan ? null : NotionTypeIcon.For(data.Tipo));
    }

    /// <summary>Only the edited fields whose value in the page differs from the local one.</summary>
    public static NotionPayload BuildUpdate(
        NotionTransactionData local,
        JsonElement page,
        IReadOnlyCollection<string> changedFields,
        NotionColumnMapping mapping,
        IReadOnlyList<NotionPropertyInfo> schema)
    {
        var properties = new JsonObject();
        var skipped = new List<string>();
        var remote = ToData(NotionPageParser.ParsePage(page, mapping));
        var different = remote is null ? NoFields : local.DiffFrom(remote);

        foreach (var (field, propertyId) in MappedColumns(mapping))
        {
            if (!changedFields.Contains(field))
            {
                continue;
            }

            // The page has the current column name, even if the cached schema is stale.
            var (name, value) = FindPageProperty(page, propertyId);
            var type = value?.TryGetProperty("type", out var typeEl) == true ? typeEl.GetString() : null;
            EnsureRequiredColumn(field, type);
            if (name is null || type is null)
            {
                skipped.Add(field);
                continue;
            }

            // An empty date reads as null, which DiffFrom cannot represent.
            if (!different.Contains(field) && !(field == NotionFields.Date && !HasDate(value!.Value)))
            {
                continue;
            }

            var options = FindColumn(schema, propertyId)?.Options ?? [];
            var text = TextFor(field, local, mapping, options);
            Add(properties, skipped, field, name, type, options, local, text, value);
        }

        var icon = changedFields.Contains(NotionFields.Type) || changedFields.Contains(NotionFields.Icon)
            ? NotionTypeIcon.ForUpdate(local.Tipo, page)
            : null;
        return new NotionPayload(properties, skipped, icon);
    }

    /// <summary>Null when the page has no usable shape. A missing date becomes DateOnly.MinValue.</summary>
    public static NotionTransactionData? ToData(ParsedNotionTransaction? page) => page is null
        ? null
        : new NotionTransactionData(
            page.Descricao, page.DataTransacao ?? DateOnly.MinValue, page.Tipo, page.Valor, page.Banco, page.Categoria,
            page.Pessoa, page.Situacao, page.FormaPagamento);

    private static IReadOnlyList<string> NoFields => [];

    private static IEnumerable<(string Field, string PropertyId)> MappedColumns(NotionColumnMapping mapping)
    {
        yield return (NotionFields.Description, mapping.DescriptionPropertyId);
        yield return (NotionFields.Date, mapping.DatePropertyId);
        yield return (NotionFields.Amount, mapping.AmountPropertyId);

        foreach (var (field, id) in new[]
        {
            (NotionFields.Type, mapping.TypePropertyId),
            (NotionFields.Bank, mapping.BankPropertyId),
            (NotionFields.Category, mapping.CategoryPropertyId),
            (NotionFields.Person, mapping.PersonPropertyId),
            (NotionFields.Status, mapping.StatusPropertyId),
            (NotionFields.PaymentMethod, mapping.PaymentMethodPropertyId),
        })
        {
            if (!string.IsNullOrWhiteSpace(id))
            {
                yield return (field, id);
            }
        }
    }

    private static NotionPropertyInfo? FindColumn(IReadOnlyList<NotionPropertyInfo> schema, string propertyId) =>
        schema.FirstOrDefault(p => p.Id == propertyId) ?? schema.FirstOrDefault(p => p.Name == propertyId);

    private static (string? Name, JsonElement? Value) FindPageProperty(JsonElement page, string propertyId)
    {
        if (!page.TryGetProperty("properties", out var props) || props.ValueKind != JsonValueKind.Object)
        {
            return (null, null);
        }

        foreach (var prop in props.EnumerateObject())
        {
            if (prop.Value.TryGetProperty("id", out var id) && id.GetString() == propertyId)
            {
                return (prop.Name, prop.Value);
            }
        }

        return props.TryGetProperty(propertyId, out var byName) ? (propertyId, byName) : (null, null);
    }

    private static void EnsureRequiredColumn(string field, string? type)
    {
        var (label, valid) = field switch
        {
            NotionFields.Description => ("Descrição", type is "title" or "rich_text"),
            NotionFields.Date => ("Data", type is "date"),
            NotionFields.Amount => ("Valor", type is "number"),
            _ => (string.Empty, true),
        };

        if (!valid)
        {
            throw new NotionMappingException(
                $"A coluna mapeada para {label} não existe mais ou mudou de tipo. Atualize o mapeamento.");
        }
    }

    private static bool IsTextField(string field) => field is not (NotionFields.Date or NotionFields.Amount);

    private static bool HasDate(JsonElement property) =>
        property.TryGetProperty("date", out var date) && date.ValueKind == JsonValueKind.Object;

    /// <summary>Null means empty: omitted when creating, cleared when updating.</summary>
    private static string? TextFor(
        string field,
        NotionTransactionData data,
        NotionColumnMapping mapping,
        IReadOnlyList<string> options) => field switch
        {
            NotionFields.Description => data.Descricao.Trim(),
            NotionFields.Type => ChooseType(data.Tipo, mapping.IncomeTypeValues, options),
            NotionFields.Bank => NullIf(DomainMappers.NormalizeBank(data.Banco), "Não informado"),
            NotionFields.Category => NullIf(DomainMappers.NormalizeCategoryName(data.Categoria), "Sem categoria"),
            NotionFields.Person => string.IsNullOrWhiteSpace(data.Pessoa) ? null : data.Pessoa.Trim(),
            NotionFields.Status => data.IsLoan
                ? LoanFields.ChooseStatus(LoanFields.IsPaid(data.Situacao), options)
                : null,
            NotionFields.PaymentMethod => string.IsNullOrWhiteSpace(data.FormaPagamento)
                ? null
                : LoanFields.ToDbPaymentMethod(data.FormaPagamento),
            _ => null,
        };

    private static string? NullIf(string value, string empty) =>
        string.Equals(value, empty, StringComparison.OrdinalIgnoreCase) ? null : value;

    private static string ChooseType(
        string type,
        IReadOnlyList<string>? mappedIncomeValues,
        IReadOnlyList<string> options)
    {
        var incomeValues = mappedIncomeValues is { Count: > 0 } ? mappedIncomeValues : DefaultIncomeValues;
        bool IsIncome(string option) => incomeValues.Contains(option.Trim(), StringComparer.OrdinalIgnoreCase);

        if (DomainMappers.NormalizeTransactionType(type) == "income")
        {
            return options.FirstOrDefault(IsIncome) ?? incomeValues[0];
        }

        var expenseOptions = options.Where(option => !IsIncome(option)).ToList();
        return ExpenseValues
            .Select(value => expenseOptions.FirstOrDefault(o => string.Equals(o, value, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault(option => option is not null)
            ?? expenseOptions.FirstOrDefault()
            ?? ExpenseValues[0];
    }

    private static void Add(
        JsonObject properties,
        List<string> skipped,
        string field,
        string name,
        string type,
        IReadOnlyList<string> options,
        NotionTransactionData data,
        string? text,
        JsonElement? current)
    {
        JsonNode? value = field switch
        {
            NotionFields.Date => new JsonObject
            {
                ["date"] = new JsonObject
                {
                    ["start"] = data.Data.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                },
            },
            NotionFields.Amount => new JsonObject { ["number"] = Math.Abs(data.Valor) },
            NotionFields.Status when type == "checkbox" =>
                new JsonObject { ["checkbox"] = LoanFields.IsPaid(data.Situacao) },
            _ => TextValue(type, text, options, current),
        };

        // Paying a loan must never look sent when it was not.
        if (value is null && field == NotionFields.Status)
        {
            throw new NotionMappingException(
                "A coluna mapeada para Situação precisa ser uma caixa de seleção ou ter as opções Pago e Não Pago.");
        }

        if (value is null)
        {
            skipped.Add(field);
            return;
        }

        properties[name] = value;
    }

    /// <summary>Null when the column cannot receive the value.</summary>
    private static JsonObject? TextValue(
        string type,
        string? text,
        IReadOnlyList<string> options,
        JsonElement? current)
    {
        switch (type)
        {
            case "title" or "rich_text":
                return new JsonObject { [type] = RichText(text) };
            case "select":
                return new JsonObject { ["select"] = text is null ? null : Named(MatchOption(text, options) ?? text) };
            case "multi_select":
                // The app reads only the first item, so the others are preserved.
                var items = new JsonArray();
                var first = text is null ? null : MatchOption(text, options) ?? text;
                if (first is not null)
                {
                    items.Add(Named(first));
                }

                foreach (var other in MultiSelectNames(current).Skip(1).Where(other => other != first))
                {
                    items.Add(Named(other));
                }

                return new JsonObject { ["multi_select"] = items };
            case "status":
                // The API neither creates status options nor clears the column.
                return text is not null && MatchOption(text, options) is { } option
                    ? new JsonObject { ["status"] = Named(option) }
                    : null;
            default:
                return null;
        }
    }

    /// <summary>Exact name first, then ignoring case, then accents, so "Transferência" reuses "Transferencia".</summary>
    private static string? MatchOption(string text, IReadOnlyList<string> options) =>
        options.FirstOrDefault(o => o == text) ??
        options.FirstOrDefault(o => string.Equals(o, text, StringComparison.OrdinalIgnoreCase)) ??
        options.FirstOrDefault(o => NotionPageParser.NormalizeKey(o) == NotionPageParser.NormalizeKey(text));

    private static JsonObject Named(string name) => new() { ["name"] = name };

    private static JsonArray RichText(string? text)
    {
        var parts = new JsonArray();
        for (var i = 0; i < (text?.Length ?? 0); i += MaxTextLength)
        {
            var content = text!.Substring(i, Math.Min(MaxTextLength, text.Length - i));
            parts.Add(new JsonObject { ["type"] = "text", ["text"] = new JsonObject { ["content"] = content } });
        }

        return parts;
    }

    private static IEnumerable<string> MultiSelectNames(JsonElement? property)
    {
        if (property is not { } value ||
            !value.TryGetProperty("multi_select", out var items) ||
            items.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return items.EnumerateArray()
            .Select(item => item.TryGetProperty("name", out var name) ? name.GetString()?.Trim() : null)
            .OfType<string>()
            .Where(name => name.Length > 0)
            .ToList();
    }
}

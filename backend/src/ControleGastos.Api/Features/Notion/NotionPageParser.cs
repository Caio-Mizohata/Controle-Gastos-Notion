using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ControleGastos.Api.Features.Notion;

public static class NotionPageParser
{
    private static readonly string[] DefaultIncomeTypeValues = ["Receita", "Entrada", "Income"];

    public static NotionColumnMapping? SuggestMapping(IReadOnlyList<NotionPropertyInfo> properties)
    {
        string? descriptionId = null;
        string? dateId = null;
        string? amountId = null;
        string? typeId = null;
        string? bankId = null;
        string? categoryId = null;
        IReadOnlyList<string>? incomeValues = null;

        foreach (var prop in properties)
        {
            var key = NormalizeKey(prop.Name);

            if (prop.Type == "formula" || key.Contains("efetivo", StringComparison.Ordinal))
            {
                continue;
            }

            if (prop.Type == "title")
            {
                descriptionId ??= prop.Id;
                continue;
            }

            if (prop.Type == "date")
            {
                if (dateId is null || key.Contains("data", StringComparison.Ordinal))
                {
                    dateId = prop.Id;
                }
                continue;
            }

            if (prop.Type == "number")
            {
                if (amountId is null || key is "valor" || key.Contains("valor", StringComparison.Ordinal))
                {
                    amountId = prop.Id;
                }
                continue;
            }

            if (prop.Type is not ("select" or "status" or "multi_select" or "rich_text"))
            {
                continue;
            }

            if (key.Contains("tipo", StringComparison.Ordinal) || key.Contains("moviment", StringComparison.Ordinal))
            {
                if (typeId is null)
                {
                    typeId = prop.Id;
                    var matchedOptions = prop.Options
                        .Where(o => DefaultIncomeTypeValues.Contains(o.Trim(), StringComparer.OrdinalIgnoreCase))
                        .ToList();
                    incomeValues = matchedOptions.Count > 0 ? matchedOptions : DefaultIncomeTypeValues;
                }
            }
            else if (key.Contains("banco", StringComparison.Ordinal) || key.Contains("conta", StringComparison.Ordinal))
            {
                bankId ??= prop.Id;
            }
            else if (key.Contains("categ", StringComparison.Ordinal))
            {
                categoryId ??= prop.Id;
            }
            else if (prop.Type == "rich_text" &&
                     (key.Contains("desc", StringComparison.Ordinal) || key.Contains("transac", StringComparison.Ordinal)))
            {
                descriptionId ??= prop.Id;
            }
        }

        if (descriptionId is null && dateId is null && amountId is null)
        {
            return null;
        }

        return new NotionColumnMapping(
            DescriptionPropertyId: descriptionId ?? string.Empty,
            DatePropertyId: dateId ?? string.Empty,
            AmountPropertyId: amountId ?? string.Empty,
            TypePropertyId: typeId,
            BankPropertyId: bankId,
            CategoryPropertyId: categoryId,
            IncomeTypeValues: incomeValues ?? DefaultIncomeTypeValues);
    }

    /// <summary>Same columns, without the type and with the ones only loans have.</summary>
    public static NotionColumnMapping? SuggestLoanMapping(IReadOnlyList<NotionPropertyInfo> properties)
    {
        string? Find(string[] types, params string[] names) => properties.FirstOrDefault(p =>
            types.Contains(p.Type) &&
            names.Any(name => NormalizeKey(p.Name).Contains(name, StringComparison.Ordinal)))?.Id;

        string[] text = ["select", "status", "multi_select", "rich_text"];
        return SuggestMapping(properties) is not { } mapping
            ? null
            : mapping with
            {
                TypePropertyId = null,
                IncomeTypeValues = null,
                PersonPropertyId = Find(text, "pessoa", "devedor"),
                StatusPropertyId = Find([.. text, "checkbox"], "situac", "status") ?? Find(["checkbox"], "pago"),
                PaymentMethodPropertyId = Find(text, "pagamento"),
            };
    }

    public static IReadOnlyList<string> FindMissingMappedColumns(JsonElement page, NotionColumnMapping mapping)
    {
        if (!page.TryGetProperty("properties", out var props) || props.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        var availableIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var prop in props.EnumerateObject())
        {
            availableIds.Add(prop.Name);
            if (prop.Value.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
            {
                var id = idEl.GetString();
                if (!string.IsNullOrEmpty(id))
                {
                    availableIds.Add(id);
                }
            }
        }

        var expected = new[]
        {
            mapping.DescriptionPropertyId,
            mapping.DatePropertyId,
            mapping.AmountPropertyId,
            mapping.TypePropertyId,
            mapping.BankPropertyId,
            mapping.CategoryPropertyId,
            mapping.PersonPropertyId,
            mapping.StatusPropertyId,
            mapping.PaymentMethodPropertyId,
        };

        return expected
            .Where(id => !string.IsNullOrWhiteSpace(id) && !availableIds.Contains(id!))
            .Select(id => id!)
            .ToList();
    }

    public static ParsedNotionTransaction? ParsePage(JsonElement page, NotionColumnMapping? mapping = null)
    {
        if (!page.TryGetProperty("id", out var idEl) ||
            idEl.ValueKind != JsonValueKind.String ||
            !Guid.TryParse(idEl.GetString(), out var pageId))
        {
            return null;
        }

        DateTimeOffset? createdAt = page.TryGetProperty("created_time", out var ctEl) &&
            ctEl.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(ctEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var ct)
            ? ct
            : null;

        DateTimeOffset? editedAt = page.TryGetProperty("last_edited_time", out var etEl) &&
            etEl.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(etEl.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var et)
            ? et
            : null;

        if (!page.TryGetProperty("properties", out var props) || props.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (mapping is not null)
        {
            return ParsePageWithMapping(pageId, props, mapping, createdAt, editedAt);
        }

        string? descricao = null;
        DateOnly? dataTransacao = null;
        string? tipo = null;
        decimal valor = 0m;
        string? banco = null;
        string? categoria = null;

        foreach (var prop in props.EnumerateObject())
        {
            var key = NormalizeKey(prop.Name);
            var val = prop.Value;
            if (!val.TryGetProperty("type", out var typeEl) || typeEl.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var propType = typeEl.GetString();

            // Never use formula "Valor Efetivo"
            if (propType == "formula" || key.Contains("efetivo", StringComparison.Ordinal))
            {
                continue;
            }

            if (propType == "title")
            {
                descricao ??= ExtractPlainText(val, "title");
                continue;
            }

            if (propType == "date")
            {
                var dateVal = ExtractDate(val);
                if (dateVal.HasValue && (dataTransacao is null || key.Contains("data", StringComparison.Ordinal)))
                {
                    dataTransacao = dateVal;
                }
                continue;
            }

            if (propType == "number")
            {
                if (val.TryGetProperty("number", out var numEl) && numEl.ValueKind == JsonValueKind.Number)
                {
                    var num = numEl.GetDecimal();
                    if (key is "valor" || key.Contains("valor", StringComparison.Ordinal) || valor == 0m)
                    {
                        valor = num;
                    }
                }
                continue;
            }

            var textVal = ExtractTextValue(val, propType);
            if (string.IsNullOrWhiteSpace(textVal))
            {
                continue;
            }

            if (key.Contains("tipo", StringComparison.Ordinal) || key.Contains("moviment", StringComparison.Ordinal))
            {
                tipo ??= textVal;
            }
            else if (key.Contains("banco", StringComparison.Ordinal) || key.Contains("conta", StringComparison.Ordinal))
            {
                banco ??= textVal;
            }
            else if (key.Contains("categ", StringComparison.Ordinal))
            {
                categoria ??= textVal;
            }
            else if (key.Contains("desc", StringComparison.Ordinal) || key.Contains("transac", StringComparison.Ordinal))
            {
                descricao ??= textVal;
            }
        }

        return new ParsedNotionTransaction(
            NotionPageId: pageId,
            DataTransacao: dataTransacao,
            Descricao: descricao ?? string.Empty,
            Tipo: tipo ?? "Despesa",
            Valor: valor,
            Banco: banco ?? "Não informado",
            Categoria: categoria ?? "Sem categoria",
            NotionCreatedAt: createdAt,
            NotionLastEditedAt: editedAt);
    }

    private static ParsedNotionTransaction ParsePageWithMapping(
        Guid pageId,
        JsonElement props,
        NotionColumnMapping mapping,
        DateTimeOffset? createdAt,
        DateTimeOffset? editedAt)
    {
        var byKey = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var prop in props.EnumerateObject())
        {
            byKey[prop.Name] = prop.Value;
            if (prop.Value.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String)
            {
                var id = idEl.GetString();
                if (!string.IsNullOrEmpty(id))
                {
                    byKey[id] = prop.Value;
                }
            }
        }

        string? descricao = null;
        if (TryGetProp(byKey, mapping.DescriptionPropertyId, out var descEl, out var descType))
        {
            descricao = descType switch
            {
                "title" => ExtractPlainText(descEl, "title"),
                "rich_text" => ExtractPlainText(descEl, "rich_text"),
                _ => null,
            };
        }

        DateOnly? dataTransacao = null;
        if (TryGetProp(byKey, mapping.DatePropertyId, out var dateEl, out var dateType) && dateType == "date")
        {
            dataTransacao = ExtractDate(dateEl);
        }

        decimal valor = 0m;
        if (TryGetProp(byKey, mapping.AmountPropertyId, out var amountEl, out var amountType) &&
            amountType == "number" &&
            amountEl.TryGetProperty("number", out var numEl) &&
            numEl.ValueKind == JsonValueKind.Number)
        {
            valor = numEl.GetDecimal();
        }

        string tipo = "Despesa";
        if (TryGetProp(byKey, mapping.TypePropertyId, out var typeEl, out var typePropType))
        {
            var rawType = ExtractTextValue(typeEl, typePropType);
            if (!string.IsNullOrWhiteSpace(rawType))
            {
                if (mapping.IncomeTypeValues is { Count: > 0 })
                {
                    var isIncome = mapping.IncomeTypeValues.Any(v =>
                        string.Equals(v.Trim(), rawType.Trim(), StringComparison.OrdinalIgnoreCase));
                    tipo = isIncome ? "Receita" : "Despesa";
                }
                else
                {
                    tipo = rawType;
                }
            }
        }

        string? banco = null;
        if (TryGetProp(byKey, mapping.BankPropertyId, out var bankEl, out var bankType))
        {
            banco = ExtractTextValue(bankEl, bankType);
        }

        string? categoria = null;
        if (TryGetProp(byKey, mapping.CategoryPropertyId, out var catEl, out var catType))
        {
            categoria = ExtractTextValue(catEl, catType);
        }

        string? ReadText(string? propertyId) =>
            TryGetProp(byKey, propertyId, out var element, out var type) ? ExtractTextValue(element, type) : null;

        var situacao = TryGetProp(byKey, mapping.StatusPropertyId, out var statusEl, out var statusType) &&
            statusType == "checkbox"
                ? statusEl.TryGetProperty("checkbox", out var box) && box.ValueKind == JsonValueKind.True
                    ? LoanFields.Paid
                    : LoanFields.Unpaid
                : ReadText(mapping.StatusPropertyId);

        return new ParsedNotionTransaction(
            NotionPageId: pageId,
            DataTransacao: dataTransacao,
            Descricao: descricao ?? string.Empty,
            Tipo: tipo,
            Valor: valor,
            Banco: string.IsNullOrWhiteSpace(banco) ? "Não informado" : banco,
            Categoria: string.IsNullOrWhiteSpace(categoria) ? "Sem categoria" : categoria,
            NotionCreatedAt: createdAt,
            NotionLastEditedAt: editedAt,
            Pessoa: ReadText(mapping.PersonPropertyId),
            Situacao: situacao,
            FormaPagamento: ReadText(mapping.PaymentMethodPropertyId));
    }

    private static bool TryGetProp(
        Dictionary<string, JsonElement> byKey,
        string? propertyId,
        out JsonElement element,
        out string? propType)
    {
        element = default;
        propType = null;

        if (string.IsNullOrWhiteSpace(propertyId) || !byKey.TryGetValue(propertyId, out element))
        {
            return false;
        }

        if (element.TryGetProperty("type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String)
        {
            propType = typeEl.GetString();
            return true;
        }

        return false;
    }

    private static string? ExtractTextValue(JsonElement val, string? propType) =>
        propType switch
        {
            "select" => ExtractNamedProperty(val, "select"),
            "status" => ExtractNamedProperty(val, "status"),
            "multi_select" => ExtractFirstMultiSelect(val),
            "rich_text" => ExtractPlainText(val, "rich_text"),
            _ => null,
        };

    internal static string NormalizeKey(string raw)
    {
        var decomposed = raw.Trim().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
        }
        return sb.ToString();
    }

    private static string? ExtractPlainText(JsonElement prop, string arrayName)
    {
        if (!prop.TryGetProperty(arrayName, out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var sb = new StringBuilder();
        foreach (var segment in arr.EnumerateArray())
        {
            if (segment.TryGetProperty("plain_text", out var pt) && pt.ValueKind == JsonValueKind.String)
            {
                sb.Append(pt.GetString());
            }
        }
        var text = sb.ToString().Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private static string? ExtractNamedProperty(JsonElement prop, string objectName)
    {
        if (!prop.TryGetProperty(objectName, out var obj) || obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return obj.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
            ? nameEl.GetString()?.Trim()
            : null;
    }

    private static string? ExtractFirstMultiSelect(JsonElement prop)
    {
        if (!prop.TryGetProperty("multi_select", out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var item in arr.EnumerateArray())
        {
            if (item.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
            {
                var name = nameEl.GetString()?.Trim();
                if (!string.IsNullOrEmpty(name))
                {
                    return name;
                }
            }
        }
        return null;
    }

    private static DateOnly? ExtractDate(JsonElement prop)
    {
        if (!prop.TryGetProperty("date", out var dateObj) || dateObj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!dateObj.TryGetProperty("start", out var startEl) || startEl.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var raw = startEl.GetString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var datePart = raw.Length >= 10 ? raw[..10] : raw;
        return DateOnly.TryParseExact(datePart, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : null;
    }
}

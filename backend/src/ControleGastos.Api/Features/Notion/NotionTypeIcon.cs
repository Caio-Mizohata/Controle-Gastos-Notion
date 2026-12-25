using System.Text.Json;
using System.Text.Json.Nodes;
using ControleGastos.Api.Common.Data;

namespace ControleGastos.Api.Features.Notion;

/// <summary>Icon beside the page title: red down arrow for expenses, green up arrow for income.</summary>
public static class NotionTypeIcon
{
    // Notion turns these addresses into its native icons, in every API version.
    private const string IconsUrl = "https://www.notion.so/icons/";
    private const string Expense = "arrow-down";
    private const string Income = "arrow-up";

    public static JsonObject For(string type)
    {
        var file = IsIncome(type) ? $"{Income}_green.svg" : $"{Expense}_red.svg";
        return new JsonObject
        {
            ["type"] = "external",
            ["external"] = new JsonObject { ["url"] = IconsUrl + file },
        };
    }

    /// <summary>Null when the page already has the right arrow or an icon chosen by the user.</summary>
    public static JsonObject? ForUpdate(string type, JsonElement page)
    {
        if (!page.TryGetProperty("icon", out var icon) || icon.ValueKind != JsonValueKind.Object)
        {
            return For(type);
        }

        return ReadName(icon) is Expense or Income && ReadName(icon) != (IsIncome(type) ? Income : Expense)
            ? For(type)
            : null;
    }

    private static bool IsIncome(string type) => DomainMappers.NormalizeTransactionType(type) == "income";

    private static string? ReadName(JsonElement icon)
    {
        if (icon.TryGetProperty("icon", out var native) && native.TryGetProperty("name", out var name))
        {
            return name.GetString()?.Replace('_', '-');
        }

        return icon.TryGetProperty("external", out var external) &&
            external.TryGetProperty("url", out var url) &&
            url.GetString() is { } address &&
            address.StartsWith(IconsUrl, StringComparison.Ordinal)
                ? address[IconsUrl.Length..].Split('_')[0]
                : null;
    }
}

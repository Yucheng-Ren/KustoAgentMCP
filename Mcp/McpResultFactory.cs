using System.Collections;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using KustoAgent.Models;
using KustoAgent.Services;
using Newtonsoft.Json.Linq;

namespace KustoAgent.Mcp;

internal static class McpResultFactory
{
    public static McpToolResult FromQueryResult(QueryResult result, bool includeDataPreview = true)
    {
        var toolResult = new McpToolResult
        {
            StructuredContent = BuildStructuredContent(result),
            IsError = !result.Success
        };

        toolResult.AddText(OutputFormatter.CreateSummary(result));

        if (!result.Success && !string.IsNullOrWhiteSpace(result.ErrorMessage))
        {
            toolResult.AddText(result.ErrorMessage!);
        }
        else if (includeDataPreview && result.Success && result.Data.Count > 0)
        {
            toolResult.AddText(CreatePreview(result.Data));
        }

        return toolResult;
    }

    public static JsonObject BuildStructuredContent(QueryResult result)
    {
        var content = new JsonObject
        {
            ["success"] = result.Success,
            ["rowCount"] = result.RowCount,
            ["executionTimeMs"] = result.ExecutionTime.TotalMilliseconds,
            ["clientRequestId"] = result.ClientRequestId
        };

        if (!result.Success && !string.IsNullOrWhiteSpace(result.ErrorMessage))
        {
            content["errorMessage"] = result.ErrorMessage;
        }

        var rows = new JsonArray();
        foreach (var row in result.Data)
        {
            rows.Add(ConvertDictionary(row.Select(kvp => new KeyValuePair<string, object?>(kvp.Key, kvp.Value))));
        }

        content["data"] = rows;
        return content;
    }

    private static string CreatePreview(IReadOnlyList<Dictionary<string, object>> rows)
    {
        var previewCount = Math.Min(rows.Count, 5);
        var previewArray = new JsonArray();

        for (var i = 0; i < previewCount; i++)
        {
            previewArray.Add(ConvertDictionary(rows[i].Select(kvp => new KeyValuePair<string, object?>(kvp.Key, kvp.Value))));
        }

        if (rows.Count > previewCount)
        {
            previewArray.Add(new JsonObject
            {
                ["type"] = "note",
                ["message"] = $"{rows.Count - previewCount} additional rows omitted from preview"
            });
        }

        var options = new JsonSerializerOptions
        {
            WriteIndented = true
        };

        return previewArray.ToJsonString(options);
    }

    private static JsonObject ConvertDictionary(IEnumerable<KeyValuePair<string, object?>> entries)
    {
        var obj = new JsonObject();
        foreach (var (key, value) in entries)
        {
            obj[key] = ConvertValue(value);
        }
        return obj;
    }

    private static JsonNode? ConvertValue(object? value)
    {
        if (value is null || value is DBNull)
        {
            return null;
        }

        if (value is JValue jValue)
        {
            return ConvertValue(jValue.Value);
        }

        if (value is JArray jArray)
        {
            var array = new JsonArray();
            foreach (var item in jArray)
            {
                array.Add(ConvertValue(item));
            }
            return array;
        }

        if (value is JObject jObject)
        {
            var obj = new JsonObject();
            foreach (var property in jObject.Properties())
            {
                obj[property.Name] = ConvertValue(property.Value);
            }
            return obj;
        }

        if (value is IDictionary<string, object?> dict)
        {
            return ConvertDictionary(dict);
        }

        if (value is IEnumerable enumerable and not string)
        {
            var array = new JsonArray();
            foreach (var item in enumerable)
            {
                array.Add(ConvertValue(item));
            }
            return array;
        }

        return value switch
        {
            bool b => JsonValue.Create(b),
            int i => JsonValue.Create(i),
            long l => JsonValue.Create(l),
            float f when float.IsFinite(f) => JsonValue.Create(f),
            float f => JsonValue.Create(f.ToString(CultureInfo.InvariantCulture)),
            double d when double.IsFinite(d) => JsonValue.Create(d),
            double d => JsonValue.Create(d.ToString(CultureInfo.InvariantCulture)),
            decimal dec => JsonValue.Create(dec),
            DateTime dt => JsonValue.Create(dt),
            DateTimeOffset dto => JsonValue.Create(dto),
            Guid guid => JsonValue.Create(guid),
            string s => JsonValue.Create(s),
            _ => JsonValue.Create(value.ToString())
        };
    }
}

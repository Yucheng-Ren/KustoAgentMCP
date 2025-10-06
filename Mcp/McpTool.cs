using System.Text.Json.Nodes;

namespace KustoAgent.Mcp;

/// <summary>
/// Represents an MCP tool definition and handler.
/// </summary>
public class McpTool
{
    public McpTool(
        string name,
        string? description,
        JsonObject inputSchema,
        Func<JsonObject?, IServiceProvider, CancellationToken, Task<McpToolResult>> handler,
        JsonObject? outputSchema = null)
    {
        Name = name;
        Description = description;
        InputSchema = inputSchema ?? throw new ArgumentNullException(nameof(inputSchema));
        Handler = handler ?? throw new ArgumentNullException(nameof(handler));
        OutputSchema = outputSchema;
    }

    public string Name { get; }

    public string? Description { get; }

    public JsonObject InputSchema { get; }

    public JsonObject? OutputSchema { get; }

    public Func<JsonObject?, IServiceProvider, CancellationToken, Task<McpToolResult>> Handler { get; }

    /// <summary>
    /// Creates a JSON representation compatible with MCP Tool definition schema.
    /// </summary>
    public JsonObject ToJson()
    {
        var tool = new JsonObject
        {
            ["name"] = Name,
            ["inputSchema"] = InputSchema.DeepClone()
        };

        if (!string.IsNullOrWhiteSpace(Description))
        {
            tool["description"] = Description;
        }

        if (OutputSchema is not null)
        {
            tool["outputSchema"] = OutputSchema.DeepClone();
        }

        return tool;
    }
}

/// <summary>
/// Result information returned from an MCP tool invocation.
/// </summary>
public class McpToolResult
{
    public List<JsonObject> Content { get; } = new();

    public JsonNode? StructuredContent { get; set; }

    public bool IsError { get; set; }

    public void AddText(string text)
    {
        Content.Add(CreateTextContent(text));
    }

    public static McpToolResult FromText(string text)
    {
        var result = new McpToolResult();
        result.AddText(text);
        return result;
    }

    public static JsonObject CreateTextContent(string text)
    {
        return new JsonObject
        {
            ["type"] = "text",
            ["text"] = text
        };
    }
}

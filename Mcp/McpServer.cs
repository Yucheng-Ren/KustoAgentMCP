using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace KustoAgent.Mcp;

public class McpRequestProcessor
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<McpRequestProcessor> _logger;
    private readonly IReadOnlyDictionary<string, McpTool> _tools;
    private readonly IReadOnlyDictionary<string, McpPrompt> _prompts;

    public McpRequestProcessor(
        IServiceScopeFactory scopeFactory,
        IEnumerable<McpTool> tools,
        IEnumerable<McpPrompt> prompts,
        ILogger<McpRequestProcessor> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _tools = tools.ToDictionary(tool => tool.Name, StringComparer.OrdinalIgnoreCase);
        _prompts = prompts.ToDictionary(prompt => prompt.Name, StringComparer.OrdinalIgnoreCase);
    }

    public async Task<JsonObject?> ProcessAsync(JsonObject message, CancellationToken cancellationToken)
    {
        var idNode = message.TryGetPropertyValue("id", out var idValue) ? idValue : null;
        if (!message.TryGetPropertyValue("method", out var methodNode))
        {
            return CreateErrorResponse(idNode, -32600, "Invalid request: missing method.");
        }

        var method = methodNode?.GetValue<string>();
        var paramsNode = message.TryGetPropertyValue("params", out var paramsValue) ? paramsValue as JsonObject : null;

        try
        {
            switch (method)
            {
                case "initialize":
                    return CreateResultResponse(idNode, await HandleInitializeAsync(cancellationToken));
                case "ping":
                    return CreateResultResponse(idNode, new JsonObject());
                case "shutdown":
                    return CreateResultResponse(idNode, new JsonObject());
                case "initialized":
                    _logger.LogInformation("Client signaled initialization complete");
                    return idNode is null ? null : CreateResultResponse(idNode, new JsonObject());
                case "tools/list":
                    return CreateResultResponse(idNode, await HandleToolsListAsync(cancellationToken));
                case "tools/call":
                    return await HandleToolsCallAsync(idNode, paramsNode, cancellationToken);
                case "prompts/list":
                    return CreateResultResponse(idNode, await HandlePromptsListAsync(cancellationToken));
                case "prompts/get":
                    return await HandlePromptsGetAsync(idNode, paramsNode, cancellationToken);
                default:
                    if (idNode is null)
                    {
                        _logger.LogDebug("Ignoring notification for unknown method {Method}", method);
                        return null;
                    }

                    _logger.LogWarning("Method {Method} not implemented", method);
                    return CreateErrorResponse(idNode, -32601, $"Method '{method}' not implemented");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing method {Method}", method);
            return CreateErrorResponse(idNode, -32000, ex.Message);
        }
    }

    private async Task<JsonObject> HandleInitializeAsync(CancellationToken cancellationToken)
    {
        await Task.CompletedTask;
        return new JsonObject
        {
            ["protocolVersion"] = "1.0",
            ["serverInfo"] = new JsonObject
            {
                ["name"] = "KustoAgent MCP Server",
                ["version"] = typeof(McpRequestProcessor).Assembly.GetName().Version?.ToString() ?? "1.0.0"
            },
            ["capabilities"] = new JsonObject
            {
                ["tools"] = new JsonObject(),
                ["prompts"] = new JsonObject()
            }
        };
    }

    private async Task<JsonObject> HandleToolsListAsync(CancellationToken cancellationToken)
    {
        await Task.CompletedTask;
        var toolsArray = new JsonArray();
        foreach (var tool in _tools.Values)
        {
            toolsArray.Add(tool.ToJson());
        }

        return new JsonObject
        {
            ["tools"] = toolsArray
        };
    }

    private async Task<JsonObject> HandlePromptsListAsync(CancellationToken cancellationToken)
    {
        await Task.CompletedTask;
        var promptsArray = new JsonArray();
        foreach (var prompt in _prompts.Values)
        {
            promptsArray.Add(prompt.ToJson());
        }

        return new JsonObject
        {
            ["prompts"] = promptsArray
        };
    }

    private async Task<JsonObject?> HandlePromptsGetAsync(JsonNode? idNode, JsonObject? paramsNode, CancellationToken cancellationToken)
    {
        if (paramsNode is null || !paramsNode.TryGetPropertyValue("name", out var nameNode))
        {
            return CreateErrorResponse(idNode, -32602, "Missing prompt name");
        }

        var promptName = nameNode?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(promptName))
        {
            return CreateErrorResponse(idNode, -32602, "Prompt name cannot be empty");
        }

        if (!_prompts.ContainsKey(promptName))
        {
            return CreateErrorResponse(idNode, -32004, $"Unknown prompt '{promptName}'");
        }

        var argumentsNode = paramsNode.TryGetPropertyValue("arguments", out var argsNode) ? argsNode as JsonObject : null;

        await Task.CompletedTask;
        var promptResult = PromptFactory.GetPrompt(promptName, argumentsNode);

        if (promptResult is null)
        {
            return CreateErrorResponse(idNode, -32000, $"Failed to generate prompt '{promptName}'");
        }

        return CreateResultResponse(idNode, promptResult.ToJson());
    }

    private async Task<JsonObject?> HandleToolsCallAsync(JsonNode? idNode, JsonObject? paramsNode, CancellationToken cancellationToken)
    {
        if (paramsNode is null || !paramsNode.TryGetPropertyValue("name", out var nameNode))
        {
            return CreateErrorResponse(idNode, -32602, "Missing tool name");
        }

        var toolName = nameNode?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(toolName))
        {
            return CreateErrorResponse(idNode, -32602, "Tool name cannot be empty");
        }

        if (!_tools.TryGetValue(toolName, out var tool))
        {
            return CreateErrorResponse(idNode, -32004, $"Unknown tool '{toolName}'");
        }

        var argumentsNode = paramsNode.TryGetPropertyValue("arguments", out var argsNode) ? argsNode as JsonObject : null;

        using var scope = _scopeFactory.CreateScope();
        var result = await tool.Handler(argumentsNode, scope.ServiceProvider, cancellationToken);

        if (result.Content.Count == 0)
        {
            result.AddText("Tool executed successfully but returned no content.");
        }

        var contentArray = new JsonArray();
        foreach (var block in result.Content)
        {
            contentArray.Add(block.DeepClone());
        }

        var payload = new JsonObject
        {
            ["content"] = contentArray
        };

        if (result.StructuredContent is not null)
        {
            payload["structuredContent"] = result.StructuredContent;
        }

        if (result.IsError)
        {
            payload["isError"] = true;
        }

        return CreateResultResponse(idNode, payload);
    }

    private static JsonObject CreateResultResponse(JsonNode? idNode, JsonObject result)
    {
        var response = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["result"] = result
        };

        if (idNode is not null)
        {
            response["id"] = idNode.DeepClone();
        }

        return response;
    }

    private static JsonObject CreateErrorResponse(JsonNode? idNode, int code, string message)
    {
        var error = new JsonObject
        {
            ["code"] = code,
            ["message"] = message
        };

        var response = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["error"] = error
        };

        if (idNode is not null)
        {
            response["id"] = idNode.DeepClone();
        }

        return response;
    }
}

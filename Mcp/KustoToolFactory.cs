using System.Text.Json.Nodes;
using KustoAgent.Models;
using KustoAgent.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KustoAgent.Mcp;

internal static class KustoToolFactory
{
    public static IReadOnlyCollection<McpTool> CreateTools()
    {
        return new List<McpTool>
        {
            CreateExecuteQueryTool(),
            CreateWorkflowErrorsTemplateTool(),
            CreateIsCustomizationTool(),
            CreatePowerFlowDailyErrorTool()
        };
    }

    private static McpTool CreateExecuteQueryTool()
    {
        var inputSchema = new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["required"] = new JsonArray { "query" },
            ["properties"] = new JsonObject
            {
                ["query"] = new JsonObject
                {
                    ["type"] = "string",
                    ["description"] = "Kusto Query Language statement to execute"
                },
                ["database"] = new JsonObject
                {
                    ["type"] = new JsonArray { "string", "null" },
                    ["description"] = "Optional database override"
                },
                ["parameters"] = new JsonObject
                {
                    ["type"] = new JsonArray { "object", "null" },
                    ["description"] = "Query parameters as key/value pairs",
                    ["additionalProperties"] = true
                },
                ["clientRequestId"] = new JsonObject
                {
                    ["type"] = new JsonArray { "string", "null" },
                    ["description"] = "Optional client request identifier"
                }
            }
        };

        return new McpTool(
            name: "kusto_execute_query",
            description: "Execute a KQL query against the configured cluster",
            inputSchema: inputSchema,
            handler: async (arguments, services, cancellationToken) =>
            {
                var args = arguments ?? throw new ArgumentException("Arguments are required");

                if (!args.TryGetPropertyValue("query", out var queryNode))
                {
                    throw new ArgumentException("The 'query' argument is required");
                }

                var query = queryNode?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(query))
                {
                    throw new ArgumentException("The 'query' argument cannot be empty");
                }

                var kustoAgent = services.GetRequiredService<Services.KustoAgent>();
                await kustoAgent.InitializeAsync();

                var request = new QueryRequest
                {
                    Query = query!,
                    Database = GetOptionalString(args, "database") ?? string.Empty,
                    ClientRequestId = GetOptionalString(args, "clientRequestId"),
                    Parameters = ConvertParameters(args, "parameters")
                };

                var result = await kustoAgent.ExecuteQueryAsync(request);
                return McpResultFactory.FromQueryResult(result);
            },
            outputSchema: CreateQueryOutputSchema());
    }

    private static McpTool CreateWorkflowErrorsTemplateTool()
    {
        var inputSchema = new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["required"] = new JsonArray { "actionName", "environmentId" },
            ["properties"] = new JsonObject
            {
                ["actionName"] = new JsonObject
                {
                    ["type"] = "string",
                    ["description"] = "Workflow action name to search for"
                },
                ["environmentId"] = new JsonObject
                {
                    ["type"] = "string",
                    ["description"] = "Environment identifier used in the template"
                }
            }
        };

        return new McpTool(
            name: "kusto_workflow_errors_template",
            description: "Run the predefined workflow error analysis template query",
            inputSchema: inputSchema,
            handler: async (arguments, services, cancellationToken) =>
            {
                var args = arguments ?? throw new ArgumentException("Arguments are required");
                var actionName = GetRequiredString(args, "actionName");
                var environmentId = GetRequiredString(args, "environmentId");

                var templatePath = ResolveTemplatePath("workflow-errors-template.kql");
                var queryTemplate = await File.ReadAllTextAsync(templatePath, cancellationToken);

                var query = queryTemplate
                    .Replace("{ACTION_NAME}", EscapeForKustoLiteral(actionName))
                    .Replace("{ENVIRONMENT_ID}", EscapeForKustoLiteral(environmentId));

                var kustoAgent = services.GetRequiredService<Services.KustoAgent>();
                await kustoAgent.InitializeAsync();

                var request = new QueryRequest
                {
                    Query = query,
                    Database = string.Empty
                };

                var result = await kustoAgent.ExecuteQueryAsync(request);
                return McpResultFactory.FromQueryResult(result);
            },
            outputSchema: CreateQueryOutputSchema());
    }

    private static McpTool CreateIsCustomizationTool()
    {
        var inputSchema = new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["required"] = new JsonArray { "objectName" },
            ["properties"] = new JsonObject
            {
                ["objectName"] = new JsonObject
                {
                    ["type"] = "string",
                    ["description"] = "Object name to check for customization"
                }
            }
        };

        return new McpTool(
            name: "kusto_is_customization",
            description: "Check if an object is a customization by querying ObjectInfo table against AxProdProd database. Returns true if the object is a customization (not found in standard objects), false otherwise.",
            inputSchema: inputSchema,
            handler: async (arguments, services, cancellationToken) =>
            {
                var args = arguments ?? throw new ArgumentException("Arguments are required");
                var objectName = GetRequiredString(args, "objectName");

                // Build the query with the object name using a let statement
                var query = $@"let objectName = ""{EscapeForKustoLiteral(objectName)}"";
                            ObjectInfo 
                            | where Object == tolower(objectName)
                            | where TypeObject contains tolower(objectName)";

                // Get the current configuration
                var originalSettings = services.GetRequiredService<IOptions<KustoSettings>>().Value;

                // Create a temporary settings object for the specific cluster/database
                var tempSettings = new KustoSettings
                {
                    ClusterUri = "https://dynaxprod.kusto.windows.net/",
                    DefaultDatabase = "AxProdProd",
                    AuthenticationMethod = originalSettings.AuthenticationMethod,
                    ConnectionTimeoutSeconds = originalSettings.ConnectionTimeoutSeconds,
                    ClientRequestIdPrefix = originalSettings.ClientRequestIdPrefix,
                    EnableRetryLogic = originalSettings.EnableRetryLogic,
                    MaxRetryAttempts = originalSettings.MaxRetryAttempts,
                    RetryDelaySeconds = originalSettings.RetryDelaySeconds
                };

                // Create a new KustoAgent instance with the temporary settings
                // Important: Use a NEW HttpClient to avoid connection pooling issues with the wrong cluster
                var authProvider = services.GetRequiredService<AuthenticationProvider>();
                var logger = services.GetRequiredService<ILogger<Services.KustoAgent>>();
                var newHttpClient = new HttpClient();

                var tempKustoAgent = new Services.KustoAgent(
                    Options.Create(tempSettings),
                    authProvider,
                    logger,
                    newHttpClient);

                await tempKustoAgent.InitializeAsync();

                var request = new QueryRequest
                {
                    Query = query,
                    Database = "AxProdProd"
                };

                var result = await tempKustoAgent.ExecuteQueryAsync(request);

                // Determine if it's a customization
                // If query returns no results, it IS a customization
                // If query returns results, it is NOT a customization
                var isCustomization = result.Success && result.RowCount == 0;

                var toolResult = new McpToolResult();
                toolResult.AddText($"Object: {objectName}");
                toolResult.AddText($"Query executed: {query}");
                toolResult.AddText($"Is Customization: {isCustomization}");
                toolResult.AddText($"Query returned {result.RowCount} row(s)");

                if (!result.Success)
                {
                    toolResult.IsError = true;
                    toolResult.AddText($"Query failed: {result.ErrorMessage}");
                }
                else if (result.Data != null && result.Data.Count > 0)
                {
                    toolResult.AddText("\nFirst 5 rows of query results:");
                    foreach (var row in result.Data.Take(5))
                    {
                        var rowJson = System.Text.Json.JsonSerializer.Serialize(row, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
                        toolResult.AddText(rowJson);
                    }
                }

                toolResult.StructuredContent = new JsonObject
                {
                    ["objectName"] = objectName,
                    ["isCustomization"] = isCustomization,
                    ["rowCount"] = result.RowCount,
                    ["success"] = result.Success,
                    ["executionTimeMs"] = result.ExecutionTime.TotalMilliseconds,
                    ["errorMessage"] = result.ErrorMessage,
                    ["query"] = query,
                    ["sampleResults"] = result.Data != null && result.Data.Count > 0
                        ? System.Text.Json.JsonSerializer.SerializeToNode(result.Data.Take(5))
                        : null
                };

                return toolResult;
            });
    }

    private static McpTool CreatePowerFlowDailyErrorTool()
    {
        var inputSchema = new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["required"] = new JsonArray(),
            ["properties"] = new JsonObject()
        };

        return new McpTool(
            name: "kusto_powerflow_daily_error",
            description: "Run the PowerFlowDailyError.kql query to analyze Power Flow errors from the last 24 hours. This query examines workflow action failures for specific flows (Email Inbound, Email Inbound - Self healing, Email Outbound) in the SCM team, filtering for errors that occurred more than 3 times.",
            inputSchema: inputSchema,
            handler: async (arguments, services, cancellationToken) =>
            {
                var templatePath = ResolveTemplatePath("PowerFlowDailyError.kql");
                var query = await File.ReadAllTextAsync(templatePath, cancellationToken);

                var kustoAgent = services.GetRequiredService<Services.KustoAgent>();
                await kustoAgent.InitializeAsync();

                var request = new QueryRequest
                {
                    Query = query,
                    Database = string.Empty
                };

                var result = await kustoAgent.ExecuteQueryAsync(request);
                return McpResultFactory.FromQueryResult(result);
            },
            outputSchema: CreateQueryOutputSchema());
    }

    private static JsonObject CreateQueryOutputSchema()
    {
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["success"] = new JsonObject { ["type"] = "boolean" },
                ["rowCount"] = new JsonObject { ["type"] = "integer" },
                ["executionTimeMs"] = new JsonObject { ["type"] = "number" },
                ["clientRequestId"] = new JsonObject { ["type"] = new JsonArray { "string", "null" } },
                ["errorMessage"] = new JsonObject { ["type"] = new JsonArray { "string", "null" } },
                ["data"] = new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["additionalProperties"] = true
                    }
                }
            },
            ["required"] = new JsonArray { "success", "rowCount", "executionTimeMs", "data" }
        };
    }

    private static string? GetOptionalString(JsonObject arguments, string propertyName)
    {
        if (!arguments.TryGetPropertyValue(propertyName, out var node) || node is null)
        {
            return null;
        }

        return node.GetValue<string?>();
    }

    private static string GetRequiredString(JsonObject arguments, string propertyName)
    {
        if (!arguments.TryGetPropertyValue(propertyName, out var node) || node is null)
        {
            throw new ArgumentException($"The '{propertyName}' argument is required");
        }

        var value = node.GetValue<string?>();
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"The '{propertyName}' argument cannot be empty");
        }

        return value!;
    }

    private static Dictionary<string, object>? ConvertParameters(JsonObject arguments, string propertyName)
    {
        if (!arguments.TryGetPropertyValue(propertyName, out var node) || node is not JsonObject obj)
        {
            return null;
        }

        var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in obj)
        {
            result[kvp.Key] = ConvertJsonNodeToClr(kvp.Value) ?? DBNull.Value;
        }

        return result;
    }

    private static object? ConvertJsonNodeToClr(JsonNode? node)
    {
        if (node is null)
        {
            return null;
        }

        if (node is JsonValue value)
        {
            if (value.TryGetValue(out string? s)) return s;
            if (value.TryGetValue(out bool b)) return b;
            if (value.TryGetValue(out int i)) return i;
            if (value.TryGetValue(out long l)) return l;
            if (value.TryGetValue(out double d)) return d;
            if (value.TryGetValue(out decimal dec)) return dec;
            if (value.TryGetValue(out Guid guid)) return guid;
            if (value.TryGetValue(out DateTime dt)) return dt;
            if (value.TryGetValue(out DateTimeOffset dto)) return dto;
            return value.ToJsonString();
        }

        if (node is JsonObject obj)
        {
            var dict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in obj)
            {
                dict[kvp.Key] = ConvertJsonNodeToClr(kvp.Value);
            }
            return dict;
        }

        if (node is JsonArray array)
        {
            var list = new List<object?>(array.Count);
            foreach (var item in array)
            {
                list.Add(ConvertJsonNodeToClr(item));
            }
            return list;
        }

        return node.ToJsonString();
    }

    private static string ResolveTemplatePath(string fileName)
    {
        var baseDirectory = AppContext.BaseDirectory;
        var candidate = Path.Combine(baseDirectory, fileName);
        if (File.Exists(candidate))
        {
            return candidate;
        }

        var rootCandidate = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", fileName);
        return File.Exists(rootCandidate) ? Path.GetFullPath(rootCandidate) : candidate;
    }

    private static string EscapeForKustoLiteral(string value)
    {
        return value.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }
}

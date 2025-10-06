using Microsoft.AspNetCore.Hosting;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using KustoAgent.Mcp;
using KustoAgent.Models;
using KustoAgent.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace KustoAgent;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory
        });

        builder.Configuration.Sources.Clear();
        builder.Configuration
            .SetBasePath(builder.Environment.ContentRootPath)
            .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
            .AddEnvironmentVariables();

        if (args?.Length > 0)
        {
            builder.Configuration.AddCommandLine(args);
        }

        builder.Logging.ClearProviders();
        builder.Logging.AddConsole();
        var configuredLogLevel = builder.Configuration.GetValue<string>("Logging:LogLevel:Default");
        if (!string.IsNullOrWhiteSpace(configuredLogLevel) && Enum.TryParse<LogLevel>(configuredLogLevel, out var parsedLevel))
        {
            builder.Logging.SetMinimumLevel(parsedLevel);
        }
        else
        {
            builder.Logging.SetMinimumLevel(LogLevel.Information);
        }

        var mcpSettingsSection = builder.Configuration.GetSection("McpServer");
        var mcpSettings = mcpSettingsSection.Get<McpServerSettings>() ?? new McpServerSettings();

        builder.Services.Configure<McpServerSettings>(mcpSettingsSection);
        builder.Services.Configure<KustoSettings>(builder.Configuration.GetSection("KustoSettings"));
        builder.Services.Configure<ManagedIdentitySettings>(builder.Configuration.GetSection("ManagedIdentity"));
        builder.Services.Configure<ServicePrincipalSettings>(builder.Configuration.GetSection("ServicePrincipal"));

        builder.Services.AddHttpClient();
        builder.Services.AddSingleton<AuthenticationProvider>();
        builder.Services.AddSingleton<Services.KustoAgent>();
        builder.Services.AddSingleton<IEnumerable<McpTool>>(_ => KustoToolFactory.CreateTools());
        builder.Services.AddSingleton<IEnumerable<McpPrompt>>(_ => PromptFactory.CreatePrompts());
        builder.Services.AddSingleton<McpRequestProcessor>();

        if (mcpSettings.EnableCors)
        {
            builder.Services.AddCors(options =>
            {
                options.AddPolicy("mcp", policy =>
                {
                    var origins = ParseOrigins(mcpSettings.AllowedOrigins);
                    if (origins?.Length > 0)
                    {
                        policy.WithOrigins(origins);
                    }
                    else
                    {
                        policy.AllowAnyOrigin();
                    }

                    policy.AllowAnyHeader();
                    policy.AllowAnyMethod();
                });
            });
        }

        builder.WebHost.UseUrls(mcpSettings.UrlPrefix);

        var app = builder.Build();

        if (mcpSettings.EnableCors)
        {
            app.UseCors("mcp");
        }

        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("KustoAgent.Program");
        var serializerOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = false
        };

        app.MapGet(mcpSettings.HealthcheckPath, () => Results.Json(new { status = "ok" }, serializerOptions));

        app.MapMethods("/", new[] { "OPTIONS" }, () => Results.NoContent());

        app.MapPost("/", async (HttpContext context, McpRequestProcessor processor, CancellationToken cancellationToken) =>
        {
            using var reader = new StreamReader(context.Request.Body, Encoding.UTF8);
            var body = await reader.ReadToEndAsync(cancellationToken);

            if (string.IsNullOrWhiteSpace(body))
            {
                return Results.Json(new { error = new { code = 400, message = "Request body is empty." } }, serializerOptions, statusCode: StatusCodes.Status400BadRequest);
            }

            JsonObject? message;
            try
            {
                message = JsonNode.Parse(body)?.AsObject();
            }
            catch (Exception)
            {
                return Results.Json(new { error = new { code = 400, message = "Invalid JSON payload." } }, serializerOptions, statusCode: StatusCodes.Status400BadRequest);
            }

            if (message is null)
            {
                return Results.Json(new { error = new { code = 400, message = "JSON body must be an object." } }, serializerOptions, statusCode: StatusCodes.Status400BadRequest);
            }

            try
            {
                var response = await processor.ProcessAsync(message, cancellationToken);
                if (response is null)
                {
                    return Results.NoContent();
                }

                return Results.Json(response, serializerOptions);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled error while processing request");
                return Results.Json(new { error = new { code = 500, message = "Internal server error." } }, serializerOptions, statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        try
        {
            await app.RunAsync();
            return 0;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled exception in MCP server");
            return 1;
        }
    }

    private static string[]? ParseOrigins(string? origins)
    {
        if (string.IsNullOrWhiteSpace(origins))
        {
            return null;
        }

        return origins.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}

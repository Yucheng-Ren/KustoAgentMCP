namespace KustoAgent.Models;

public class McpServerSettings
{
    /// <summary>
    /// HTTP listener prefix (e.g. "http://127.0.0.1:8080/"). Must end with a slash.
    /// </summary>
    public string UrlPrefix { get; set; } = "http://127.0.0.1:8080/";

    /// <summary>
    /// Enables permissive CORS headers for browser-based clients.
    /// </summary>
    public bool EnableCors { get; set; }

    /// <summary>
    /// Optional CORS origin override. Ignored when EnableCors is false.
    /// </summary>
    public string? AllowedOrigins { get; set; }

    /// <summary>
    /// Path used for health checks. Defaults to /healthz.
    /// </summary>
    public string HealthcheckPath { get; set; } = "/healthz";
}

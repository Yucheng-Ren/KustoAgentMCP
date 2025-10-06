namespace KustoAgent.Models;

/// <summary>
/// Configuration settings for Kusto connection and behavior
/// </summary>
public class KustoSettings
{
    public string ClusterUri { get; set; } = string.Empty;
    public string DefaultDatabase { get; set; } = string.Empty;
    public string AuthenticationMethod { get; set; } = "Interactive";
    public int ConnectionTimeoutSeconds { get; set; } = 300;
    public string ClientRequestIdPrefix { get; set; } = "KustoAgent";
    public bool EnableRetryLogic { get; set; } = true;
    public int MaxRetryAttempts { get; set; } = 3;
    public int RetryDelaySeconds { get; set; } = 5;
}

/// <summary>
/// Managed Identity configuration
/// </summary>
public class ManagedIdentitySettings
{
    public string? ClientId { get; set; }
}

/// <summary>
/// Service Principal configuration
/// </summary>
public class ServicePrincipalSettings
{
    public string? TenantId { get; set; }
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }
}

/// <summary>
/// Supported authentication methods
/// </summary>
public enum AuthenticationMethod
{
    Interactive,
    ManagedIdentity,
    ServicePrincipal,
    DeviceCode,
    AzureCli
}

/// <summary>
/// Query execution request
/// </summary>
public class QueryRequest
{
    public string Query { get; set; } = string.Empty;
    public string Database { get; set; } = string.Empty;
    public Dictionary<string, object>? Parameters { get; set; }
    public string? ClientRequestId { get; set; }
}

/// <summary>
/// Query execution result
/// </summary>
public class QueryResult
{
    public bool Success { get; set; }
    public string? ErrorMessage { get; set; }
    public List<Dictionary<string, object>> Data { get; set; } = new();
    public int RowCount { get; set; }
    public TimeSpan ExecutionTime { get; set; }
    public string? ClientRequestId { get; set; }
}

/// <summary>
/// Output format options
/// </summary>
public enum OutputFormat
{
    Json,
    Table,
    Csv
}

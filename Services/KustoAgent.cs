using KustoAgent.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using System.Diagnostics;
using System.Text;

namespace KustoAgent.Services;

/// <summary>
/// Main Kusto Agent service for executing queries against Azure Data Explorer using REST API
/// Implements Azure best practices for performance, security, and reliability
/// </summary>
public class KustoAgent
{
    private readonly KustoSettings _settings;
    private readonly AuthenticationProvider _authProvider;
    private readonly ILogger<KustoAgent> _logger;
    private readonly HttpClient _httpClient;
    private readonly SemaphoreSlim _connectionSemaphore = new(1, 1);

    public KustoAgent(
        IOptions<KustoSettings> settings,
        AuthenticationProvider authProvider,
        ILogger<KustoAgent> logger,
        HttpClient httpClient)
    {
        _settings = settings.Value;
        _authProvider = authProvider;
        _logger = logger;
        _httpClient = httpClient;
    }

    /// <summary>
    /// Initializes the Kusto client connection
    /// </summary>
    public async Task InitializeAsync()
    {
        await _connectionSemaphore.WaitAsync();
        try
        {
            _logger.LogInformation("Initializing Kusto REST client for cluster: {ClusterUri}", _settings.ClusterUri);

            if (!_authProvider.ValidateConfiguration())
            {
                throw new InvalidOperationException("Authentication configuration is invalid");
            }

            await _authProvider.ConfigureHttpClientAsync(_httpClient);
            _logger.LogInformation("Kusto REST client initialized successfully");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialize Kusto REST client");
            throw;
        }
        finally
        {
            _connectionSemaphore.Release();
        }
    }

    /// <summary>
    /// Executes a Kusto query with retry logic and comprehensive error handling
    /// </summary>
    /// <param name="request">Query request parameters</param>
    /// <returns>Query execution result</returns>
    public async Task<QueryResult> ExecuteQueryAsync(QueryRequest request)
    {
        var stopwatch = Stopwatch.StartNew();
        var clientRequestId = request.ClientRequestId ?? GenerateClientRequestId();

        _logger.LogInformation("Executing query with Request ID: {ClientRequestId}", clientRequestId);
        _logger.LogDebug("Query: {Query}", request.Query);

        var result = new QueryResult
        {
            ClientRequestId = clientRequestId
        };

        try
        {
            var database = string.IsNullOrEmpty(request.Database) ? _settings.DefaultDatabase : request.Database;

            if (string.IsNullOrEmpty(database))
            {
                throw new ArgumentException("Database must be specified either in request or configuration");
            }

            // Execute query with retry logic
            var queryResult = await ExecuteWithRetryAsync(async () =>
            {
                return await ExecuteRestQueryAsync(database, request.Query, clientRequestId, request.Parameters);
            });

            result.Data = queryResult;
            result.RowCount = result.Data.Count;
            result.Success = true;

            _logger.LogInformation("Query executed successfully. Rows returned: {RowCount}, Execution time: {ExecutionTime}ms",
                result.RowCount, stopwatch.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.ErrorMessage = ex.Message;
            _logger.LogError(ex, "Query execution failed for Request ID: {ClientRequestId}", clientRequestId);
        }
        finally
        {
            stopwatch.Stop();
            result.ExecutionTime = stopwatch.Elapsed;
        }

        return result;
    }

    /// <summary>
    /// Executes a REST query against Kusto
    /// </summary>
    private async Task<List<Dictionary<string, object>>> ExecuteRestQueryAsync(
        string database,
        string query,
        string clientRequestId,
        Dictionary<string, object>? parameters = null)
    {
        await EnsureAuthenticatedAsync();

        var requestBody = new
        {
            db = database,
            csl = query,
            properties = new
            {
                Options = new Dictionary<string, object>
                {
                    ["servertimeout"] = TimeSpan.FromSeconds(_settings.ConnectionTimeoutSeconds)
                },
                Parameters = parameters ?? new Dictionary<string, object>(),
                ClientRequestId = clientRequestId
            }
        };

        var json = JsonConvert.SerializeObject(requestBody);
        var content = new StringContent(json, Encoding.UTF8, "application/json");

        var requestUri = $"{_settings.ClusterUri.TrimEnd('/')}/v1/rest/query";
        var response = await _httpClient.PostAsync(requestUri, content);

        if (!response.IsSuccessStatusCode)
        {
            var errorContent = await response.Content.ReadAsStringAsync();
            throw new HttpRequestException($"Query failed with status {response.StatusCode}: {errorContent}");
        }

        var responseContent = await response.Content.ReadAsStringAsync();
        return ProcessRestResponse(responseContent);
    }

    /// <summary>
    /// Processes REST API response into a list of dictionaries
    /// </summary>
    private static List<Dictionary<string, object>> ProcessRestResponse(string responseContent)
    {
        try
        {
            var response = JsonConvert.DeserializeObject<dynamic>(responseContent);
            var results = new List<Dictionary<string, object>>();

            // Handle the Kusto REST API response format
            // The first table in the response is typically the PrimaryResult with actual data
            // Subsequent tables are metadata (QueryStatus, QueryCompletionInformation, etc.)
            if (response?.Tables != null && response.Tables.Count > 0)
            {
                var primaryTable = response.Tables[0];

                if (primaryTable?.Columns != null && primaryTable?.Rows != null)
                {
                    var columns = ((IEnumerable<dynamic>)primaryTable.Columns!)
                        .Select(col => (string)col.ColumnName)
                        .ToList();

                    foreach (var row in primaryTable.Rows)
                    {
                        var rowDict = new Dictionary<string, object>();
                        var rowValues = ((IEnumerable<dynamic>)row).ToList();

                        for (int i = 0; i < columns.Count && i < rowValues.Count; i++)
                        {
                            rowDict[columns[i]] = rowValues[i] ?? DBNull.Value;
                        }

                        results.Add(rowDict);
                    }
                }
            }

            return results;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Failed to process Kusto response: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Ensures the HTTP client is authenticated
    /// </summary>
    private async Task EnsureAuthenticatedAsync()
    {
        if (_httpClient.DefaultRequestHeaders.Authorization == null)
        {
            await _authProvider.ConfigureHttpClientAsync(_httpClient);
        }
    }

    /// <summary>
    /// Executes operation with retry logic following exponential backoff
    /// </summary>
    private async Task<T> ExecuteWithRetryAsync<T>(Func<Task<T>> operation)
    {
        if (!_settings.EnableRetryLogic)
        {
            return await operation();
        }

        var attempt = 0;
        var delay = TimeSpan.FromSeconds(_settings.RetryDelaySeconds);

        while (attempt < _settings.MaxRetryAttempts)
        {
            try
            {
                return await operation();
            }
            catch (Exception ex) when (attempt < _settings.MaxRetryAttempts - 1 && IsRetryableException(ex))
            {
                attempt++;
                _logger.LogWarning("Operation failed on attempt {Attempt}/{MaxAttempts}. Retrying in {Delay}ms. Error: {Error}",
                    attempt, _settings.MaxRetryAttempts, delay.TotalMilliseconds, ex.Message);

                await Task.Delay(delay);
                delay = TimeSpan.FromMilliseconds(delay.TotalMilliseconds * 2); // Exponential backoff
            }
        }

        // Final attempt without catching exceptions
        return await operation();
    }

    /// <summary>
    /// Determines if an exception is retryable
    /// </summary>
    private static bool IsRetryableException(Exception ex)
    {
        return ex is TaskCanceledException ||
               ex is TimeoutException ||
               ex is HttpRequestException ||
               (ex.Message?.Contains("timeout", StringComparison.OrdinalIgnoreCase) == true) ||
               (ex.Message?.Contains("throttle", StringComparison.OrdinalIgnoreCase) == true);
    }

    /// <summary>
    /// Generates a unique client request ID
    /// </summary>
    private string GenerateClientRequestId()
    {
        return $"{_settings.ClientRequestIdPrefix}_{Guid.NewGuid():N}_{DateTimeOffset.UtcNow:yyyyMMddHHmmss}";
    }

    /// <summary>
    /// Disposes resources
    /// </summary>
    public void Dispose()
    {
        _connectionSemaphore.Dispose();
    }
}
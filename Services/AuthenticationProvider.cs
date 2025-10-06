using Azure.Core;
using Azure.Identity;
using KustoAgent.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Net.Http.Headers;

namespace KustoAgent.Services;

/// <summary>
/// Provides authentication services for HTTP-based integrations (Kusto, IcM, etc.).
/// </summary>
public class AuthenticationProvider
{
    private const string DefaultKustoScope = "https://kusto.kusto.windows.net/.default";

    private readonly KustoSettings _kustoSettings;
    private readonly ManagedIdentitySettings _managedIdentitySettings;
    private readonly ServicePrincipalSettings _servicePrincipalSettings;
    private readonly ILogger<AuthenticationProvider> _logger;
    private TokenCredential? _tokenCredential;

    public AuthenticationProvider(
        IOptions<KustoSettings> kustoSettings,
        IOptions<ManagedIdentitySettings> managedIdentitySettings,
        IOptions<ServicePrincipalSettings> servicePrincipalSettings,
        ILogger<AuthenticationProvider> logger)
    {
        _kustoSettings = kustoSettings.Value;
        _managedIdentitySettings = managedIdentitySettings.Value;
        _servicePrincipalSettings = servicePrincipalSettings.Value;
        _logger = logger;
    }

    /// <summary>
    /// Gets an access token using the configured credential.
    /// </summary>
    /// <param name="scopes">Optional scopes to request. Defaults to the Kusto scope.</param>
    public async Task<string> GetAccessTokenAsync(string[]? scopes = null)
    {
        if (_tokenCredential == null)
        {
            _tokenCredential = CreateTokenCredential();
        }

        var effectiveScopes = scopes is { Length: > 0 }
            ? scopes
            : new[] { DefaultKustoScope };

        var tokenRequestContext = new TokenRequestContext(effectiveScopes);
        var token = await _tokenCredential.GetTokenAsync(tokenRequestContext, CancellationToken.None);
        return token.Token;
    }

    /// <summary>
    /// Gets an access token using the configured credential.
    /// </summary>
    public Task<string> GetAccessTokenAsync(string scope) => GetAccessTokenAsync(new[] { scope });

    /// <summary>
    /// Configures an HTTP client with bearer authentication and JSON accept headers.
    /// </summary>
    public async Task ConfigureHttpClientAsync(HttpClient httpClient, string? scope = null)
    {
        var token = await GetAccessTokenAsync(scope is null ? null : new[] { scope });
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        httpClient.DefaultRequestHeaders.Accept.Clear();
        httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    private TokenCredential CreateTokenCredential()
    {
        _logger.LogInformation("Creating token credential with authentication method: {AuthMethod}",
            _kustoSettings.AuthenticationMethod);

        return _kustoSettings.AuthenticationMethod.ToLowerInvariant() switch
        {
            "interactive" => new InteractiveBrowserCredential(),
            "managedidentity" => CreateManagedIdentityCredential(),
            "serviceprincipal" => CreateServicePrincipalCredential(),
            "devicecode" => new DeviceCodeCredential(),
            "azurecli" => new AzureCliCredential(),
            _ => throw new InvalidOperationException($"Unsupported authentication method: {_kustoSettings.AuthenticationMethod}")
        };
    }

    private TokenCredential CreateManagedIdentityCredential()
    {
        _logger.LogInformation("Configuring managed identity authentication");

        if (!string.IsNullOrEmpty(_managedIdentitySettings.ClientId))
        {
            _logger.LogInformation("Using user-assigned managed identity with Client ID: {ClientId}",
                _managedIdentitySettings.ClientId);
            return new ManagedIdentityCredential(_managedIdentitySettings.ClientId);
        }

        _logger.LogInformation("Using system-assigned managed identity");
        return new ManagedIdentityCredential();
    }

    private TokenCredential CreateServicePrincipalCredential()
    {
        if (string.IsNullOrEmpty(_servicePrincipalSettings.TenantId) ||
            string.IsNullOrEmpty(_servicePrincipalSettings.ClientId) ||
            string.IsNullOrEmpty(_servicePrincipalSettings.ClientSecret))
        {
            throw new InvalidOperationException(
                "Service Principal authentication requires TenantId, ClientId, and ClientSecret to be configured");
        }

        _logger.LogInformation("Configuring service principal authentication for Client ID: {ClientId}",
            _servicePrincipalSettings.ClientId);

        return new ClientSecretCredential(
            _servicePrincipalSettings.TenantId,
            _servicePrincipalSettings.ClientId,
            _servicePrincipalSettings.ClientSecret);
    }

    public bool ValidateConfiguration()
    {
        try
        {
            switch (_kustoSettings.AuthenticationMethod.ToLowerInvariant())
            {
                case "interactive":
                case "devicecode":
                case "azurecli":
                    return true;
                case "managedidentity":
                    return true;
                case "serviceprincipal":
                    return !string.IsNullOrEmpty(_servicePrincipalSettings.TenantId) &&
                           !string.IsNullOrEmpty(_servicePrincipalSettings.ClientId) &&
                           !string.IsNullOrEmpty(_servicePrincipalSettings.ClientSecret);
                default:
                    _logger.LogError("Unknown authentication method: {AuthMethod}", _kustoSettings.AuthenticationMethod);
                    return false;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error validating authentication configuration");
            return false;
        }
    }
}

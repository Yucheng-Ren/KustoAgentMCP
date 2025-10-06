# Kusto MCP Server

A .NET 9 Model Context Protocol (MCP) server that exposes Azure Data Explorer (Kusto) operations as HTTP endpoints speaking JSON-RPC 2.0. The server listens on a configurable loopback address and can be attached to any MCP-compatible client that understands HTTP transports.

## Features

- **HTTP transport** with JSON-RPC 2.0 request/response semantics, including initialize/ping/shutdown.
- **Kusto-aware tooling** for queries, the workflow error template, and IcM web scraping.
- **Structured results** surfaced through the MCP `structuredContent` channel plus human-readable text summaries.
- **Azure-ready authentication** via Managed Identity, Service Principal, Device Code, Interactive browser, or Azure CLI.
- **Production hardening** inherited from the original agent: retry logic, logging, configurable timeouts, and health-check endpoint.
- **MCP Prompts** for guided multi-step workflows like Power Flow error analysis.

## Supported tools

| Tool name | Description | Required arguments |
|-----------|-------------|--------------------|
| `kusto_execute_query` | Execute an arbitrary KQL query. Returns result rows and timing metrics. | `query` |
| `kusto_workflow_errors_template` | Runs the predefined workflow error analysis template. | `actionName`, `environmentId` |
| `kusto_powerflow_daily_error` | Analyze Power Flow errors from the last 24 hours. | (none) |
| `kusto_is_customization` | Check if an object is a customization. | `objectName` |
| `icm_playwright_login` | Interactive login to IcM/internal sites (one-time setup). Opens browser for manual auth. | `loginUrl` |
| `icm_playwright_fetch` | Fetch content from IcM/internal sites using saved auth. Runs headless with optional JS execution. | `url`, _optional:_ `waitForSelector`, `executeScript` |

The JSON schemas for inputs/outputs are advertised through `tools/list` so MCP clients can render forms and validate payloads automatically.

**Playwright Web Scraping** - The IcM tools use Playwright for browser automation to access pages without API endpoints. See [MCP_PLAYWRIGHT_TOOLS.md](MCP_PLAYWRIGHT_TOOLS.md) for detailed documentation.

## Supported prompts

| Prompt name | Description |
|-------------|-------------|
| `powerflow_error_analysis` | Multi-step workflow to analyze Power Flow errors: runs daily error check, queries detailed errors for each failure, and identifies root causes. |

See [PROMPT_USAGE.md](PROMPT_USAGE.md) for detailed instructions on using the Power Flow error analysis prompt.

## Quick start

1. **Restore & build**

   ```bash
   dotnet restore
   dotnet build
   ```

2. **Configure credentials**
   Edit `appsettings.json` (or set equivalent environment variables) with your cluster information:

   ```json
   {
     "KustoSettings": {
       "ClusterUri": "https://<cluster>.<region>.kusto.windows.net/",
       "DefaultDatabase": "YourDatabase",
       "AuthenticationMethod": "ManagedIdentity"
     },
     "ManagedIdentity": {
       "ClientId": "<optional-user-assigned-client-id>"
     },
     "ServicePrincipal": {
       "TenantId": "<tenant>",
       "ClientId": "<app-id>",
       "ClientSecret": "<secret>"
     },
     "McpServer": {
       "UrlPrefix": "http://127.0.0.1:8080/",
       "EnableCors": false
     }
   }
   ```

3. **Run the MCP server**

   ```bash
   dotnet run
   ```

   The process listens for HTTP requests (default `http://127.0.0.1:8080/`) and exposes a health probe at `/healthz`.

4. **Call the server**
   - **OpenAI Desktop / MCP**: configure an HTTP transport pointing to the server URL.
   - **cURL / custom tooling**:

     ```bash
     curl -s http://127.0.0.1:8080/ \
       -H 'Content-Type: application/json' \
       -d '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"1.0","capabilities":{},"clientInfo":{"name":"demo","version":"1.0"}}}'
     ```

   - **Python (`mcp` package)**:

     ```bash
     mcp client http --url http://127.0.0.1:8080/
     ```

## Configuration reference

Configuration is provided through `appsettings.json`, environment variables, or any `IConfiguration` provider supported by the .NET host.

- `KustoSettings.ClusterUri` — required cluster URI.
- `KustoSettings.DefaultDatabase` — fallback database when tool input omits one.
- `KustoSettings.AuthenticationMethod` — `Interactive`, `ManagedIdentity`, `ServicePrincipal`, `DeviceCode`, or `AzureCli`.
- `KustoSettings.EnableRetryLogic`, `MaxRetryAttempts`, `RetryDelaySeconds` — control retry behaviour.
- `ManagedIdentity.ClientId` — optional user-assigned identity.
- `ServicePrincipal.TenantId`, `ClientId`, `ClientSecret` — required for service principal auth.
- `McpServer.UrlPrefix` — HTTP listener prefix (must end with `/`), defaults to `http://127.0.0.1:8080/`.
- `McpServer.EnableCors` / `AllowedOrigins` — enable and customise permissive CORS headers for browser-based clients.
- `McpServer.HealthcheckPath` — path of the health probe (default `/healthz`).
- `IcmPlaywrightSettings.AuthStatePath` — Path to saved browser authentication state (default: auth_state.json).
- `IcmPlaywrightSettings.Headless` — Run browser in headless mode (default: true, set false for login).
- `IcmPlaywrightSettings.NavigationTimeoutMs` — Maximum time to wait for page navigation (default: 60000).
- `IcmPlaywrightSettings.WaitForSelectorTimeoutMs` — Maximum time to wait for page elements (default: 30000).

Logging defaults to `Information` level and can be overridden via the standard `Logging:LogLevel:Default` configuration key.

### Playwright Setup

To use the Playwright web scraping tools (`icm_playwright_login` and `icm_playwright_fetch`):

1. **Install Playwright browsers** (one-time):

   ```bash
   pwsh bin/Debug/net9.0/playwright.ps1 install chromium
   ```

2. **Perform interactive login** (one-time per auth session):
   Call the `icm_playwright_login` tool with your target URL. A browser opens for manual login.

3. **Use saved authentication**: Once `auth_state.json` exists, call `icm_playwright_fetch` to scrape pages automatically.

See [MCP_PLAYWRIGHT_TOOLS.md](MCP_PLAYWRIGHT_TOOLS.md) for complete documentation.

## Structured responses

Every tool returns a text summary plus a `structuredContent` payload shaped as:

```json
{
  "success": true,
  "rowCount": 42,
  "executionTimeMs": 128.7,
  "clientRequestId": "KustoAgent_...",
  "errorMessage": null,
  "data": [
    { "ColumnA": "value", "ColumnB": 123 }
  ]
}
```

Clients can use the structured payload for programmatic flows while displaying the text snippets for humans.

## Development & testing

- `dotnet build` validates compilation.
- Unit tests are not yet defined; consider adding integration tests that mock the Kusto REST endpoints for new contributions.
- Keep authentication secrets outside of source control; prefer environment variables when debugging locally.

## Migrating from the CLI version

The previous `System.CommandLine` CLI has been replaced by an HTTP-based MCP server. Any scripts invoking commands such as `dotnet run -- query "..."` must be updated to issue JSON-RPC HTTP requests. The `Services` layer remains compatible, so higher-level orchestration code can reuse those types if you need to build alternative front-ends.

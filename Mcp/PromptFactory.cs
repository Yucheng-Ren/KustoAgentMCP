using System.Text.Json.Nodes;

namespace KustoAgent.Mcp;

internal static class PromptFactory
{
    public static IReadOnlyCollection<McpPrompt> CreatePrompts()
    {
        return new List<McpPrompt>
        {
            CreatePowerFlowErrorAnalysisPrompt()
        };
    }

    private static McpPrompt CreatePowerFlowErrorAnalysisPrompt()
    {
        return new McpPrompt(
            name: "powerflow_error_analysis",
            description: "Multi-step workflow to analyze Power Flow errors: 1) Run daily error check to get failing actions and environments, 2) For each failure, query detailed error messages to identify root causes."
        );
    }

    public static McpPromptResult? GetPrompt(string name, JsonObject? arguments)
    {
        return name.ToLowerInvariant() switch
        {
            "powerflow_error_analysis" => GetPowerFlowErrorAnalysisPrompt(arguments),
            _ => null
        };
    }

    private static McpPromptResult GetPowerFlowErrorAnalysisPrompt(JsonObject? arguments)
    {
        var result = new McpPromptResult
        {
            Description = "Workflow to analyze Power Flow errors and identify root causes"
        };

        result.AddMessage("user", @"Please help me analyze Power Flow errors by following this multi-step workflow:

                ## Step 1: Run Daily Error Check
                First, call the `kusto_powerflow_daily_error` tool to get a list of Power Flow errors from the last 24 hours.

                This tool will return:
                - `actionName`: The name of the workflow action that failed
                - `Environments`: A list of environment IDs where the failure occurred

                ## Step 2: Analyze Each Failure
                For each unique combination of `actionName` and environment from the Step 1 results:

                1. Call the `kusto_workflow_errors_template` tool with:
                   - `actionName`: The action name from Step 1
                   - `environmentId`: Each environment ID from the Environments list in Step 1

                2. The tool will return error messages from the CRM trace logs

                ## Step 3: Identify Root Causes
                For each error message set returned in Step 2:

                1. Analyze the error messages to find customer errors
                2. If the error is due to license missing, authentication issues, menu item unaccessible, then it's a customer error
                3. Group errors by the same root cause and output the actionName and environmentId

                ## Example Output Format

                After completing all steps, provide a summary like:

                ```
                Power Flow Error Analysis Results
                ==================================

                Root cause: [Description of the root cause]
                Affected Action: [actionName]
                Affected Environments: [List of environmentIds]

                ---

                [Repeat for each unique failure]
                ```

                Please begin by executing Step 1.");

        return result;
    }
}

using KustoAgent.Models;
using Newtonsoft.Json;
using System.Text;

namespace KustoAgent.Services;

/// <summary>
/// Formats query results in different output formats
/// </summary>
public class OutputFormatter
{
    /// <summary>
    /// Formats query result based on the specified output format
    /// </summary>
    /// <param name="result">Query result to format</param>
    /// <param name="format">Desired output format</param>
    /// <returns>Formatted output string</returns>
    public static string FormatResult(QueryResult result, OutputFormat format)
    {
        if (!result.Success)
        {
            return FormatError(result, format);
        }

        return format switch
        {
            OutputFormat.Json => FormatAsJson(result),
            OutputFormat.Table => FormatAsTable(result),
            OutputFormat.Csv => FormatAsCsv(result),
            _ => throw new ArgumentException($"Unsupported output format: {format}")
        };
    }

    /// <summary>
    /// Formats result as JSON
    /// </summary>
    private static string FormatAsJson(QueryResult result)
    {
        var output = new
        {
            success = result.Success,
            clientRequestId = result.ClientRequestId,
            executionTime = result.ExecutionTime.TotalMilliseconds,
            rowCount = result.RowCount,
            data = result.Data
        };

        return JsonConvert.SerializeObject(output, Formatting.Indented);
    }

    /// <summary>
    /// Formats result as ASCII table
    /// </summary>
    private static string FormatAsTable(QueryResult result)
    {
        if (result.Data.Count == 0)
        {
            return "No data returned.";
        }

        var sb = new StringBuilder();
        var columns = result.Data[0].Keys.ToList();

        // Calculate column widths
        var columnWidths = new Dictionary<string, int>();
        foreach (var column in columns)
        {
            var maxWidth = Math.Max(column.Length,
                result.Data.Max(row => (row[column]?.ToString() ?? "").Length));
            columnWidths[column] = Math.Min(maxWidth, 50); // Cap at 50 characters
        }

        // Create header
        var headerLine = "| " + string.Join(" | ", columns.Select(col => col.PadRight(columnWidths[col]))) + " |";
        var separatorLine = "|" + string.Join("|", columns.Select(col => new string('-', columnWidths[col] + 2))) + "|";

        sb.AppendLine(headerLine);
        sb.AppendLine(separatorLine);

        // Add data rows
        foreach (var row in result.Data)
        {
            var values = columns.Select(col =>
            {
                var value = row[col]?.ToString() ?? "";
                return value.Length > columnWidths[col]
                    ? value.Substring(0, columnWidths[col] - 3) + "..."
                    : value.PadRight(columnWidths[col]);
            });

            sb.AppendLine("| " + string.Join(" | ", values) + " |");
        }

        // Add footer with execution info
        sb.AppendLine();
        sb.AppendLine($"Rows: {result.RowCount}, Execution Time: {result.ExecutionTime.TotalMilliseconds:F0}ms, Request ID: {result.ClientRequestId}");

        return sb.ToString();
    }

    /// <summary>
    /// Formats result as CSV
    /// </summary>
    private static string FormatAsCsv(QueryResult result)
    {
        if (result.Data.Count == 0)
        {
            return "";
        }

        var sb = new StringBuilder();
        var columns = result.Data[0].Keys.ToList();

        // Add header
        sb.AppendLine(string.Join(",", columns.Select(EscapeCsvValue)));

        // Add data rows
        foreach (var row in result.Data)
        {
            var values = columns.Select(col => EscapeCsvValue(row[col]?.ToString() ?? ""));
            sb.AppendLine(string.Join(",", values));
        }

        return sb.ToString();
    }

    /// <summary>
    /// Formats error result
    /// </summary>
    private static string FormatError(QueryResult result, OutputFormat format)
    {
        return format switch
        {
            OutputFormat.Json => JsonConvert.SerializeObject(new
            {
                success = result.Success,
                error = result.ErrorMessage,
                clientRequestId = result.ClientRequestId,
                executionTime = result.ExecutionTime.TotalMilliseconds
            }, Formatting.Indented),

            OutputFormat.Table => $"ERROR: {result.ErrorMessage}\nRequest ID: {result.ClientRequestId}\nExecution Time: {result.ExecutionTime.TotalMilliseconds:F0}ms",

            OutputFormat.Csv => $"Error,{EscapeCsvValue(result.ErrorMessage ?? "")}",

            _ => $"ERROR: {result.ErrorMessage}"
        };
    }

    /// <summary>
    /// Escapes CSV values
    /// </summary>
    private static string EscapeCsvValue(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "";
        }

        // If value contains comma, newline, or quote, wrap in quotes and escape quotes
        if (value.Contains(',') || value.Contains('\n') || value.Contains('\r') || value.Contains('"'))
        {
            return $"\"{value.Replace("\"", "\"\"")}\"";
        }

        return value;
    }

    /// <summary>
    /// Creates a summary of the query result
    /// </summary>
    public static string CreateSummary(QueryResult result)
    {
        if (!result.Success)
        {
            return $"Query failed: {result.ErrorMessage} (Request ID: {result.ClientRequestId})";
        }

        return $"Query succeeded: {result.RowCount} rows returned in {result.ExecutionTime.TotalMilliseconds:F0}ms (Request ID: {result.ClientRequestId})";
    }
}
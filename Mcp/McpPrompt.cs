using System.Text.Json.Nodes;

namespace KustoAgent.Mcp;

/// <summary>
/// Represents an MCP prompt template.
/// </summary>
public class McpPrompt
{
    public McpPrompt(
        string name,
        string? description,
        List<McpPromptArgument>? arguments = null)
    {
        Name = name;
        Description = description;
        Arguments = arguments ?? new List<McpPromptArgument>();
    }

    public string Name { get; }

    public string? Description { get; }

    public List<McpPromptArgument> Arguments { get; }

    /// <summary>
    /// Creates a JSON representation compatible with MCP Prompt definition schema.
    /// </summary>
    public JsonObject ToJson()
    {
        var prompt = new JsonObject
        {
            ["name"] = Name
        };

        if (!string.IsNullOrWhiteSpace(Description))
        {
            prompt["description"] = Description;
        }

        if (Arguments.Count > 0)
        {
            var argsArray = new JsonArray();
            foreach (var arg in Arguments)
            {
                argsArray.Add(arg.ToJson());
            }
            prompt["arguments"] = argsArray;
        }

        return prompt;
    }
}

/// <summary>
/// Represents an argument for an MCP prompt.
/// </summary>
public class McpPromptArgument
{
    public McpPromptArgument(
        string name,
        string? description,
        bool required = false)
    {
        Name = name;
        Description = description;
        Required = required;
    }

    public string Name { get; }

    public string? Description { get; }

    public bool Required { get; }

    public JsonObject ToJson()
    {
        var arg = new JsonObject
        {
            ["name"] = Name,
            ["required"] = Required
        };

        if (!string.IsNullOrWhiteSpace(Description))
        {
            arg["description"] = Description;
        }

        return arg;
    }
}

/// <summary>
/// Result of getting a prompt, containing the messages to send to the LLM.
/// </summary>
public class McpPromptResult
{
    public List<McpPromptMessage> Messages { get; } = new();

    public string? Description { get; set; }

    public void AddMessage(string role, string content)
    {
        Messages.Add(new McpPromptMessage(role, content));
    }

    public JsonObject ToJson()
    {
        var messagesArray = new JsonArray();
        foreach (var msg in Messages)
        {
            messagesArray.Add(msg.ToJson());
        }

        var result = new JsonObject
        {
            ["messages"] = messagesArray
        };

        if (!string.IsNullOrWhiteSpace(Description))
        {
            result["description"] = Description;
        }

        return result;
    }
}

/// <summary>
/// Represents a message in a prompt result.
/// </summary>
public class McpPromptMessage
{
    public McpPromptMessage(string role, string content)
    {
        Role = role;
        Content = new McpPromptContent("text", content);
    }

    public string Role { get; }

    public McpPromptContent Content { get; }

    public JsonObject ToJson()
    {
        return new JsonObject
        {
            ["role"] = Role,
            ["content"] = Content.ToJson()
        };
    }
}

/// <summary>
/// Represents the content of a prompt message.
/// </summary>
public class McpPromptContent
{
    public McpPromptContent(string type, string text)
    {
        Type = type;
        Text = text;
    }

    public string Type { get; }

    public string Text { get; }

    public JsonObject ToJson()
    {
        return new JsonObject
        {
            ["type"] = Type,
            ["text"] = Text
        };
    }
}

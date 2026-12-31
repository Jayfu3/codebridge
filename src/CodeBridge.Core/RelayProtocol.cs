using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CodeBridge.Core;

public enum RelayDecisionKind
{
    Unauthorized,
    NoCode,
    Code,
}

public sealed record RelayDecision(RelayDecisionKind Kind, string? Code, string? Sender, int TextLength);

/// <summary>
/// Validates a message that arrived through a cloud relay. The iPhone shortcut
/// posts JSON with the same "text" and "token" fields it uses for direct LAN
/// delivery. The relay is public infrastructure, so the token is checked here
/// on the PC and never trusted from the relay itself.
/// </summary>
public static class RelayProtocol
{
    public static RelayDecision Evaluate(string? rawMessage, string expectedToken)
    {
        if (string.IsNullOrWhiteSpace(rawMessage) || string.IsNullOrWhiteSpace(expectedToken))
        {
            return new RelayDecision(RelayDecisionKind.Unauthorized, null, null, 0);
        }

        try
        {
            using var document = JsonDocument.Parse(rawMessage, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 12,
            });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new RelayDecision(RelayDecisionKind.Unauthorized, null, null, 0);
            }

            var token = GetString(root, "token") ?? GetString(root, "Token");
            var supplied = token is null ? string.Empty : RemoveWhitespace(token);
            var expectedBytes = Encoding.UTF8.GetBytes(RemoveWhitespace(expectedToken));
            var suppliedBytes = Encoding.UTF8.GetBytes(supplied);
            var authorized = suppliedBytes.Length == expectedBytes.Length &&
                             CryptographicOperations.FixedTimeEquals(suppliedBytes, expectedBytes);
            if (!authorized)
            {
                return new RelayDecision(RelayDecisionKind.Unauthorized, null, null, 0);
            }

            var text = GetMessageText(root) ?? string.Empty;
            var sender = SanitizeSender(GetString(root, "sender") ?? GetString(root, "from"));
            if (string.IsNullOrWhiteSpace(text))
            {
                return new RelayDecision(RelayDecisionKind.NoCode, null, sender, 0);
            }

            var code = CodeParser.Extract(text);
            return code is null
                ? new RelayDecision(RelayDecisionKind.NoCode, null, sender, text.Length)
                : new RelayDecision(RelayDecisionKind.Code, code, sender, text.Length);
        }
        catch (JsonException)
        {
            return new RelayDecision(RelayDecisionKind.Unauthorized, null, null, 0);
        }
    }

    private static string? GetMessageText(JsonElement root)
    {
        foreach (var name in new[] { "text", "message", "content", "body" })
        {
            if (!TryGetProperty(root, name, out var value))
            {
                continue;
            }

            var text = ReadText(value);
            if (!string.IsNullOrEmpty(text))
            {
                return text;
            }
        }

        return null;
    }

    private static string? ReadText(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                return value.GetString();
            case JsonValueKind.Object:
                foreach (var name in new[] { "content", "text", "message", "body" })
                {
                    if (TryGetProperty(value, name, out var nested))
                    {
                        var text = ReadText(nested);
                        if (!string.IsNullOrEmpty(text))
                        {
                            return text;
                        }
                    }
                }

                return null;
            case JsonValueKind.Array:
                var parts = new List<string>();
                foreach (var item in value.EnumerateArray())
                {
                    var text = ReadText(item);
                    if (!string.IsNullOrEmpty(text))
                    {
                        parts.Add(text);
                    }
                }

                return parts.Count == 0 ? null : string.Join("\n", parts);
            default:
                return null;
        }
    }

    private static string? GetString(JsonElement root, string name)
    {
        if (!TryGetProperty(root, name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
    }

    private static bool TryGetProperty(JsonElement root, string name, out JsonElement value)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string RemoveWhitespace(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (!char.IsWhiteSpace(ch))
            {
                builder.Append(ch);
            }
        }

        return builder.ToString();
    }

    private static string? SanitizeSender(string? sender)
    {
        if (string.IsNullOrWhiteSpace(sender))
        {
            return null;
        }

        var builder = new StringBuilder(Math.Min(sender.Length, 40));
        foreach (var ch in sender.Trim())
        {
            if (builder.Length >= 40)
            {
                break;
            }

            if (!char.IsControl(ch) && ch is not '\u202A' and not '\u202B' and not '\u202C' and not '\u202D' and not '\u202E')
            {
                builder.Append(ch);
            }
        }

        var result = builder.ToString().Trim();
        return result.Length == 0 ? null : result;
    }
}

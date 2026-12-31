using System.Text;

namespace CodeBridge.Core;

/// <summary>
/// Parses the accessible name that Windows Phone Link exposes for a
/// conversation row in its "短信" tab. Example:
/// "与 +10000000001 的对话。未读消息。消息预览。【示例应用】你的验证码是 123456…".
/// The preview is what Phone Link has already synced; no extra phone API is used.
/// </summary>
public static class PhoneLinkPreviewParser
{
    private const string SenderPrefix = "与 ";
    private const string SenderSuffix = " 的对话";
    private const string PreviewMarker = "预览。";

    public static bool TryParseConversation(string? itemName, out string sender, out string preview)
    {
        sender = string.Empty;
        preview = string.Empty;
        if (string.IsNullOrWhiteSpace(itemName))
        {
            return false;
        }

        var text = Normalize(itemName);
        if (!text.StartsWith(SenderPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var senderSuffixIndex = text.IndexOf(SenderSuffix, SenderPrefix.Length, StringComparison.Ordinal);
        if (senderSuffixIndex <= SenderPrefix.Length)
        {
            return false;
        }

        var parsedSender = text[SenderPrefix.Length..senderSuffixIndex].Trim();
        if (parsedSender.Length == 0)
        {
            return false;
        }

        var markerIndex = text.IndexOf(PreviewMarker, senderSuffixIndex + SenderSuffix.Length, StringComparison.Ordinal);
        if (markerIndex < 0)
        {
            return false;
        }

        var parsedPreview = text[(markerIndex + PreviewMarker.Length)..].Trim();
        if (parsedPreview.Length == 0)
        {
            return false;
        }

        sender = parsedSender;
        preview = parsedPreview;
        return true;
    }

    private static string Normalize(string input)
    {
        var builder = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            if (ch is '\r' or '\n' or '\t')
            {
                builder.Append(' ');
                continue;
            }

            if (char.IsControl(ch) ||
                ch is '\u200B' or '\u200C' or '\u200D' or '\u200E' or '\u200F' or '\uFEFF' ||
                ch is >= '\u202A' and <= '\u202E')
            {
                continue;
            }

            builder.Append(ch);
        }

        return builder.ToString().Trim();
    }
}

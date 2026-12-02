using System.Globalization;
using System.Text;
using ChatServe.Api.WhatsApp;

namespace ChatServe.Api.Messaging;

internal static class CustomerFacingText
{
    public static string WithoutEmoji(string text)
    {
        var result = new StringBuilder(text.Length);
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            var element = elements.GetTextElement();
            if (!IsEmoji(element)) result.Append(element);
            else if (element.Contains('\u20E3') && element[0] is >= '0' and <= '9' or '#' or '*') result.Append(element[0]);
        }
        if (result.Length == text.Length) return text;
        return string.Join('\n', result.ToString().Split('\n').Select(line => line.Trim())).Trim();
    }

    public static InteractiveMessage? WithoutEmoji(InteractiveMessage? message)
    {
        if (message is null) return null;
        var options = message.Options.Select(option => option with
        {
            Title = WithoutEmoji(option.Title),
            Description = CleanOptional(option.Description),
        }).Where(option => !string.IsNullOrWhiteSpace(option.Title)).ToArray();
        return options.Length == 0 ? null : message with
        {
            Options = options,
            Header = CleanOptional(message.Header),
            Footer = CleanOptional(message.Footer),
            ListButton = message.IsList ? CleanOptional(message.ListButton) ?? "See options" : null,
        };
    }

    private static string? CleanOptional(string? text)
    {
        var clean = text is null ? null : WithoutEmoji(text);
        return string.IsNullOrWhiteSpace(clean) ? null : clean;
    }

    private static bool IsEmoji(string element)
    {
        foreach (var rune in element.EnumerateRunes())
            if (rune.Value is >= 0x1F000 and <= 0x1FAFF or >= 0x2600 and <= 0x27BF
                or >= 0x231A and <= 0x231B or >= 0x23E9 and <= 0x23FA or >= 0x25FD and <= 0x25FE
                or 0x20E3 or 0xFE0F or 0x2B50 or 0x2B55 or 0x2B1B or 0x2B1C)
                return true;
        return false;
    }
}

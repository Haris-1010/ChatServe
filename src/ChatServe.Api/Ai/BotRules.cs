using System.Text.RegularExpressions;

namespace ChatServe.Api.Ai;

/// <summary>
/// The owner's own rules for the bot, written in the dashboard (no code change per client).
/// Corrections from "Test the bot" / Chats ("it should have said ...") are added here as rules.
/// </summary>
public static partial class BotRules
{
    /// <summary>Rules go into every (cached) prompt, so keep them reasonably short.</summary>
    public const int MaxLength = 6000;

    public static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var lines = text.Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd());
        var cleaned = ManyBlankLines().Replace(string.Join("\n", lines), "\n\n").Trim();
        return cleaned.Length == 0 ? null : cleaned;
    }

    /// <summary>A correction as one rule line, e.g. <c>- When a customer says "menu", reply like: "..."</c>. Null without a better reply.</summary>
    public static string? Correction(string? customerMessage, string? botReply, string? betterReply)
    {
        var better = OneLine(betterReply, 600);
        if (better is null) return null;
        var asked = OneLine(customerMessage, 200);
        var wrong = OneLine(botReply, 200);
        var rule = asked is null
            ? $"- Reply like this: \"{better}\""
            : $"- When a customer says something like \"{asked}\", reply like: \"{better}\"";
        if (wrong is not null)
            rule += $" (not: \"{wrong}\")";
        return rule;
    }

    private static string? OneLine(string? s, int max)
    {
        s = RemoveChoiceNotes(s);
        if (s is null) return null;
        var one = Spaces().Replace(s.Replace('"', '\''), " ").Trim();
        return one.Length <= max ? one : one[..max].TrimEnd() + "…";
    }

    // Saved options help interpret numbered replies. Only the sender renders options for customers.
    internal static string? RemoveChoiceNotes(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var cleaned = ChoiceNote().Replace(text, "");
        return cleaned == text ? text : Clean(cleaned);
    }

    internal static string FormatReplyForDisplay(string text) => ChoiceNote().Replace(text, match =>
        string.Join('\n', match.Groups[1].Value.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select((choice, index) => $"{index + 1}. {choice}")));

    [GeneratedRegex(@"\[Choices shown\s*:([^\]]*)\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ChoiceNote();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex ManyBlankLines();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

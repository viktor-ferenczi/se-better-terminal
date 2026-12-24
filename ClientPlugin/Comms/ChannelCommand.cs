using System;
using System.Collections.Generic;
using System.Linq;

namespace ClientPlugin.Comms;

// The game's /g, /f and /w. The stock chat runs them through its command
// system, which switches the stock channel. Quick Chat has its own tabs, so it
// reads them itself. Sent as plain text, "/f secret" would go to everyone.
internal static class ChannelCommand
{
    private static readonly char[] Separators = { ' ', '\r', '\n' };

    // Rest is the message, for /w with the player's name in front of it.
    internal static bool TryParse(string text, out SideChatAudience audience, out string rest)
    {
        var parts = (text ?? "").Split(Separators, 2, StringSplitOptions.RemoveEmptyEntries);
        rest = parts.Length > 1 ? parts[1].Trim() : "";
        audience = parts.FirstOrDefault() switch
        {
            "/g" => SideChatAudience.Global,
            "/f" => SideChatAudience.Faction,
            "/w" => SideChatAudience.Direct,
            _ => SideChatAudience.Nearby, // No command selects it.
        };
        return audience != SideChatAudience.Nearby;
    }

    // Splits what follows /w into the player and the message. A name can hold
    // spaces, quoted or not: the longest one that fits is meant. As in the
    // game, the case has to match. Null when no name fits.
    internal static string MatchName(string rest, IEnumerable<string> names, out string message)
    {
        message = "";
        if (rest.StartsWith("\"") && rest.IndexOf('"', 1) is var end && end > 0)
        {
            var quoted = rest.Substring(1, end - 1);
            message = rest.Substring(end + 1).Trim();
            return names.FirstOrDefault(name => name == quoted);
        }

        var match = names
            .Where(name =>
                !string.IsNullOrEmpty(name)
                && rest.StartsWith(name, StringComparison.Ordinal)
                && (rest.Length == name.Length || char.IsWhiteSpace(rest[name.Length]))
            )
            .OrderByDescending(name => name.Length)
            .FirstOrDefault();
        if (match != null)
            message = rest.Substring(match.Length).Trim();
        return match;
    }
}

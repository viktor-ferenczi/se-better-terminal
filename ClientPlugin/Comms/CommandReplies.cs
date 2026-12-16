using System;
using System.Collections.Generic;
using System.Linq;

namespace ClientPlugin.Comms;

// Server and mod replies to a chat command carry no link to the command.
// Pair them by time: a system message that arrives shortly after the player
// sent a command answers the latest one.
internal sealed class CommandReplies
{
    internal static readonly TimeSpan Window = TimeSpan.FromSeconds(10);

    // How far apart the server's copy of a command and the local one may be.
    private static readonly TimeSpan EchoWindow = TimeSpan.FromSeconds(30);
    private const int Limit = 50;
    private readonly List<ChatEntry> commands = new();
    private readonly Dictionary<ChatEntry, ChatEntry> commandOf = new();

    internal IReadOnlyList<ChatEntry> Commands => commands;

    // Server (!) and game or mod (/) commands. The game's /g, /f and /w send chat instead.
    internal static bool IsCommand(string text)
    {
        var first = text
            ?.Split(new[] { ' ', '\r', '\n' }, 2, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault();
        return first is { Length: > 1 }
            && (first[0] == '!' || first[0] == '/')
            && first is not ("/g" or "/f" or "/w");
    }

    // The stock chat box is single-line, so mods never expect a line break in
    // a command. Build Info's /bi parser hangs on one (DIS-0172). Commands go
    // out on one line without surrounding spaces; other text keeps its lines.
    internal static string ForSending(string text) =>
        IsCommand(text)
            ? string.Join(
                ' ',
                text.Split(
                    new[] { '\r', '\n' },
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                )
            )
            : text;

    internal void Remember(ChatEntry command)
    {
        commands.Add(command);
        if (commands.Count <= Limit)
            return;
        var oldest = commands[0];
        commands.RemoveAt(0);
        foreach (var reply in commandOf.Where(pair => pair.Value == oldest).ToList())
            commandOf.Remove(reply.Key);
    }

    internal bool TryPair(ChatEntry reply)
    {
        for (var index = commands.Count - 1; index >= 0; index--)
        {
            var age = reply.Timestamp - commands[index].Timestamp;
            if (age < TimeSpan.Zero)
                continue;
            if (age > Window)
                return false;
            commandOf[reply] = commands[index];
            return true;
        }
        return false;
    }

    internal ChatEntry CommandOf(ChatEntry reply) =>
        commandOf.TryGetValue(reply, out var command) ? command : null;

    // The game shows a command on the HUD before it runs it. That copy is not a reply.
    internal bool IsLocalEcho(string text, DateTime when) =>
        commands.Any(command =>
            command.Text == text && (when - command.Timestamp).Duration() < TimeSpan.FromSeconds(2)
        );

    // A copy of the command that came back from the server.
    internal static bool IsEcho(ChatEntry command, ChatEntry entry) =>
        !entry.IsLocal
        && entry.Sender == command.Sender
        && entry.Channel == command.Channel
        && entry.Target == command.Target
        && entry.Text == command.Text
        && entry.Timestamp - command.Timestamp > -TimeSpan.FromSeconds(2)
        && entry.Timestamp - command.Timestamp < EchoWindow;

    // Moves each paired reply right below its command. When the server sent the
    // command back, its copy takes the place of the local one.
    internal IEnumerable<ChatEntry> Arrange(IReadOnlyList<ChatEntry> ordered)
    {
        var present = new HashSet<ChatEntry>(ordered);
        var rows = new Dictionary<ChatEntry, ChatEntry>();
        var hidden = new HashSet<ChatEntry>();
        foreach (var command in commands)
        {
            var echo = ordered.FirstOrDefault(entry => IsEcho(command, entry));
            if (echo != null)
            {
                hidden.Add(command);
                rows[echo] = command;
            }
            else if (present.Contains(command))
                rows[command] = command;
        }
        var placed = new HashSet<ChatEntry>(rows.Values);
        var replies = ordered
            .Where(entry => CommandOf(entry) is { } command && placed.Contains(command))
            .ToLookup(CommandOf);
        foreach (var entry in ordered)
        {
            if (hidden.Contains(entry) || CommandOf(entry) is { } owner && placed.Contains(owner))
                continue;
            yield return entry;
            if (rows.TryGetValue(entry, out var command))
                foreach (var reply in replies[command])
                    yield return reply;
        }
    }

    internal void Clear()
    {
        commands.Clear();
        commandOf.Clear();
    }
}

// Comms and Side Chat share the last 20 inputs, including lines handled by mods.
internal sealed class ChatInputHistory
{
    internal const int Limit = 20;
    private readonly List<string> sent = new();
    private int shown = -1;
    private string unsent = "";

    internal void Push(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;
        sent.Add(text);
        if (sent.Count > Limit)
            sent.RemoveAt(0);
        shown = -1;
    }

    // The previous message, or null at the oldest.
    internal string Older(string current)
    {
        if (sent.Count == 0 || shown == 0)
            return null;
        if (shown < 0)
        {
            unsent = current;
            shown = sent.Count;
        }
        return sent[--shown];
    }

    // The next message, then the text that was being written; null when not browsing.
    internal string Newer()
    {
        if (shown < 0)
            return null;
        if (++shown < sent.Count)
            return sent[shown];
        shown = -1;
        return unsent;
    }

    // Typing into a recalled message makes it a new draft.
    internal void Edited() => shown = -1;
}

// The stock HUD chat fades out once it has been idle for its fade-out time.
internal static class HudFade
{
    internal static float Next(float alpha, int idleMilliseconds, float fadeOutMilliseconds) =>
        idleMilliseconds > fadeOutMilliseconds ? Math.Max(0f, alpha - 0.01f) : 1f;
}

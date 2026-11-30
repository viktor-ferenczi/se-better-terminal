using System.Collections.Generic;

namespace ClientPlugin.Comms;

internal enum SideChatAudience
{
    Faction,
    Global,
    Nearby,
    Direct,
}

internal sealed class SideChatSession
{
    private readonly Dictionary<long, string> peers = new();
    private readonly List<long> recents = new();
    private readonly Dictionary<(SideChatAudience, long), string> drafts = new();

    // ChatState owns unread status. Keep peer names and recency here so a
    // new whisper can restore a visited peer without losing their draft.
    internal IEnumerable<long> Recents => recents;
    internal (SideChatAudience Audience, long Target) Selection { get; private set; } =
        (SideChatAudience.Global, 0);
    internal (SideChatAudience Audience, long Target) PublicSelection { get; private set; } =
        (SideChatAudience.Global, 0);

    internal void Select(SideChatAudience audience, long target)
    {
        Selection = (audience, target);
        if (audience != SideChatAudience.Direct)
            PublicSelection = Selection;
    }

    internal string Name(long target)
    {
        if (!peers.TryGetValue(target, out var name))
            return "Player";
        foreach (var peer in peers)
            if (
                peer.Key != target
                && string.Equals(peer.Value, name, System.StringComparison.OrdinalIgnoreCase)
            )
                return $"{name} ({target})";
        return name;
    }

    internal void Arrived(long sender, string name)
    {
        peers[sender] = name;
        recents.Remove(sender);
        recents.Insert(0, sender);
    }

    internal string Draft((SideChatAudience, long) key) =>
        drafts.TryGetValue(key, out var draft) ? draft : "";

    internal void SaveDraft((SideChatAudience, long) key, string draft)
    {
        if (draft.Length == 0)
            drafts.Remove(key);
        else
            drafts[key] = draft;
    }
}

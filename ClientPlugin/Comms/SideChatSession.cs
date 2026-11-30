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
    private const int SlotCount = 2;
    private readonly List<long> slots = new(SlotCount);
    private readonly Dictionary<long, string> peers = new();
    private readonly List<long> recents = new();
    private readonly Dictionary<(SideChatAudience, long), string> drafts = new();

    internal IReadOnlyList<long> Slots => slots;
    internal IEnumerable<long> Recents => recents;
    internal (SideChatAudience Audience, long Target) Selection { get; set; } =
        (SideChatAudience.Global, 0);
    internal int Revision { get; private set; }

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
        if (!slots.Contains(sender) && slots.Count < SlotCount)
            slots.Add(sender);
        Revision++;
    }

    internal void Open(long target)
    {
        if (slots.Contains(target))
            return;
        if (slots.Count == SlotCount)
            slots.RemoveAt(0);
        slots.Add(target);
        Revision++;
    }

    internal void Dismiss(long target)
    {
        if (slots.Remove(target))
            Revision++;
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

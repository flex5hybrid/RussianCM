using System.Linq;

namespace Content.Client.CMU14.Lobby;

/// <summary>Local history for a single visit to the lobby. Never stores chat text or network payloads.</summary>
internal sealed class CmuLobbyJournal
{
    public const int Capacity = 64;

    internal sealed record Entry(string Time, string Source, string Text, string Target, int? Ballot)
    {
        public bool Unread { get; set; }
    }

    private readonly List<Entry> _items = [];
    public IReadOnlyList<Entry> Items => _items;
    public int Unread => _items.Count(e => e.Unread);

    public Entry Record(string source, string text, string target, bool notify, int? ballot = null)
    {
        var entry = new Entry(DateTime.Now.ToString("HH:mm:ss"), source, text, target, ballot) { Unread = notify };
        _items.Insert(0, entry);
        if (_items.Count > Capacity)
            _items.RemoveAt(_items.Count - 1);
        return entry;
    }

    public void Read(string? target = null)
    {
        foreach (var item in _items)
        {
            if (target == null || target == item.Target)
                item.Unread = false;
        }
    }

    public void Reset() => _items.Clear();
}

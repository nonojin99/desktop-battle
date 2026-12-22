namespace DesktopCompanion.Core.Presenter;

public sealed record CachedBriefing(
    string Title,
    string Body,
    bool IsOfflineFallback,
    DateTimeOffset CreatedUtc);

/// <summary>
/// Bounded LRU cache for slide/app briefings so navigating slides back and forth
/// responds in 0 ms without repeating LLM requests.
/// </summary>
public sealed class SlideBriefingCache
{
    public const int DefaultCapacity = 30;

    private readonly int _capacity;
    private readonly Dictionary<string, LinkedListNode<CacheEntry>> _map;
    private readonly LinkedList<CacheEntry> _order = new();

    private readonly record struct CacheEntry(string Key, CachedBriefing Value);

    public int Capacity => _capacity;

    public int Count => _map.Count;

    public SlideBriefingCache(int capacity = DefaultCapacity)
    {
        _capacity = Math.Max(1, capacity);
        _map = new Dictionary<string, LinkedListNode<CacheEntry>>(_capacity, StringComparer.Ordinal);
    }

    public bool TryGet(string key, out CachedBriefing value)
    {
        if (string.IsNullOrEmpty(key) || !_map.TryGetValue(key, out LinkedListNode<CacheEntry>? node))
        {
            value = null!;
            return false;
        }

        _order.Remove(node);
        _order.AddFirst(node);
        value = node.Value.Value;
        return true;
    }

    public void Set(string key, CachedBriefing value)
    {
        if (string.IsNullOrEmpty(key) || value is null)
        {
            return;
        }

        if (_map.TryGetValue(key, out LinkedListNode<CacheEntry>? existing))
        {
            existing.Value = new CacheEntry(key, value);
            _order.Remove(existing);
            _order.AddFirst(existing);
            return;
        }

        if (_map.Count >= _capacity && _order.Last is not null)
        {
            LinkedListNode<CacheEntry> evicted = _order.Last;
            _order.RemoveLast();
            _map.Remove(evicted.Value.Key);
        }

        var node = new LinkedListNode<CacheEntry>(new CacheEntry(key, value));
        _order.AddFirst(node);
        _map[key] = node;
    }

    public void Clear()
    {
        _map.Clear();
        _order.Clear();
    }
}

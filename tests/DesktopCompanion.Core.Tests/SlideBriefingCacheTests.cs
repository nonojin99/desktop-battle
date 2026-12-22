using DesktopCompanion.Core.Presenter;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class SlideBriefingCacheTests
{
    [Fact]
    public void SetAndGet_EvictsLeastRecentlyUsedWhenOverCapacity()
    {
        var cache = new SlideBriefingCache(capacity: 2);
        var now = DateTimeOffset.UtcNow;

        cache.Set("a", new CachedBriefing("A", "Body A", false, now));
        cache.Set("b", new CachedBriefing("B", "Body B", false, now));
        Assert.True(cache.TryGet("a", out _)); // refreshes "a", making "b" LRU

        cache.Set("c", new CachedBriefing("C", "Body C", false, now));

        Assert.Equal(2, cache.Count);
        Assert.True(cache.TryGet("a", out CachedBriefing a));
        Assert.Equal("A", a.Title);
        Assert.False(cache.TryGet("b", out _));
        Assert.True(cache.TryGet("c", out CachedBriefing c));
        Assert.Equal("C", c.Title);
    }

    [Fact]
    public void Clear_RemovesAllEntries()
    {
        var cache = new SlideBriefingCache(5);
        cache.Set("x", new CachedBriefing("X", "Body X", true, DateTimeOffset.UtcNow));
        cache.Clear();
        Assert.Equal(0, cache.Count);
        Assert.False(cache.TryGet("x", out _));
    }
}

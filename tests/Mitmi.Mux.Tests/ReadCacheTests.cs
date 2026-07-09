using Mitmi.Mux.Modbus;
using Mitmi.Mux.Runtime;

namespace Mitmi.Mux.Tests;

public sealed class ReadCacheTests
{
    [Fact]
    public void Entry_expires_at_ttl()
    {
        ManualTimeProvider time = new();
        ReadCache cache = new(TimeSpan.FromMilliseconds(500), time);
        ReadCacheKey key = new(1, 3, 0, 1);
        cache.Set(key, [3, 2, 0, 42]);

        time.Advance(TimeSpan.FromMilliseconds(499));
        Assert.True(cache.TryGet(key, out _));

        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.False(cache.TryGet(key, out _));
    }

    [Fact]
    public void Clear_removes_all_entries()
    {
        ReadCache cache = new(TimeSpan.FromSeconds(1));
        ReadCacheKey key = new(1, 3, 0, 1);
        cache.Set(key, [3, 2, 0, 42]);

        cache.Clear();

        Assert.False(cache.TryGet(key, out _));
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            return _timestamp;
        }

        public void Advance(TimeSpan duration)
        {
            _timestamp += duration.Ticks;
        }
    }
}


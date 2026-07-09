using Mitmi.Mux.Modbus;

namespace Mitmi.Mux.Runtime;

internal sealed class ReadCache(TimeSpan ttl, TimeProvider? timeProvider = null)
{
    private readonly Dictionary<ReadCacheKey, Entry> _entries = [];
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public bool TryGet(ReadCacheKey key, out ReadOnlyMemory<byte> pdu)
    {
        if (!_entries.TryGetValue(key, out Entry? entry))
        {
            pdu = default;
            return false;
        }

        if (_timeProvider.GetElapsedTime(entry.Timestamp) >= ttl)
        {
            _entries.Remove(key);
            pdu = default;
            return false;
        }

        pdu = entry.Pdu;
        return true;
    }

    public void Set(ReadCacheKey key, ReadOnlySpan<byte> pdu)
    {
        _entries[key] = new Entry(_timeProvider.GetTimestamp(), pdu.ToArray());
    }

    public void Clear()
    {
        _entries.Clear();
    }

    private sealed record Entry(long Timestamp, byte[] Pdu);
}

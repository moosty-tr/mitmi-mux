using Mitmi.Mux.Modbus;

namespace Mitmi.Mux.Tests;

public sealed class ModbusFunctionsTests
{
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(5, false)]
    [InlineData(6, false)]
    [InlineData(15, false)]
    [InlineData(16, false)]
    [InlineData(43, false)]
    public void IsCacheableRead_recognizes_only_fc1_through_fc4(byte functionCode, bool expected)
    {
        Assert.Equal(expected, ModbusFunctions.IsCacheableRead(functionCode));
    }

    [Fact]
    public void TryCreateReadCacheKey_includes_request_semantics()
    {
        ModbusTcpAdu request = new(99, 7, [3, 0x12, 0x34, 0, 10]);

        bool result = ModbusFunctions.TryCreateReadCacheKey(request, out ReadCacheKey key);

        Assert.True(result);
        Assert.Equal(new ReadCacheKey(7, 3, 0x1234, 10), key);
    }

    [Fact]
    public void TryCreateReadCacheKey_rejects_nonstandard_read_shape()
    {
        ModbusTcpAdu request = new(99, 7, [3, 0, 0]);

        Assert.False(ModbusFunctions.TryCreateReadCacheKey(request, out _));
    }
}


using Mitmi.Mux.Modbus;

namespace Mitmi.Mux.Tests;

public sealed class ModbusResponseValidationTests
{
    [Theory]
    [InlineData(1, 9, 2)]
    [InlineData(2, 16, 2)]
    [InlineData(3, 2, 4)]
    [InlineData(4, 1, 2)]
    public void Valid_read_response_can_be_cached(
        byte functionCode,
        ushort quantity,
        byte byteCount)
    {
        ModbusTcpAdu request = new(
            1,
            1,
            [functionCode, 0, 0, (byte)(quantity >> 8), (byte)quantity]);
        byte[] responsePdu = new byte[byteCount + 2];
        responsePdu[0] = functionCode;
        responsePdu[1] = byteCount;
        ModbusTcpAdu response = new(1, 1, responsePdu);

        Assert.True(ModbusFunctions.IsValidReadResponseForCache(request, response));
    }

    [Fact]
    public void Exception_response_is_not_cacheable()
    {
        ModbusTcpAdu request = new(1, 1, [3, 0, 0, 0, 1]);
        ModbusTcpAdu response = new(1, 1, [0x83, 2]);

        Assert.False(ModbusFunctions.IsValidReadResponseForCache(request, response));
    }

    [Fact]
    public void Response_with_incorrect_byte_count_is_not_cacheable()
    {
        ModbusTcpAdu request = new(1, 1, [3, 0, 0, 0, 2]);
        ModbusTcpAdu response = new(1, 1, [3, 2, 0, 42]);

        Assert.False(ModbusFunctions.IsValidReadResponseForCache(request, response));
    }
}


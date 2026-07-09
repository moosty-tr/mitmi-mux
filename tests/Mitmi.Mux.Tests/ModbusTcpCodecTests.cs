using System.Buffers.Binary;
using Mitmi.Mux.Modbus;

namespace Mitmi.Mux.Tests;

public sealed class ModbusTcpCodecTests
{
    [Fact]
    public void Parse_reads_complete_adu()
    {
        byte[] bytes = [0x12, 0x34, 0, 0, 0, 6, 7, 3, 0, 16, 0, 2];

        ModbusTcpAdu adu = ModbusTcpCodec.Parse(bytes);

        Assert.Equal(0x1234, adu.TransactionId);
        Assert.Equal(7, adu.UnitId);
        Assert.Equal(3, adu.FunctionCode);
        Assert.Equal([3, 0, 16, 0, 2], adu.Pdu.ToArray());
        Assert.Equal(bytes, adu.ToArray());
    }

    [Fact]
    public async Task ReadAsync_handles_fragmented_stream()
    {
        byte[] bytes = [0, 9, 0, 0, 0, 6, 1, 4, 0, 0, 0, 1];
        await using FragmentedReadStream stream = new(bytes, maximumReadSize: 2);

        ModbusTcpAdu? adu = await ModbusTcpCodec.ReadAsync(stream, CancellationToken.None);

        Assert.NotNull(adu);
        Assert.Equal(9, adu.TransactionId);
        Assert.Equal([4, 0, 0, 0, 1], adu.Pdu.ToArray());
    }

    [Theory]
    [InlineData(1, 6)]
    [InlineData(0, 1)]
    [InlineData(0, 255)]
    public void Parse_rejects_invalid_mbap_header(ushort protocolId, ushort length)
    {
        byte[] bytes = new byte[Math.Max(7, 6 + length)];
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(2), protocolId);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(4), length);

        Assert.Throws<ModbusProtocolException>(() => ModbusTcpCodec.Parse(bytes));
    }

    [Fact]
    public void Parse_rejects_declared_length_mismatch()
    {
        byte[] bytes = [0, 1, 0, 0, 0, 6, 1, 3, 0, 0];

        Assert.Throws<ModbusProtocolException>(() => ModbusTcpCodec.Parse(bytes));
    }

    private sealed class FragmentedReadStream(byte[] bytes, int maximumReadSize) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            return base.ReadAsync(buffer[..Math.Min(buffer.Length, maximumReadSize)], cancellationToken);
        }
    }
}


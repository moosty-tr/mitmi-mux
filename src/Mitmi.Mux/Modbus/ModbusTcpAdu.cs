using System.Buffers.Binary;

namespace Mitmi.Mux.Modbus;

public sealed class ModbusTcpAdu
{
    public const int MaximumAduLength = 260;
    public const int MaximumPduLength = 253;

    private readonly byte[] _pdu;

    public ModbusTcpAdu(ushort transactionId, byte unitId, ReadOnlySpan<byte> pdu)
    {
        if (pdu.Length is < 1 or > MaximumPduLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pdu),
                $"A Modbus PDU must contain between 1 and {MaximumPduLength} bytes.");
        }

        TransactionId = transactionId;
        UnitId = unitId;
        _pdu = pdu.ToArray();
    }

    public ushort TransactionId { get; }

    public ushort ProtocolId => 0;

    public byte UnitId { get; }

    public ReadOnlyMemory<byte> Pdu => _pdu;

    public byte FunctionCode => _pdu[0];

    public byte[] ToArray()
    {
        byte[] bytes = new byte[7 + _pdu.Length];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, TransactionId);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(2), ProtocolId);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(4), checked((ushort)(_pdu.Length + 1)));
        bytes[6] = UnitId;
        _pdu.CopyTo(bytes, 7);
        return bytes;
    }
}


using System.Buffers.Binary;

namespace Mitmi.Mux.Modbus;

public static class ModbusTcpCodec
{
    private const int MbapHeaderLength = 7;

    public static ModbusTcpAdu Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < MbapHeaderLength)
        {
            throw new ModbusProtocolException("The Modbus TCP ADU is shorter than the seven-byte MBAP header.");
        }

        ushort protocolId = BinaryPrimitives.ReadUInt16BigEndian(bytes[2..]);
        ushort length = BinaryPrimitives.ReadUInt16BigEndian(bytes[4..]);
        ValidateHeader(protocolId, length);

        int expectedLength = 6 + length;
        if (bytes.Length != expectedLength)
        {
            throw new ModbusProtocolException(
                $"The MBAP length declares {expectedLength} ADU bytes, but {bytes.Length} bytes were supplied.");
        }

        return new ModbusTcpAdu(
            BinaryPrimitives.ReadUInt16BigEndian(bytes),
            bytes[6],
            bytes[7..]);
    }

    public static async ValueTask<ModbusTcpAdu?> ReadAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        byte[] header = new byte[MbapHeaderLength];
        int headerBytes = await ReadExactOrEofAsync(stream, header, cancellationToken).ConfigureAwait(false);
        if (headerBytes == 0)
        {
            return null;
        }

        if (headerBytes != MbapHeaderLength)
        {
            throw new ModbusProtocolException("The connection closed partway through the MBAP header.");
        }

        ushort protocolId = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(2));
        ushort length = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(4));
        ValidateHeader(protocolId, length);

        byte[] pdu = new byte[length - 1];
        int pduBytes = await ReadExactOrEofAsync(stream, pdu, cancellationToken).ConfigureAwait(false);
        if (pduBytes != pdu.Length)
        {
            throw new ModbusProtocolException("The connection closed partway through the Modbus PDU.");
        }

        return new ModbusTcpAdu(
            BinaryPrimitives.ReadUInt16BigEndian(header),
            header[6],
            pdu);
    }

    public static ValueTask WriteAsync(
        Stream stream,
        ModbusTcpAdu adu,
        CancellationToken cancellationToken)
    {
        return stream.WriteAsync(adu.ToArray(), cancellationToken);
    }

    private static void ValidateHeader(ushort protocolId, ushort length)
    {
        if (protocolId != 0)
        {
            throw new ModbusProtocolException($"Unsupported MBAP protocol identifier {protocolId}.");
        }

        if (length is < 2 or > 254)
        {
            throw new ModbusProtocolException($"Invalid MBAP length {length}; expected a value from 2 through 254.");
        }
    }

    private static async ValueTask<int> ReadExactOrEofAsync(
        Stream stream,
        Memory<byte> buffer,
        CancellationToken cancellationToken)
    {
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer[totalRead..], cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
        }

        return totalRead;
    }
}

public sealed class ModbusProtocolException(string message) : Exception(message);


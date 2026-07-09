using System.Buffers.Binary;

namespace Mitmi.Mux.Modbus;

public static class ModbusFunctions
{
    public const byte ReadCoils = 1;
    public const byte ReadDiscreteInputs = 2;
    public const byte ReadHoldingRegisters = 3;
    public const byte ReadInputRegisters = 4;
    public const byte WriteSingleCoil = 5;
    public const byte WriteSingleRegister = 6;
    public const byte WriteMultipleCoils = 15;
    public const byte WriteMultipleRegisters = 16;

    public static bool IsCacheableRead(byte functionCode)
    {
        return functionCode is ReadCoils
            or ReadDiscreteInputs
            or ReadHoldingRegisters
            or ReadInputRegisters;
    }

    public static bool IsException(byte functionCode)
    {
        return (functionCode & 0x80) != 0;
    }

    public static bool TryCreateReadCacheKey(ModbusTcpAdu request, out ReadCacheKey key)
    {
        ReadOnlySpan<byte> pdu = request.Pdu.Span;
        if (pdu.Length != 5 || !IsCacheableRead(pdu[0]))
        {
            key = default;
            return false;
        }

        key = new ReadCacheKey(
            request.UnitId,
            pdu[0],
            BinaryPrimitives.ReadUInt16BigEndian(pdu[1..]),
            BinaryPrimitives.ReadUInt16BigEndian(pdu[3..]));
        return true;
    }

    public static bool IsValidReadResponseForCache(
        ModbusTcpAdu request,
        ModbusTcpAdu response)
    {
        if (!TryCreateReadCacheKey(request, out ReadCacheKey key) ||
            response.FunctionCode != request.FunctionCode)
        {
            return false;
        }

        ReadOnlySpan<byte> responsePdu = response.Pdu.Span;
        if (responsePdu.Length < 2)
        {
            return false;
        }

        int expectedByteCount = key.FunctionCode is ReadCoils or ReadDiscreteInputs
            ? (key.Quantity + 7) / 8
            : key.Quantity * 2;

        return responsePdu[1] == expectedByteCount &&
            responsePdu.Length == expectedByteCount + 2;
    }
}

public readonly record struct ReadCacheKey(
    byte UnitId,
    byte FunctionCode,
    ushort StartAddress,
    ushort Quantity);

namespace Mitmi.Mux.Modbus;

public static class ModbusExceptions
{
    public const byte IllegalFunction = 0x01;
    public const byte GatewayPathUnavailable = 0x0A;
    public const byte GatewayTargetDeviceFailedToRespond = 0x0B;

    public static ModbusTcpAdu CreateResponse(ModbusTcpAdu request, byte exceptionCode)
    {
        byte exceptionFunction = (byte)(request.FunctionCode | 0x80);
        return new ModbusTcpAdu(
            request.TransactionId,
            request.UnitId,
            [exceptionFunction, exceptionCode]);
    }
}


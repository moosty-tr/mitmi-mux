using System.Net;
using System.Net.Sockets;
using Mitmi.Mux.Modbus;

namespace Mitmi.Mux.Tests;

internal static class TestModbusClient
{
    public static async Task<ModbusTcpAdu> SendAsync(
        int port,
        ushort transactionId,
        byte unitId,
        byte[] pdu,
        CancellationToken cancellationToken)
    {
        using TcpClient client = new();
        await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
        await using NetworkStream stream = client.GetStream();
        await ModbusTcpCodec.WriteAsync(
            stream,
            new ModbusTcpAdu(transactionId, unitId, pdu),
            cancellationToken).ConfigureAwait(false);

        return await ModbusTcpCodec.ReadAsync(stream, cancellationToken).ConfigureAwait(false)
            ?? throw new IOException("The mux closed the connection without a response.");
    }
}


using System.Net;
using System.Net.Sockets;
using NModbus;
using NModbus.Data;

namespace Mitmi.Mux.Tests;

public sealed class NModbusIntegrationTests
{
    [Fact]
    public async Task NModbus_client_reads_from_NModbus_server_through_mux()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        ModbusFactory factory = new();
        using TcpListener upstreamListener = new(IPAddress.Loopback, 0);
        upstreamListener.Start();
        int upstreamPort = ((IPEndPoint)upstreamListener.LocalEndpoint).Port;
        DefaultSlaveDataStore dataStore = new();
        dataStore.HoldingRegisters.WritePoints(0, [0x1234, 0x5678]);

        IModbusSlaveNetwork slaveNetwork = factory.CreateSlaveNetwork(upstreamListener);
        slaveNetwork.AddSlave(factory.CreateSlave(1, dataStore));
        Task slaveTask = slaveNetwork.ListenAsync(timeout.Token);

        await using TestRoute route = await TestRoute.StartAsync(upstreamPort);
        using TcpClient client = new();
        await client.ConnectAsync(IPAddress.Loopback, route.Port, timeout.Token);
        using IModbusMaster master = factory.CreateMaster(client);

        ushort[] registers = await master.ReadHoldingRegistersAsync(1, 0, 2);

        Assert.Equal([0x1234, 0x5678], registers);

        await timeout.CancelAsync();
        upstreamListener.Stop();
        await IgnoreExpectedShutdownAsync(slaveTask);
    }

    private static async Task IgnoreExpectedShutdownAsync(Task task)
    {
        try
        {
            await task;
        }
        catch (Exception exception) when (
            exception is OperationCanceledException or ObjectDisposedException or SocketException)
        {
        }
    }
}


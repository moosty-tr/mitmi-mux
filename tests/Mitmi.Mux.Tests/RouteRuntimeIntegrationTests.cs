using System.Diagnostics;
using Mitmi.Mux.Modbus;

namespace Mitmi.Mux.Tests;

public sealed class RouteRuntimeIntegrationTests
{
    [Fact]
    public async Task Cache_hit_rebuilds_response_with_current_transaction_id()
    {
        await using TestModbusTcpServer upstream = TestModbusTcpServer.Start(
            _ => TestModbusTcpResponse.HoldingRegister(42));
        await using TestRoute route = await TestRoute.StartAsync(
            upstream.Port,
            cacheEnabled: true,
            cacheTtlMs: 5000);
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5));

        ModbusTcpAdu first = await TestModbusClient.SendAsync(
            route.Port,
            100,
            1,
            [3, 0, 0, 0, 1],
            timeout.Token);
        ModbusTcpAdu second = await TestModbusClient.SendAsync(
            route.Port,
            200,
            1,
            [3, 0, 0, 0, 1],
            timeout.Token);

        Assert.Equal(100, first.TransactionId);
        Assert.Equal(200, second.TransactionId);
        Assert.Equal(first.Pdu.ToArray(), second.Pdu.ToArray());
        Assert.Single(upstream.Requests);
    }

    [Fact]
    public async Task Writes_disabled_rejects_every_non_read_function_without_contacting_upstream()
    {
        await using TestModbusTcpServer upstream = TestModbusTcpServer.Start(
            TestModbusTcpResponse.Echo);
        await using TestRoute route = await TestRoute.StartAsync(
            upstream.Port,
            writesEnabled: false);
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5));

        ModbusTcpAdu response = await TestModbusClient.SendAsync(
            route.Port,
            10,
            1,
            [43, 14, 1, 0],
            timeout.Token);

        Assert.Equal([0xAB, ModbusExceptions.IllegalFunction], response.Pdu.ToArray());
        Assert.Empty(upstream.Requests);
    }

    [Fact]
    public async Task Non_read_request_clears_route_cache()
    {
        int value = 40;
        await using TestModbusTcpServer upstream = TestModbusTcpServer.Start(request =>
        {
            if (request.Pdu[0] == ModbusFunctions.WriteSingleRegister)
            {
                value = (request.Pdu[3] << 8) | request.Pdu[4];
                return TestModbusTcpResponse.Echo(request);
            }

            return TestModbusTcpResponse.HoldingRegister((ushort)value);
        });
        await using TestRoute route = await TestRoute.StartAsync(
            upstream.Port,
            cacheEnabled: true,
            cacheTtlMs: 5000,
            writesEnabled: true);
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5));

        await TestModbusClient.SendAsync(route.Port, 1, 1, [3, 0, 0, 0, 1], timeout.Token);
        await TestModbusClient.SendAsync(route.Port, 2, 1, [3, 0, 0, 0, 1], timeout.Token);
        await TestModbusClient.SendAsync(route.Port, 3, 1, [6, 0, 0, 0, 41], timeout.Token);
        ModbusTcpAdu refreshed = await TestModbusClient.SendAsync(
            route.Port,
            4,
            1,
            [3, 0, 0, 0, 1],
            timeout.Token);

        Assert.Equal([3, 2, 0, 41], refreshed.Pdu.ToArray());
        Assert.Equal(3, upstream.Requests.Count);
    }

    [Fact]
    public async Task Concurrent_clients_share_one_serialized_upstream_connection()
    {
        int activeHandlers = 0;
        int maximumActiveHandlers = 0;
        await using TestModbusTcpServer upstream = TestModbusTcpServer.Start(
            async (_, cancellationToken) =>
            {
                int active = Interlocked.Increment(ref activeHandlers);
                UpdateMaximum(ref maximumActiveHandlers, active);
                try
                {
                    await Task.Delay(80, cancellationToken);
                    return TestModbusTcpResponse.HoldingRegister(42);
                }
                finally
                {
                    Interlocked.Decrement(ref activeHandlers);
                }
            });
        await using TestRoute route = await TestRoute.StartAsync(upstream.Port);
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5));

        Task<ModbusTcpAdu> first = TestModbusClient.SendAsync(
            route.Port,
            1,
            1,
            [3, 0, 0, 0, 1],
            timeout.Token);
        Task<ModbusTcpAdu> second = TestModbusClient.SendAsync(
            route.Port,
            2,
            1,
            [3, 0, 1, 0, 1],
            timeout.Token);
        await Task.WhenAll(first, second);

        Assert.Equal(1, maximumActiveHandlers);
        Assert.Equal(1, upstream.AcceptedConnections);
        Assert.Equal(2, upstream.Requests.Count);
    }

    [Fact]
    public async Task Quiet_interval_starts_after_previous_response()
    {
        await using TestModbusTcpServer upstream = TestModbusTcpServer.Start(
            _ => TestModbusTcpResponse.HoldingRegister(42));
        await using TestRoute route = await TestRoute.StartAsync(
            upstream.Port,
            quietIntervalMs: 120);
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5));

        await TestModbusClient.SendAsync(route.Port, 1, 1, [3, 0, 0, 0, 1], timeout.Token);
        await TestModbusClient.SendAsync(route.Port, 2, 1, [3, 0, 1, 0, 1], timeout.Token);

        TestModbusTcpRequest[] requests = [.. upstream.Requests];
        Assert.Equal(2, requests.Length);
        Assert.True(
            Stopwatch.GetElapsedTime(
                requests[0].ReceivedTimestamp,
                requests[1].ReceivedTimestamp) >= TimeSpan.FromMilliseconds(100));
    }

    [Fact]
    public async Task Connection_failure_returns_gateway_path_unavailable()
    {
        await using TestRoute route = await TestRoute.StartAsync(
            upstreamPort: 1,
            upstreamTimeoutMs: 200);
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5));

        ModbusTcpAdu response = await TestModbusClient.SendAsync(
            route.Port,
            5,
            1,
            [3, 0, 0, 0, 1],
            timeout.Token);

        Assert.Equal([0x83, ModbusExceptions.GatewayPathUnavailable], response.Pdu.ToArray());
    }

    [Fact]
    public async Task Timed_out_route_does_not_block_another_route()
    {
        await using TestModbusTcpServer slowUpstream = TestModbusTcpServer.Start(
            _ => TestModbusTcpResponse.NoResponse());
        await using TestModbusTcpServer healthyUpstream = TestModbusTcpServer.Start(
            _ => TestModbusTcpResponse.HoldingRegister(42));
        await using TestRoute slowRoute = await TestRoute.StartAsync(
            slowUpstream.Port,
            upstreamTimeoutMs: 800);
        await using TestRoute healthyRoute = await TestRoute.StartAsync(healthyUpstream.Port);
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5));

        Task<ModbusTcpAdu> slowRequest = TestModbusClient.SendAsync(
            slowRoute.Port,
            1,
            1,
            [3, 0, 0, 0, 1],
            timeout.Token);
        await WaitUntilAsync(
            () => slowUpstream.Requests.Count == 1,
            timeout.Token);

        Stopwatch stopwatch = Stopwatch.StartNew();
        ModbusTcpAdu healthyResponse = await TestModbusClient.SendAsync(
            healthyRoute.Port,
            2,
            1,
            [3, 0, 0, 0, 1],
            timeout.Token);
        stopwatch.Stop();
        ModbusTcpAdu slowResponse = await slowRequest;

        Assert.Equal([3, 2, 0, 42], healthyResponse.Pdu.ToArray());
        Assert.True(stopwatch.Elapsed < TimeSpan.FromMilliseconds(500));
        Assert.Equal(
            [0x83, ModbusExceptions.GatewayTargetDeviceFailedToRespond],
            slowResponse.Pdu.ToArray());
    }

    private static void UpdateMaximum(ref int maximum, int candidate)
    {
        int observed;
        do
        {
            observed = Volatile.Read(ref maximum);
            if (candidate <= observed)
            {
                return;
            }
        }
        while (Interlocked.CompareExchange(ref maximum, candidate, observed) != observed);
    }

    private static async Task WaitUntilAsync(
        Func<bool> condition,
        CancellationToken cancellationToken)
    {
        while (!condition())
        {
            await Task.Delay(10, cancellationToken);
        }
    }

}

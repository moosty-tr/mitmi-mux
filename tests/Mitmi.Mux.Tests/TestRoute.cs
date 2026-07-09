using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Mitmi.Mux.Configuration;
using Mitmi.Mux.Runtime;

namespace Mitmi.Mux.Tests;

internal sealed class TestRoute : IAsyncDisposable
{
    private readonly RouteRuntime _runtime;

    private TestRoute(RouteRuntime runtime)
    {
        _runtime = runtime;
    }

    public int Port => _runtime.ListenEndpoint!.Port;

    public static async Task<TestRoute> StartAsync(
        int upstreamPort,
        bool cacheEnabled = false,
        int cacheTtlMs = 500,
        bool writesEnabled = false,
        int quietIntervalMs = 0,
        int upstreamTimeoutMs = 1000)
    {
        RouteOptions options = new()
        {
            Name = "test-route",
            Listen = new ListenOptions
            {
                Host = IPAddress.Loopback.ToString(),
                Port = 0
            },
            Upstream = new UpstreamOptions
            {
                Host = IPAddress.Loopback.ToString(),
                Port = upstreamPort,
                TimeoutMs = upstreamTimeoutMs
            },
            Cache = new CacheOptions
            {
                Enabled = cacheEnabled,
                TtlMs = cacheTtlMs
            },
            Limits = new LimitsOptions
            {
                MaxClients = 10,
                MinDelayBetweenUpstreamRequestsMs = quietIntervalMs
            },
            Writes = new WritesOptions
            {
                Enabled = writesEnabled
            }
        };

        RouteRuntime runtime = new(options, NullLoggerFactory.Instance);
        await runtime.StartAsync(CancellationToken.None);
        return new TestRoute(runtime);
    }

    public ValueTask DisposeAsync()
    {
        return _runtime.DisposeAsync();
    }
}


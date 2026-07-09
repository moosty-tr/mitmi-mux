using Mitmi.Mux.Configuration;

namespace Mitmi.Mux.Tests;

public sealed class ConfigValidatorTests
{
    [Fact]
    public void Validate_accepts_minimal_valid_route()
    {
        MuxOptions options = Options(Route("route-a", 1502));

        IReadOnlyList<string> errors = ConfigValidator.Validate(options);

        Assert.Empty(errors);
    }

    [Fact]
    public void Validate_rejects_duplicate_names_and_listeners()
    {
        MuxOptions options = Options(
            Route("route-a", 1502),
            Route("ROUTE-A", 1502));

        IReadOnlyList<string> errors = ConfigValidator.Validate(options);

        Assert.Contains(errors, error => error.Contains("name", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("listen endpoint", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_rejects_unsafe_ranges()
    {
        RouteOptions route = new()
        {
            Name = "route-a",
            Listen = new ListenOptions { Host = "localhost", Port = 0 },
            Upstream = new UpstreamOptions { Host = "", Port = 65536, TimeoutMs = 0 },
            Cache = new CacheOptions { Enabled = true, TtlMs = 0 },
            Limits = new LimitsOptions
            {
                MaxClients = 0,
                MinDelayBetweenUpstreamRequestsMs = -1
            }
        };

        IReadOnlyList<string> errors = ConfigValidator.Validate(Options(route));

        Assert.Equal(8, errors.Count);
    }

    private static MuxOptions Options(params RouteOptions[] routes)
    {
        return new MuxOptions { Routes = [.. routes] };
    }

    private static RouteOptions Route(string name, int listenPort)
    {
        return new RouteOptions
        {
            Name = name,
            Listen = new ListenOptions { Host = "127.0.0.1", Port = listenPort },
            Upstream = new UpstreamOptions { Host = "127.0.0.1" }
        };
    }
}

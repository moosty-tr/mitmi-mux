namespace Mitmi.Mux.Configuration;

public sealed class MuxOptions
{
    public required List<RouteOptions> Routes { get; init; }
}

public sealed class RouteOptions
{
    public required string Name { get; init; }

    public required ListenOptions Listen { get; init; }

    public required UpstreamOptions Upstream { get; init; }

    public CacheOptions Cache { get; init; } = new();

    public LimitsOptions Limits { get; init; } = new();

    public WritesOptions Writes { get; init; } = new();
}

public sealed class ListenOptions
{
    public string Host { get; init; } = "0.0.0.0";

    public required int Port { get; init; }
}

public sealed class UpstreamOptions
{
    public required string Host { get; init; }

    public int Port { get; init; } = 502;

    public int TimeoutMs { get; init; } = 3000;
}

public sealed class CacheOptions
{
    public bool Enabled { get; init; }

    public int TtlMs { get; init; } = 500;
}

public sealed class LimitsOptions
{
    public int MaxClients { get; init; } = 10;

    public int MinDelayBetweenUpstreamRequestsMs { get; init; }
}

public sealed class WritesOptions
{
    public bool Enabled { get; init; }
}


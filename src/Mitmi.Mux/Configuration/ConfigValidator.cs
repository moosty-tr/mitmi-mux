using System.Net;

namespace Mitmi.Mux.Configuration;

internal static class ConfigValidator
{
    public static IReadOnlyList<string> Validate(MuxOptions options)
    {
        List<string> errors = [];

        if (options.Routes is null || options.Routes.Count == 0)
        {
            errors.Add("At least one route is required.");
            return errors;
        }

        HashSet<string> routeNames = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> listenEndpoints = new(StringComparer.OrdinalIgnoreCase);

        for (int index = 0; index < options.Routes.Count; index++)
        {
            RouteOptions? route = options.Routes[index];
            string prefix = $"routes[{index}]";

            if (route is null)
            {
                errors.Add($"{prefix} must not be null.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(route.Name))
            {
                errors.Add($"{prefix}.name is required.");
            }
            else if (!routeNames.Add(route.Name))
            {
                errors.Add($"{prefix}.name '{route.Name}' is duplicated.");
            }

            if (route.Listen is null)
            {
                errors.Add($"{prefix}.listen is required.");
            }
            else
            {
                if (!IPAddress.TryParse(route.Listen.Host, out _))
                {
                    errors.Add($"{prefix}.listen.host must be an IP address.");
                }

                ValidatePort(route.Listen.Port, $"{prefix}.listen.port", errors);

                string endpoint = $"{route.Listen.Host}:{route.Listen.Port}";
                if (!listenEndpoints.Add(endpoint))
                {
                    errors.Add($"{prefix}.listen endpoint '{endpoint}' is duplicated.");
                }
            }

            if (route.Upstream is null)
            {
                errors.Add($"{prefix}.upstream is required.");
            }
            else
            {
                if (string.IsNullOrWhiteSpace(route.Upstream.Host))
                {
                    errors.Add($"{prefix}.upstream.host is required.");
                }

                ValidatePort(route.Upstream.Port, $"{prefix}.upstream.port", errors);

                if (route.Upstream.TimeoutMs <= 0)
                {
                    errors.Add($"{prefix}.upstream.timeoutMs must be greater than zero.");
                }
            }

            if (route.Cache is null)
            {
                errors.Add($"{prefix}.cache must not be null.");
            }
            else if (route.Cache.Enabled && route.Cache.TtlMs <= 0)
            {
                errors.Add($"{prefix}.cache.ttlMs must be greater than zero when caching is enabled.");
            }

            if (route.Limits is null)
            {
                errors.Add($"{prefix}.limits must not be null.");
            }
            else
            {
                if (route.Limits.MaxClients <= 0)
                {
                    errors.Add($"{prefix}.limits.maxClients must be greater than zero.");
                }

                if (route.Limits.MinDelayBetweenUpstreamRequestsMs < 0)
                {
                    errors.Add($"{prefix}.limits.minDelayBetweenUpstreamRequestsMs must not be negative.");
                }
            }

            if (route.Writes is null)
            {
                errors.Add($"{prefix}.writes must not be null.");
            }
        }

        return errors;
    }

    private static void ValidatePort(int port, string name, ICollection<string> errors)
    {
        if (port is < 1 or > 65535)
        {
            errors.Add($"{name} must be between 1 and 65535.");
        }
    }
}


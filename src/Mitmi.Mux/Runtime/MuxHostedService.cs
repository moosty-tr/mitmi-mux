using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mitmi.Mux.Configuration;

namespace Mitmi.Mux.Runtime;

internal sealed class MuxHostedService(
    MuxOptions options,
    ILoggerFactory loggerFactory,
    ILogger<MuxHostedService> logger,
    IHostApplicationLifetime applicationLifetime) : IHostedService, IAsyncDisposable
{
    private readonly List<RouteRuntime> _routes = [];
    private Exception? _fatalException;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            foreach (RouteOptions routeOptions in options.Routes)
            {
                RouteRuntime route = new(routeOptions, loggerFactory, ReportFatalError);
                _routes.Add(route);
                await route.StartAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch
        {
            await StopStartedRoutesAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        logger.LogInformation("mitmi-mux started with {RouteCount} route(s).", _routes.Count);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("mitmi-mux is stopping.");
        await StopStartedRoutesAsync(cancellationToken).ConfigureAwait(false);

        if (_fatalException is not null)
        {
            throw new InvalidOperationException(
                "A route stopped because of an unexpected runtime failure.",
                _fatalException);
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (RouteRuntime route in _routes)
        {
            await route.DisposeAsync().ConfigureAwait(false);
        }

        _routes.Clear();
    }

    private async Task StopStartedRoutesAsync(CancellationToken cancellationToken)
    {
        await Task.WhenAll(
            _routes.Select(route => route.StopAsync(cancellationToken))).ConfigureAwait(false);
    }

    private void ReportFatalError(Exception exception)
    {
        Interlocked.CompareExchange(ref _fatalException, exception, null);
        applicationLifetime.StopApplication();
    }
}

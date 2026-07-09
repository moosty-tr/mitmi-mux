using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Mitmi.Mux.Configuration;
using Mitmi.Mux.Modbus;

namespace Mitmi.Mux.Runtime;

internal sealed class RouteRuntime : IAsyncDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _clientTasksLock = new();
    private readonly HashSet<Task> _clientTasks = [];
    private readonly ILogger _logger;
    private readonly RouteOptions _options;
    private readonly Action<Exception>? _reportFatalError;
    private readonly Channel<RouteRequest> _requests;
    private readonly ReadCache _cache;
    private readonly UpstreamConnection _upstream;
    private TcpListener? _listener;
    private Task? _acceptLoop;
    private Task? _worker;
    private int _activeClients;
    private long _nextSessionId;
    private long? _lastUpstreamCompletion;

    public RouteRuntime(
        RouteOptions options,
        ILoggerFactory loggerFactory,
        Action<Exception>? reportFatalError = null)
    {
        _options = options;
        _reportFatalError = reportFatalError;
        _logger = loggerFactory.CreateLogger($"Mitmi.Mux.Route.{options.Name}");
        _requests = Channel.CreateBounded<RouteRequest>(new BoundedChannelOptions(options.Limits.MaxClients)
        {
            AllowSynchronousContinuations = false,
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
        _cache = new ReadCache(TimeSpan.FromMilliseconds(options.Cache.TtlMs));
        _upstream = new UpstreamConnection(options.Name, options.Upstream, _logger);
    }

    internal IPEndPoint? ListenEndpoint => _listener?.LocalEndpoint as IPEndPoint;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IPAddress listenAddress = IPAddress.Parse(_options.Listen.Host);
        _listener = new TcpListener(listenAddress, _options.Listen.Port);
        _listener.Start();
        _worker = Task.Run(() => ProcessRequestsAsync(_lifetime.Token), CancellationToken.None);
        _acceptLoop = Task.Run(() => AcceptClientsAsync(_lifetime.Token), CancellationToken.None);

        _logger.LogInformation(
            "Route {RouteName} started on {ListenEndpoint}, forwarding to {UpstreamHost}:{UpstreamPort}.",
            _options.Name,
            _listener.LocalEndpoint,
            _options.Upstream.Host,
            _options.Upstream.Port);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _lifetime.CancelAsync().ConfigureAwait(false);
        _listener?.Stop();
        _requests.Writer.TryComplete();

        if (_acceptLoop is not null)
        {
            await WaitForShutdownTaskAsync(_acceptLoop, cancellationToken).ConfigureAwait(false);
        }

        List<Task> tasks = [];
        if (_worker is not null)
        {
            tasks.Add(_worker);
        }

        lock (_clientTasksLock)
        {
            tasks.AddRange(_clientTasks);
        }

        await WaitForShutdownTaskAsync(Task.WhenAll(tasks), cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Route {RouteName} stopped.", _options.Name);
    }

    private static async Task WaitForShutdownTaskAsync(
        Task task,
        CancellationToken cancellationToken)
    {
        try
        {
            await task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsExpectedShutdownException(exception))
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!_lifetime.IsCancellationRequested)
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5));
            await StopAsync(timeout.Token).ConfigureAwait(false);
        }

        await _upstream.DisposeAsync().ConfigureAwait(false);
        _listener = null;
        _lifetime.Dispose();
    }

    private async Task AcceptClientsAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                TcpClient client = await _listener!.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                int activeClients = Interlocked.Increment(ref _activeClients);
                if (activeClients > _options.Limits.MaxClients)
                {
                    Interlocked.Decrement(ref _activeClients);
                    _logger.LogWarning(
                        "Route {RouteName} rejected downstream client {RemoteEndpoint}; maxClients={MaxClients}.",
                        _options.Name,
                        client.Client.RemoteEndPoint,
                        _options.Limits.MaxClients);
                    client.Dispose();
                    continue;
                }

                long sessionId = Interlocked.Increment(ref _nextSessionId);
                Task clientTask = HandleClientAsync(client, sessionId, cancellationToken);
                lock (_clientTasksLock)
                {
                    _clientTasks.Add(clientTask);
                }

                _ = RemoveClientTaskWhenCompleteAsync(clientTask);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (SocketException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            ReportFatalError("downstream accept loop", exception);
        }
    }

    private async Task HandleClientAsync(
        TcpClient client,
        long sessionId,
        CancellationToken cancellationToken)
    {
        EndPoint? remoteEndpoint = client.Client.RemoteEndPoint;
        _logger.LogInformation(
            "Route {RouteName} downstream client {RemoteEndpoint} connected as session {SessionId}.",
            _options.Name,
            remoteEndpoint,
            sessionId);

        using (client)
        {
            try
            {
                ClientSession session = new(
                    _options.Name,
                    sessionId,
                    client,
                    _requests.Writer,
                    _logger);
                await session.RunAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (ChannelClosedException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception exception) when (exception is IOException or SocketException)
            {
                _logger.LogDebug(
                    exception,
                    "Route {RouteName} downstream client session {SessionId} ended with a network error.",
                    _options.Name,
                    sessionId);
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "Route {RouteName} downstream client session {SessionId} failed.",
                    _options.Name,
                    sessionId);
            }
            finally
            {
                Interlocked.Decrement(ref _activeClients);
                _logger.LogInformation(
                    "Route {RouteName} downstream client session {SessionId} disconnected.",
                    _options.Name,
                    sessionId);
            }
        }
    }

    private async Task RemoveClientTaskWhenCompleteAsync(Task clientTask)
    {
        try
        {
            await clientTask.ConfigureAwait(false);
        }
        finally
        {
            lock (_clientTasksLock)
            {
                _clientTasks.Remove(clientTask);
            }
        }
    }

    private async Task ProcessRequestsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (RouteRequest queued in _requests.Reader.ReadAllAsync(cancellationToken))
            {
                try
                {
                    ModbusTcpAdu response = await ProcessRequestAsync(
                        queued.Request,
                        cancellationToken).ConfigureAwait(false);
                    queued.Complete(response);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    queued.Cancel(cancellationToken);
                    throw;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            ReportFatalError("request worker", exception);
        }
        finally
        {
            while (_requests.Reader.TryRead(out RouteRequest? queued))
            {
                queued.Cancel(cancellationToken);
            }
        }
    }

    private async Task<ModbusTcpAdu> ProcessRequestAsync(
        ModbusTcpAdu request,
        CancellationToken cancellationToken)
    {
        bool cacheableRead = ModbusFunctions.IsCacheableRead(request.FunctionCode);
        if (!cacheableRead)
        {
            _cache.Clear();
        }

        if (!_options.Writes.Enabled && !cacheableRead)
        {
            _logger.LogWarning(
                "Route {RouteName} rejected function {FunctionCode} because writes are disabled.",
                _options.Name,
                request.FunctionCode);
            return ModbusExceptions.CreateResponse(request, ModbusExceptions.IllegalFunction);
        }

        bool hasCacheKey = ModbusFunctions.TryCreateReadCacheKey(request, out ReadCacheKey cacheKey);
        if (_options.Cache.Enabled && hasCacheKey)
        {
            if (_cache.TryGet(cacheKey, out ReadOnlyMemory<byte> cachedPdu))
            {
                _logger.LogDebug(
                    "Route {RouteName} cache hit for unit {UnitId}, function {FunctionCode}, address {Address}, quantity {Quantity}.",
                    _options.Name,
                    cacheKey.UnitId,
                    cacheKey.FunctionCode,
                    cacheKey.StartAddress,
                    cacheKey.Quantity);
                return new ModbusTcpAdu(request.TransactionId, request.UnitId, cachedPdu.Span);
            }

            _logger.LogDebug(
                "Route {RouteName} cache miss for unit {UnitId}, function {FunctionCode}, address {Address}, quantity {Quantity}.",
                _options.Name,
                cacheKey.UnitId,
                cacheKey.FunctionCode,
                cacheKey.StartAddress,
                cacheKey.Quantity);
        }

        await ApplyQuietIntervalAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            _logger.LogDebug(
                "Route {RouteName} forwarding transaction {TransactionId}, unit {UnitId}, function {FunctionCode}.",
                _options.Name,
                request.TransactionId,
                request.UnitId,
                request.FunctionCode);

            ModbusTcpAdu response = await _upstream.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (_options.Cache.Enabled &&
                hasCacheKey &&
                ModbusFunctions.IsValidReadResponseForCache(request, response))
            {
                _cache.Set(cacheKey, response.Pdu.Span);
            }

            return response;
        }
        catch (UpstreamRequestException exception)
        {
            byte exceptionCode = exception.Kind == UpstreamFailureKind.ConnectionUnavailable
                ? ModbusExceptions.GatewayPathUnavailable
                : ModbusExceptions.GatewayTargetDeviceFailedToRespond;
            _logger.LogWarning(
                exception,
                "Route {RouteName} upstream request failed; returning Modbus exception 0x{ExceptionCode:X2}.",
                _options.Name,
                exceptionCode);
            return ModbusExceptions.CreateResponse(request, exceptionCode);
        }
        finally
        {
            _lastUpstreamCompletion = Stopwatch.GetTimestamp();
        }
    }

    private async Task ApplyQuietIntervalAsync(CancellationToken cancellationToken)
    {
        if (_lastUpstreamCompletion is null ||
            _options.Limits.MinDelayBetweenUpstreamRequestsMs == 0)
        {
            return;
        }

        TimeSpan minimumDelay = TimeSpan.FromMilliseconds(
            _options.Limits.MinDelayBetweenUpstreamRequestsMs);
        TimeSpan elapsed = Stopwatch.GetElapsedTime(_lastUpstreamCompletion.Value);
        if (elapsed < minimumDelay)
        {
            await Task.Delay(minimumDelay - elapsed, cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool IsExpectedShutdownException(Exception exception)
    {
        if (exception is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            return true;
        }

        return exception is AggregateException aggregate &&
            aggregate.InnerExceptions.All(IsExpectedShutdownException);
    }

    private void ReportFatalError(string component, Exception exception)
    {
        _logger.LogCritical(
            exception,
            "Route {RouteName} {Component} failed; stopping mitmi-mux.",
            _options.Name,
            component);
        _reportFatalError?.Invoke(exception);
        _lifetime.Cancel();
        _requests.Writer.TryComplete(exception);
    }
}

using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Mitmi.Mux.Configuration;
using Mitmi.Mux.Modbus;

namespace Mitmi.Mux.Runtime;

internal sealed class UpstreamConnection(
    string routeName,
    UpstreamOptions options,
    ILogger logger) : IAsyncDisposable
{
    private TcpClient? _client;
    private NetworkStream? _stream;

    public async Task<ModbusTcpAdu> SendAsync(
        ModbusTcpAdu request,
        CancellationToken routeCancellationToken)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(
            routeCancellationToken);
        timeout.CancelAfter(options.TimeoutMs);

        try
        {
            await EnsureConnectedAsync(timeout.Token).ConfigureAwait(false);
            await ModbusTcpCodec.WriteAsync(_stream!, request, timeout.Token).ConfigureAwait(false);

            ModbusTcpAdu? response = await ModbusTcpCodec.ReadAsync(
                _stream!,
                timeout.Token).ConfigureAwait(false);
            if (response is null)
            {
                throw new IOException("The upstream device closed the connection before sending a response.");
            }

            ValidateResponse(request, response);
            return response;
        }
        catch (OperationCanceledException) when (
            !routeCancellationToken.IsCancellationRequested &&
            timeout.IsCancellationRequested)
        {
            UpstreamFailureKind kind = _stream is null
                ? UpstreamFailureKind.ConnectionUnavailable
                : UpstreamFailureKind.Timeout;
            Close();
            throw new UpstreamRequestException(
                kind,
                $"Upstream request for route '{routeName}' timed out.");
        }
        catch (SocketException exception)
        {
            UpstreamFailureKind kind = _stream is null
                ? UpstreamFailureKind.ConnectionUnavailable
                : UpstreamFailureKind.InvalidOrMissingResponse;
            Close();
            throw new UpstreamRequestException(
                kind,
                $"Upstream connection for route '{routeName}' failed.",
                exception);
        }
        catch (Exception exception) when (
            exception is IOException or ModbusProtocolException or ObjectDisposedException)
        {
            Close();
            throw new UpstreamRequestException(
                UpstreamFailureKind.InvalidOrMissingResponse,
                $"Upstream exchange for route '{routeName}' failed.",
                exception);
        }
    }

    public ValueTask DisposeAsync()
    {
        Close();
        return ValueTask.CompletedTask;
    }

    private async Task EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (_stream is not null)
        {
            return;
        }

        TcpClient client = new()
        {
            NoDelay = true
        };

        try
        {
            await client.ConnectAsync(options.Host, options.Port, cancellationToken).ConfigureAwait(false);
            _client = client;
            _stream = client.GetStream();
            logger.LogInformation(
                "Route {RouteName} connected upstream to {Host}:{Port}.",
                routeName,
                options.Host,
                options.Port);
        }
        catch (Exception exception) when (exception is SocketException or IOException)
        {
            client.Dispose();
            throw new UpstreamRequestException(
                UpstreamFailureKind.ConnectionUnavailable,
                $"Unable to connect route '{routeName}' to {options.Host}:{options.Port}.",
                exception);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static void ValidateResponse(ModbusTcpAdu request, ModbusTcpAdu response)
    {
        if (response.TransactionId != request.TransactionId)
        {
            throw new ModbusProtocolException(
                $"Upstream transaction identifier {response.TransactionId} does not match request {request.TransactionId}.");
        }

        if (response.UnitId != request.UnitId)
        {
            throw new ModbusProtocolException(
                $"Upstream unit identifier {response.UnitId} does not match request {request.UnitId}.");
        }

        byte expectedExceptionFunction = (byte)(request.FunctionCode | 0x80);
        if (response.FunctionCode != request.FunctionCode &&
            response.FunctionCode != expectedExceptionFunction)
        {
            throw new ModbusProtocolException(
                $"Upstream function {response.FunctionCode} does not match request function {request.FunctionCode}.");
        }
    }

    private void Close()
    {
        if (_client is null && _stream is null)
        {
            return;
        }

        _stream?.Dispose();
        _client?.Dispose();
        _stream = null;
        _client = null;
        logger.LogInformation("Route {RouteName} disconnected from upstream.", routeName);
    }
}

internal enum UpstreamFailureKind
{
    ConnectionUnavailable,
    Timeout,
    InvalidOrMissingResponse
}

internal sealed class UpstreamRequestException(
    UpstreamFailureKind kind,
    string message,
    Exception? innerException = null) : Exception(message, innerException)
{
    public UpstreamFailureKind Kind { get; } = kind;
}

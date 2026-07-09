using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Mitmi.Mux.Tests;

internal sealed class TestModbusTcpServer : IAsyncDisposable
{
    private readonly CancellationTokenSource _cancellation = new();
    private readonly ConcurrentBag<Task> _clientTasks = [];
    private readonly Func<TestModbusTcpRequest, CancellationToken, ValueTask<TestModbusTcpResponse>> _handler;
    private readonly TcpListener _listener;
    private readonly ConcurrentQueue<TestModbusTcpRequest> _requests = [];
    private readonly Task _acceptLoop;
    private int _acceptedConnections;

    private TestModbusTcpServer(
        Func<TestModbusTcpRequest, CancellationToken, ValueTask<TestModbusTcpResponse>> handler)
    {
        _handler = handler;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public int Port { get; }

    public int AcceptedConnections => Volatile.Read(ref _acceptedConnections);

    public IReadOnlyCollection<TestModbusTcpRequest> Requests => _requests.ToArray();

    public static TestModbusTcpServer Start(
        Func<TestModbusTcpRequest, CancellationToken, ValueTask<TestModbusTcpResponse>> handler)
    {
        return new TestModbusTcpServer(handler);
    }

    public static TestModbusTcpServer Start(
        Func<TestModbusTcpRequest, TestModbusTcpResponse> handler)
    {
        return new TestModbusTcpServer((request, _) => ValueTask.FromResult(handler(request)));
    }

    public async ValueTask DisposeAsync()
    {
        await _cancellation.CancelAsync().ConfigureAwait(false);
        _listener.Stop();

        await IgnoreExpectedShutdownAsync(_acceptLoop).ConfigureAwait(false);
        foreach (Task clientTask in _clientTasks)
        {
            await IgnoreExpectedShutdownAsync(clientTask).ConfigureAwait(false);
        }

        _cancellation.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cancellation.IsCancellationRequested)
        {
            TcpClient client = await _listener.AcceptTcpClientAsync(_cancellation.Token).ConfigureAwait(false);
            Interlocked.Increment(ref _acceptedConnections);
            _clientTasks.Add(Task.Run(() => HandleClientAsync(client, _cancellation.Token)));
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken cancellationToken)
    {
        await using NetworkStream stream = client.GetStream();
        using (client)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                byte[]? mbap = await ReadExactOrNullAsync(
                    stream,
                    7,
                    cancellationToken).ConfigureAwait(false);
                if (mbap is null)
                {
                    return;
                }

                ushort length = BinaryPrimitives.ReadUInt16BigEndian(mbap.AsSpan(4));
                if (length is < 2 or > 254)
                {
                    return;
                }

                byte[]? pdu = await ReadExactOrNullAsync(
                    stream,
                    length - 1,
                    cancellationToken).ConfigureAwait(false);
                if (pdu is null || pdu.Length != length - 1)
                {
                    return;
                }

                TestModbusTcpRequest request = new(
                    BinaryPrimitives.ReadUInt16BigEndian(mbap),
                    mbap[6],
                    pdu,
                    Stopwatch.GetTimestamp());
                _requests.Enqueue(request);

                TestModbusTcpResponse response = await _handler(
                    request,
                    cancellationToken).ConfigureAwait(false);
                if (response.Pdu is null)
                {
                    if (response.KeepConnectionOpen)
                    {
                        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
                    }

                    return;
                }

                byte[] responseBytes = BuildResponse(
                    response.TransactionId ?? request.TransactionId,
                    response.UnitId ?? request.UnitId,
                    response.Pdu);
                await stream.WriteAsync(responseBytes, cancellationToken).ConfigureAwait(false);

                if (!response.KeepConnectionOpen)
                {
                    return;
                }
            }
        }
    }

    private static byte[] BuildResponse(ushort transactionId, byte unitId, byte[] pdu)
    {
        byte[] response = new byte[7 + pdu.Length];
        BinaryPrimitives.WriteUInt16BigEndian(response, transactionId);
        BinaryPrimitives.WriteUInt16BigEndian(response.AsSpan(4), checked((ushort)(pdu.Length + 1)));
        response[6] = unitId;
        pdu.CopyTo(response, 7);
        return response;
    }

    private static async Task<byte[]?> ReadExactOrNullAsync(
        NetworkStream stream,
        int length,
        CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[length];
        int offset = 0;

        while (offset < length)
        {
            int read = await stream.ReadAsync(
                buffer.AsMemory(offset, length - offset),
                cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return offset == 0 ? null : buffer[..offset];
            }

            offset += read;
        }

        return buffer;
    }

    private static async Task IgnoreExpectedShutdownAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
        }
    }
}

internal sealed record TestModbusTcpRequest(
    ushort TransactionId,
    byte UnitId,
    byte[] Pdu,
    long ReceivedTimestamp);

internal sealed record TestModbusTcpResponse(
    byte[]? Pdu,
    bool KeepConnectionOpen = true,
    ushort? TransactionId = null,
    byte? UnitId = null)
{
    public static TestModbusTcpResponse HoldingRegister(ushort value)
    {
        return new TestModbusTcpResponse([3, 2, (byte)(value >> 8), (byte)value]);
    }

    public static TestModbusTcpResponse Echo(TestModbusTcpRequest request)
    {
        return new TestModbusTcpResponse(request.Pdu);
    }

    public static TestModbusTcpResponse NoResponse()
    {
        return new TestModbusTcpResponse(Pdu: null, KeepConnectionOpen: true);
    }
}

using System.Net.Sockets;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Mitmi.Mux.Modbus;

namespace Mitmi.Mux.Runtime;

internal sealed class ClientSession(
    string routeName,
    long sessionId,
    TcpClient client,
    ChannelWriter<RouteRequest> requestWriter,
    ILogger logger)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await using NetworkStream stream = client.GetStream();

        while (!cancellationToken.IsCancellationRequested)
        {
            ModbusTcpAdu? request;
            try
            {
                request = await ModbusTcpCodec.ReadAsync(stream, cancellationToken).ConfigureAwait(false);
            }
            catch (ModbusProtocolException exception)
            {
                logger.LogWarning(
                    exception,
                    "Route {RouteName} client session {SessionId} sent a malformed Modbus TCP frame.",
                    routeName,
                    sessionId);
                return;
            }

            if (request is null)
            {
                return;
            }

            RouteRequest queuedRequest = new(request);
            await requestWriter.WriteAsync(queuedRequest, cancellationToken).ConfigureAwait(false);
            ModbusTcpAdu response = await queuedRequest.Response.WaitAsync(cancellationToken).ConfigureAwait(false);
            await ModbusTcpCodec.WriteAsync(stream, response, cancellationToken).ConfigureAwait(false);
        }
    }
}


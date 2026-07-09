using Mitmi.Mux.Modbus;

namespace Mitmi.Mux.Runtime;

internal sealed class RouteRequest(ModbusTcpAdu request)
{
    private readonly TaskCompletionSource<ModbusTcpAdu> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ModbusTcpAdu Request { get; } = request;

    public Task<ModbusTcpAdu> Response => _completion.Task;

    public void Complete(ModbusTcpAdu response)
    {
        _completion.TrySetResult(response);
    }

    public void Cancel(CancellationToken cancellationToken)
    {
        _completion.TrySetCanceled(cancellationToken);
    }
}


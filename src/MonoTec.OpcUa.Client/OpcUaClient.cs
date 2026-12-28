using Opc.Ua;
using Opc.Ua.Client;

namespace MonoTec.OpcUa.Client;

/// <summary>Starts sessions for the endpoint registered with dependency injection.</summary>
public sealed class OpcUaClient
{
    private readonly Func<CancellationToken, Task<ManagedSession>> connect;
    private readonly TimeSpan timeout;

    internal OpcUaClient(Func<CancellationToken, Task<ManagedSession>> connect, TimeSpan timeout)
    {
        this.connect = connect;
        this.timeout = timeout;
    }

    /// <summary>Connects to the configured endpoint. The caller owns the returned session.</summary>
    public async Task<OpcUaClientSession> ConnectAsync(CancellationToken cancellationToken = default)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(timeout);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            ManagedSession session = await connect(budget.Token).ConfigureAwait(false);
            if (budget.IsCancellationRequested)
            {
                await session.DisposeAsync().ConfigureAwait(false);
                budget.Token.ThrowIfCancellationRequested();
            }

            return new OpcUaClientSession(session, timeout);
        }
        catch (ServiceResultException ex) when (budget.IsCancellationRequested)
        {
            throw new OperationCanceledException("The OPC UA connection was canceled.", ex, budget.Token);
        }
        catch (ServiceResultException ex)
        {
            throw new OpcUaOperationException("Connect", ex);
        }
    }
}

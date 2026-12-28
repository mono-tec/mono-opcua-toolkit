using Opc.Ua;
using Opc.Ua.Client;

namespace MonoTec.OpcUa.Client;

/// <summary>Owns a session and serializes requests with close and disposal.</summary>
public sealed class OpcUaClientSession : IAsyncDisposable
{
    private readonly ManagedSession session;
    private readonly TimeSpan timeout;
    private readonly SemaphoreSlim operations = new(1, 1);
    private bool closed;
    private bool disposed;

    internal OpcUaClientSession(ManagedSession session, TimeSpan timeout)
    {
        this.session = session;
        this.timeout = timeout;
    }

    /// <summary>Returns the forward hierarchical references directly below the specified node.</summary>
    public Task<IReadOnlyList<OpcUaBrowseReference>> BrowseAsync(
        string nodeId, CancellationToken cancellationToken = default) =>
        RunAsync<IReadOnlyList<OpcUaBrowseReference>>("Browse", async token =>
        {
            var browser = new Browser(session)
            {
                ReferenceTypeId = ReferenceTypeIds.HierarchicalReferences,
                BrowseDirection = BrowseDirection.Forward,
                IncludeSubtypes = true,
                ContinueUntilDone = true
            };

            var references = await browser.BrowseAsync(ResolveNodeId(nodeId), token).ConfigureAwait(false);
            var results = new List<OpcUaBrowseReference>();
            foreach (ReferenceDescription reference in references)
            {
                results.Add(new OpcUaBrowseReference(
                    reference.NodeId.ToString(), reference.DisplayName.ToString(), reference.NodeClass.ToString()));
            }

            return results.AsReadOnly();
        }, cancellationToken);

    /// <summary>Reads one Value attribute and preserves the item's status, even for a bad result.</summary>
    public async Task<OpcUaReadResult> ReadAsync(string nodeId, CancellationToken cancellationToken = default)
    {
        var results = await ReadManyAsync([nodeId], cancellationToken).ConfigureAwait(false);
        return results[0];
    }

    /// <summary>Reads Value attributes and returns the value and status of each node in request order.</summary>
    public Task<IReadOnlyList<OpcUaReadResult>> ReadManyAsync(
        IReadOnlyList<string> nodeIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(nodeIds);
        string[] batch = nodeIds.ToArray();
        if (batch.Length == 0)
        {
            throw new ArgumentException("At least one node is required.", nameof(nodeIds));
        }

        return RunAsync<IReadOnlyList<OpcUaReadResult>>("Read", async token =>
        {
            var nodes = new ReadValueId[batch.Length];
            for (int index = 0; index < batch.Length; index++)
            {
                nodes[index] = new ReadValueId { NodeId = ResolveNodeId(batch[index]), AttributeId = Attributes.Value };
            }

            ArrayOf<ReadValueId> request = nodes;
            ReadResponse response = await session.ReadAsync(null, 0, TimestampsToReturn.Both, request, token)
                .ConfigureAwait(false);
            ClientBase.ValidateResponse(response.Results, request);
            var results = new OpcUaReadResult[batch.Length];
            for (int index = 0; index < results.Length; index++)
            {
                DataValue value = response.Results[index];
                results[index] = new OpcUaReadResult(value.WrappedValue.AsBoxedObject(Variant.BoxingBehavior.Legacy),
                    new OpcUaStatus(value.StatusCode.Code),
                    value.SourceTimestamp == DateTimeUtc.MinValue ? null : value.SourceTimestamp.ToDateTime(),
                    value.ServerTimestamp == DateTimeUtc.MinValue ? null : value.ServerTimestamp.ToDateTime());
            }

            return Array.AsReadOnly(results);
        }, cancellationToken);
    }

    /// <summary>Writes one Value attribute and returns its item status.</summary>
    public async Task<OpcUaStatus> WriteAsync(OpcUaWriteRequest write, CancellationToken cancellationToken = default)
    {
        var results = await WriteAsync([write], cancellationToken).ConfigureAwait(false);
        return results[0];
    }

    /// <summary>Writes Value attributes and returns item statuses in request order.</summary>
    public Task<IReadOnlyList<OpcUaStatus>> WriteAsync(
        IReadOnlyList<OpcUaWriteRequest> writes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(writes);
        OpcUaWriteRequest[] batch = writes.ToArray();
        if (batch.Length == 0)
        {
            throw new ArgumentException("At least one write is required.", nameof(writes));
        }

        return RunAsync<IReadOnlyList<OpcUaStatus>>("Write", async token =>
        {
            var values = new WriteValue[batch.Length];
            for (int index = 0; index < batch.Length; index++)
            {
                OpcUaWriteRequest item = batch[index];
                ArgumentNullException.ThrowIfNull(item);
                values[index] = new WriteValue
                {
                    NodeId = ResolveNodeId(item.NodeId),
                    AttributeId = Attributes.Value,
                    Value = new DataValue(item.Value)
                };
            }

            ArrayOf<WriteValue> request = values;
            WriteResponse response = await session.WriteAsync(null, request, token).ConfigureAwait(false);
            ClientBase.ValidateResponse(response.Results, request);
            var results = new OpcUaStatus[batch.Length];
            for (int index = 0; index < results.Length; index++)
            {
                results[index] = new OpcUaStatus(response.Results[index].Code);
            }

            return Array.AsReadOnly(results);
        }, cancellationToken);
    }

    /// <summary>Ends the session and returns the server status. Dispose the session even if close fails.</summary>
    public Task<OpcUaStatus> CloseAsync(CancellationToken cancellationToken = default) =>
        RunAsync("Close", async token =>
        {
            closed = true;
            StatusCode status = await session.CloseAsync(5_000, true, token).ConfigureAwait(false);
            return new OpcUaStatus(status.Code);
        }, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await operations.WaitAsync().ConfigureAwait(false);
        try
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            await session.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            operations.Release();
        }
    }

    private NodeId ResolveNodeId(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ExpandedNodeId expanded;
        try
        {
            expanded = ExpandedNodeId.Parse(text);
        }
        catch (ServiceResultException ex)
        {
            throw new ArgumentException("Invalid OPC UA node identifier.", nameof(text), ex);
        }

        if (expanded.IsNull || expanded.ServerIndex != 0)
        {
            throw new ArgumentException("Use a node identifier on the connected server.", nameof(text));
        }

        NodeId node = ExpandedNodeId.ToNodeId(expanded, session.NamespaceUris, false);
        if (node.IsNull)
        {
            throw new ArgumentException("The node namespace is not present on the connected server.", nameof(text));
        }

        return node;
    }

    private async Task<T> RunAsync<T>(string operation, Func<CancellationToken, Task<T>> request,
        CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(timeout);
        await operations.WaitAsync(budget.Token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (closed)
            {
                throw new InvalidOperationException("The OPC UA session has been closed.");
            }

            budget.Token.ThrowIfCancellationRequested();
            return await request(budget.Token).ConfigureAwait(false);
        }
        catch (ServiceResultException ex) when (budget.IsCancellationRequested)
        {
            throw new OperationCanceledException($"OPC UA {operation} was canceled.", ex, budget.Token);
        }
        catch (ServiceResultException ex)
        {
            throw new OpcUaOperationException(operation, ex);
        }
        finally
        {
            operations.Release();
        }
    }
}

/// <summary>A direct Browse reference. A remote reference cannot be read through the current server.</summary>
public sealed record OpcUaBrowseReference(string NodeId, string DisplayName, string NodeClass);

/// <summary>A value in its SDK representation, with the item status and available timestamps.</summary>
public sealed record OpcUaReadResult(object? Value, OpcUaStatus Status, DateTime? SourceTimestamp, DateTime? ServerTimestamp);

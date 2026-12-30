using MonoTec.OpcUa.Client;

namespace MonoMaint.Plugin.MasterImport;

public sealed record MasterPlcState(bool Request, bool Complete, ushort Status);

public interface IMasterPlc
{
    Task<IMasterPlcSession> ConnectAsync(CancellationToken cancellationToken);
}

public interface IMasterPlcSession : IAsyncDisposable
{
    Task VerifyLayoutAsync(CancellationToken cancellationToken);
    Task<MasterPlcState> ReadStateAsync(CancellationToken cancellationToken);
    Task<ushort> ReadCountAsync(CancellationToken cancellationToken);
    Task WritePayloadAsync(string[] values, ushort count, CancellationToken cancellationToken);
    Task SetRequestAsync(bool value, CancellationToken cancellationToken);
    Task CloseAsync(CancellationToken cancellationToken);
}

internal sealed class OpcUaMasterPlc(OpcUaClient client, MasterTransferOptions nodes) : IMasterPlc
{
    public async Task<IMasterPlcSession> ConnectAsync(CancellationToken cancellationToken) =>
        new Session(await client.ConnectAsync(cancellationToken), nodes);

    private sealed class Session(OpcUaClientSession session, MasterTransferOptions nodes) : IMasterPlcSession
    {
        public async Task VerifyLayoutAsync(CancellationToken cancellationToken)
        {
            var meta = await session.ReadVariableMetadataAsync(nodes.ValuesNodeId, cancellationToken);
            RequireGood(meta.DataTypeStatus, "文字列配列の DataType");
            RequireGood(meta.ValueRankStatus, "文字列配列の ValueRank");
            RequireGood(meta.ArrayDimensionsStatus, "文字列配列の ArrayDimensions");
            if (meta.DataType != "String (i=12)" || meta.ValueRank != 1 ||
                meta.ArrayDimensions is not [CsvMasterReader.Capacity])
                throw new TransferProtocolException("転送先に OPC UA String の1次元1000要素配列が必要です。");
        }

        public async Task<MasterPlcState> ReadStateAsync(CancellationToken cancellationToken)
        {
            var values = await session.ReadManyAsync(
                [nodes.RequestNodeId, nodes.CompleteNodeId, nodes.StatusNodeId], cancellationToken);
            RequireGood(values[0].Status, "更新要求の読取");
            RequireGood(values[1].Status, "更新完了の読取");
            RequireGood(values[2].Status, "更新状態の読取");
            if (values[0].Value is not bool request || values[1].Value is not bool complete ||
                values[2].Value is not ushort status)
                throw new TransferProtocolException("PLC のハンドシェイク変数の型が一致しません。");

            return new(request, complete, status);
        }

        public async Task<ushort> ReadCountAsync(CancellationToken cancellationToken)
        {
            OpcUaReadResult result = await session.ReadAsync(nodes.CountNodeId, cancellationToken);
            RequireGood(result.Status, $"件数ノード {nodes.CountNodeId} の読み取り");
            if (result.Value is not ushort count)
                throw new TransferProtocolException($"件数ノード {nodes.CountNodeId} は OPC UA UInt16 で公開してください。");

            return count;
        }

        public async Task WritePayloadAsync(string[] values, ushort count, CancellationToken cancellationToken)
        {
            var results = await session.WriteAsync(
                [new(nodes.ValuesNodeId, values.AsSpan()), new(nodes.CountNodeId, count)], cancellationToken);
            if (results.Count != 2 || !results[0].IsGood || !results[1].IsGood)
            {
                string valueStatus = results.Count > 0 ? results[0].ToString() : "結果なし";
                string countStatus = results.Count > 1 ? results[1].ToString() : "結果なし";
                throw new TransferProtocolException($"データ書き込み失敗。配列: {valueStatus}、件数: {countStatus}（{nodes.CountNodeId}）。");
            }
        }

        public async Task SetRequestAsync(bool value, CancellationToken cancellationToken) =>
            RequireGood(await session.WriteAsync(new OpcUaWriteRequest(nodes.RequestNodeId, value), cancellationToken),
                value ? "更新要求 ON" : "更新要求 OFF");

        public async Task CloseAsync(CancellationToken cancellationToken) =>
            RequireGood(await session.CloseAsync(cancellationToken), "セッション切断");

        public ValueTask DisposeAsync() => session.DisposeAsync();

        private static void RequireGood(OpcUaStatus status, string operation)
        {
            if (!status.IsGood)
                throw new TransferProtocolException($"{operation}に失敗しました（{status}）。");
        }
    }
}

public sealed class TransferProtocolException(string message) : Exception(message);

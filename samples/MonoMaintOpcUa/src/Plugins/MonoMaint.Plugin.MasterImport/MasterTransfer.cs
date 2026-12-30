using Microsoft.Extensions.Logging;
using MonoTec.OpcUa.Client;

namespace MonoMaint.Plugin.MasterImport;

public sealed record MasterTransferResult(bool Succeeded, string Message, bool RequiresPlcCheck = false);

public sealed class MasterTransfer(IMasterPlc plc, ILogger<MasterTransfer> logger)
{
    private readonly SemaphoreSlim transferGate = new(1, 1);

    public async Task<MasterTransferResult> RunAsync(MasterDefinition master, CsvImportResult import,
        Action<string> reportProgress, CancellationToken stoppingToken)
    {
        if (!master.Enabled || !ReferenceEquals(master, import.Definition) || !import.IsValid)
            return new(false, "CSV の入力チェックに合格したデータを取り込んでください。");
        if (!transferGate.Wait(0))
            return new(false, "別の転送が実行中です。");

        bool requestMayBeSet = false;
        string stage = "接続";
        try
        {
            IReadOnlyList<MasterRow> rows = import.Rows;
            MasterOpcUaDefinition options = master.OpcUa;
            MasterArrayDefinition target = options.Arrays[0];
            int sourceColumn = master.SourceColumnIndex;

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
            CancellationToken ct = deadline.Token;
            logger.LogInformation("Master transfer started. Master: {MasterId}. Rows: {Rows}.", master.Id, rows.Count);
            reportProgress("PLC に接続しています。");
            await using IMasterPlcSession session = await plc.ConnectAsync(options, ct);
            logger.LogInformation("PLC connection established.");
            stage = "事前確認";
            reportProgress("PLC の待機状態・配列定義・件数ノードを確認しています。");
            MasterPlcState initial = await session.ReadStateAsync(ct);
            if (initial.Request || initial.Complete)
            {
                logger.LogWarning("Master transfer blocked by PLC handshake. Request: {Request}, Complete: {Complete}.",
                    initial.Request, initial.Complete);
                return new(false, "更新要求または更新完了が ON です。PLC の状態を確認してください。", true);
            }
            await session.VerifyLayoutAsync(ct);
            _ = await session.ReadCountAsync(ct);

            stage = "配列・件数の書き込み";
            reportProgress("配列と件数を書き込んでいます。");
            string[] payload = new string[target.Length];
            Array.Fill(payload, string.Empty);
            for (int index = 0; index < rows.Count; index++)
                payload[index] = rows[index].Cells[sourceColumn];
            await session.WritePayloadAsync(target.NodeId, options.CountNodeId, payload, (ushort)rows.Count, ct);

            stage = "件数の読み戻し";
            reportProgress("PLC に書き込んだ件数を確認しています。");
            ushort receivedCount = await session.ReadCountAsync(ct);
            if (receivedCount != rows.Count)
                throw new TransferProtocolException($"件数の読み戻しが一致しません（送信: {rows.Count}、受信: {receivedCount}）。");

            stage = "更新要求";
            MasterPlcState beforeRequest = await session.ReadStateAsync(ct);
            if (beforeRequest.Request || beforeRequest.Complete)
            {
                logger.LogWarning("PLC handshake changed before the update request. Request: {Request}, Complete: {Complete}.",
                    beforeRequest.Request, beforeRequest.Complete);
                return new(false, "転送中に PLC の待機状態が変化したため、更新要求を中止しました。", true);
            }

            requestMayBeSet = true;
            await session.SetRequestAsync(options.RequestNodeId, true, ct);
            stage = "PLC 処理待ち";
            reportProgress("PLC の更新完了を待っています。");
            MasterPlcState terminal = await WaitForCompleteAsync(session, expected: true, options.PollIntervalMilliseconds, ct);

            stage = "更新要求の解除";
            reportProgress("更新要求を解除し、PLC の待機復帰を確認しています。");
            await session.SetRequestAsync(options.RequestNodeId, false, ct);
            await WaitForCompleteAsync(session, expected: false, options.PollIntervalMilliseconds, ct);
            requestMayBeSet = false;

            stage = "切断";
            await session.CloseAsync(ct);
            logger.Log(terminal.Status == 2 ? LogLevel.Information : LogLevel.Warning,
                "Master transfer finished. Rows: {Rows}, PLC status: {Status}.", rows.Count, terminal.Status);
            return terminal.Status == 2
                ? new(true, $"{rows.Count}件の更新が完了しました。")
                : new(false, $"PLC の更新は成功しませんでした（更新状態: {terminal.Status}）。");
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("Master transfer canceled or timed out during {Stage}. PLC check required: {Check}", stage, requestMayBeSet);
            return new(false, $"{stage}でタイムアウトまたは中止しました。", requestMayBeSet);
        }
        catch (Exception ex)
        {
            string detail = ex switch
            {
                TransferProtocolException or OpcUaOperationException or OpcUaEndpointSelectionException => ex.Message,
                _ => $"通信または実行エラー（{ex.GetType().Name}）。"
            };
            logger.LogWarning("Master transfer failed during {Stage}: {Detail}. PLC check required: {Check}",
                stage, detail, requestMayBeSet);
            return new(false, $"{stage}: {detail}", requestMayBeSet);
        }
        finally
        {
            transferGate.Release();
        }
    }

    private async Task<MasterPlcState> WaitForCompleteAsync(IMasterPlcSession session, bool expected, int pollIntervalMilliseconds, CancellationToken ct)
    {
        while (true)
        {
            MasterPlcState state = await session.ReadStateAsync(ct);
            if (state.Request != expected)
                throw new TransferProtocolException("PLC の更新要求が想定外の状態に変化しました。");
            if (state.Complete == expected)
                return state;
            await Task.Delay(pollIntervalMilliseconds, ct);
        }
    }
}

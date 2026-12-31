using MonoTec.OpcUa.Client;
using Serilog;

namespace PcStatusMonitor;

public static class PcStatusDelivery
{
    public static async Task RunAsync(OpcUaClient client, AppSettings settings, PcStatusPayload payload,
        string pkiRoot, CancellationToken token)
    {
        string security = $"{settings.Connection.EffectiveSecurityMode} / {settings.Connection.EffectiveSecurityPolicy} / "+
            settings.Connection.AuthenticationMode;
        Log.Information("Opening OPC UA session with security {Security} and PKI folder {PkiDirectory}.", security, pkiRoot);
        OpcUaClientSession openSession;
        try
        {
            openSession = await client.ConnectAsync(token);
        }
        catch (OpcUaEndpointSelectionException ex)
        {
            throw new DeliveryException(ex.Message, ex);
        }
        catch (InvalidOperationException ex)
        {
            throw new DeliveryException($"OPC UA session open failed ({security}). Check the OPC UA client configuration and PKI directory.", ex);
        }

        await using OpcUaClientSession session = openSession;
        Log.Information("OPC UA session opened.");
        try
        {
            await Delivery.SendAsync(new OpcUaPcTransport(session, settings.Nodes), payload.DateTime, payload.Words, token,
                (operation, status) =>
                {
                    var level = status.IsGood ? Serilog.Events.LogEventLevel.Information : Serilog.Events.LogEventLevel.Warning;
                    Log.Write(level, "OPC UA {Operation} returned {Status} (0x{StatusCode:X8}).",
                        operation, status.ToString(), status.Code);
                });
            Log.Information("Payload accepted and heartbeat updated.");
        }
        finally
        {
            // Give cleanup its own short budget even if the send budget has expired.
            using var closeBudget = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            try
            {
                OpcUaStatus close = await session.CloseAsync(closeBudget.Token);
                if (close.IsGood) Log.Information("OPC UA session closed (0x{StatusCode:X8}).", close.Code);
                else Log.Warning("Session close returned {Status} (0x{StatusCode:X8}).", close.ToString(), close.Code);
            }
            catch (Exception ex) when (ex is OpcUaOperationException or OperationCanceledException)
            {
                Log.Warning("Session close failed ({ErrorType}).", ex.GetType().Name);
            }
        }
    }
}

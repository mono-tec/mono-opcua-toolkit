using System.Diagnostics;
using MonoTec.OpcUa.Client;

namespace ReadWriteVariables;

internal sealed class StepLog(TextWriter output)
{
    public void Line(string text) => output.WriteLine(text);

    public async Task<T> RunAsync<T>(string step, Func<Task<T>> action)
    {
        // 通信手順ごとに計測し、失敗した処理を特定できるようにする。
        var elapsed = Stopwatch.StartNew();
        Line($"START {step}");
        try
        {
            T result = await action();
            Line($"END {step}: completed ({elapsed.ElapsedMilliseconds} ms)");
            return result;
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
        {
            Line($"END {step}: timed out or canceled ({elapsed.ElapsedMilliseconds} ms)");
            throw;
        }
        catch (OpcUaOperationException ex)
        {
            Line($"END {step}: {ex.Status} (0x{ex.Status.Code:X8}, {elapsed.ElapsedMilliseconds} ms)");
            throw;
        }
        catch
        {
            Line($"END {step}: failed ({elapsed.ElapsedMilliseconds} ms)");
            throw;
        }
    }

    public void Status(string name, OpcUaStatus status, object? value = null)
    {
        string formatted = value is ushort[] words ? "[" + string.Join(", ", words) + "]" : value is string[] strings ? $"String[{strings.Length}]" : value?.ToString() ?? "—";
        Line($"  {name}: {status} (0x{status.Code:X8}), value={formatted}");
    }
}

namespace MonoMaint.Plugin.MasterImport;

public sealed record MasterTransferOptions
{
    public required string ValuesNodeId { get; init; }
    public required string CountNodeId { get; init; }
    public required string RequestNodeId { get; init; }
    public required string CompleteNodeId { get; init; }
    public required string StatusNodeId { get; init; }
    public int TimeoutSeconds { get; init; } = 60;
    public int PollIntervalMilliseconds { get; init; } = 250;

    public void Validate()
    {
        string[] nodes = [ValuesNodeId, CountNodeId, RequestNodeId, CompleteNodeId, StatusNodeId];
        if (nodes.Any(string.IsNullOrWhiteSpace) || nodes.Distinct(StringComparer.Ordinal).Count() != nodes.Length)
            throw new ArgumentException("マスタ転送には異なる5つの NodeId が必要です。");
        if (TimeoutSeconds is < 5 or > 300 || PollIntervalMilliseconds is < 100 or > 5000)
            throw new ArgumentException("転送タイムアウトは5～300秒、ポーリング間隔は100～5000ミリ秒で指定してください。");
    }
}

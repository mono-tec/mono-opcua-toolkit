using Opc.Ua;

namespace MonoMaint.Plugin.MasterImport;

public sealed record MasterDefinition
{
    public string Id { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Description { get; init; } = "";
    public bool Enabled { get; init; } = true;
    public CsvMasterDefinition Csv { get; init; } = new();
    public MasterMapping[] Mapping { get; init; } = [];
    public MasterOpcUaDefinition OpcUa { get; init; } = new();

    internal int FindColumn(string? name) =>
        Array.FindIndex(Csv.Columns, column => string.Equals(column.Name, name, StringComparison.Ordinal));

    internal int SourceColumnIndex => FindColumn(Mapping[0].SourceColumn);

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(DisplayName))
            throw Invalid("DisplayName", "表示名を指定してください。");
        if (Csv is null || Csv.Encoding != "UTF-8" || Csv.MaxRows is < 1 or > CsvMasterReader.Capacity)
            throw Invalid("Csv", $"文字コードは UTF-8、最大件数は 1～{CsvMasterReader.Capacity} です。");
        if (Csv.Columns is not { Length: > 0 } ||
            Csv.Columns.Any(column => column is null || string.IsNullOrWhiteSpace(column.Name)) ||
            Csv.Columns.Select(column => column.Name).Distinct(StringComparer.Ordinal).Count() != Csv.Columns.Length)
            throw Invalid("Csv.Columns", "重複しない列名を指定してください。");

        foreach (CsvMasterColumn column in Csv.Columns)
        {
            bool valid = column.Type switch
            {
                "String" => column.MaxLength is null or > 0 && column.Min is null && column.Max is null &&
                    column.Validation is null or "AsciiAlphanumeric",
                "Integer" => column.MaxLength is null && column.Validation is null &&
                    (column.Min is null || column.Max is null || column.Min <= column.Max),
                _ => false
            };
            if (!valid)
                throw Invalid($"Csv.Columns.{column.Name}", "列の型または検証条件が無効です。");
        }

        if (Csv.RowOrder is null)
            throw Invalid("Csv.RowOrder", "行順を指定してください。");
        if (Csv.RowOrder.Mode == "ContiguousSequence")
        {
            int index = FindColumn(Csv.RowOrder.Column);
            if (index < 0 || Csv.Columns[index] is not { Type: "Integer", Required: true })
                throw Invalid("Csv.RowOrder.Column", "連番には必須の Integer 列を指定してください。");
        }
        else if (Csv.RowOrder is not { Mode: "FileOrder", Column: null })
        {
            throw Invalid("Csv.RowOrder", "FileOrder または ContiguousSequence を指定してください。");
        }

        if (OpcUa is null || OpcUa.Arrays is not [{ DataType: "String" } target] ||
            string.IsNullOrWhiteSpace(target.Id) || target.Length < Csv.MaxRows ||
            target.Length > CsvMasterReader.Capacity || target.ElementMaxLength < 1)
            throw Invalid("OpcUa.Arrays", "取込上限以上の長さと要素最大文字数を持つ String 配列を1つ指定してください。");

        string[] nodes = [target.NodeId, OpcUa.CountNodeId, OpcUa.RequestNodeId, OpcUa.CompleteNodeId, OpcUa.StatusNodeId];
        var identifiers = new HashSet<ExpandedNodeId>();
        foreach (string node in nodes)
        {
            if (string.IsNullOrWhiteSpace(node))
                throw Invalid("OpcUa", "配列・件数・更新要求・更新完了・更新状態の NodeId を指定してください。");
            try
            {
                ExpandedNodeId id = ExpandedNodeId.Parse(node);
                if (id.IsNull || id.ServerIndex != 0 || !identifiers.Add(id))
                    throw Invalid("OpcUa", "接続先サーバー内の異なる NodeId を指定してください。");
            }
            catch (ServiceResultException)
            {
                throw Invalid("OpcUa", $"NodeId '{node}' の形式が無効です。");
            }
        }
        if (OpcUa.TimeoutSeconds is < 5 or > 300 || OpcUa.PollIntervalMilliseconds is < 100 or > 5000)
            throw Invalid("OpcUa", "タイムアウトは5～300秒、ポーリング間隔は100～5000ミリ秒です。");

        if (Mapping is not [{ Conversion: "Identity", Placement: "Sequential" } mapping] || mapping.TargetArray != target.Id)
            throw Invalid("Mapping", "String 配列への Identity / Sequential のマッピングを1つ指定してください。");
        int source = FindColumn(mapping.SourceColumn);
        if (source < 0 || Csv.Columns[source] is not { Type: "String", Required: true })
            throw Invalid("Mapping.SourceColumn", "転送元には必須の String 列を指定してください。");
    }

    private InvalidOperationException Invalid(string path, string reason) =>
        new($"Plugins:MasterImport のマスタ '{Id}' ({path}): {reason}");
}

public sealed record CsvMasterDefinition
{
    public bool HasHeader { get; init; } = true;
    public string Encoding { get; init; } = "";
    public int MaxRows { get; init; }
    public CsvMasterColumn[] Columns { get; init; } = [];
    public CsvRowOrder RowOrder { get; init; } = new();
}

public sealed record CsvMasterColumn
{
    public string Name { get; init; } = "";
    public string Type { get; init; } = "";
    public bool Required { get; init; }
    public int? MaxLength { get; init; }
    public int? Min { get; init; }
    public int? Max { get; init; }
    public string? Validation { get; init; }
}

public sealed record CsvRowOrder
{
    public string Mode { get; init; } = "FileOrder";
    public string? Column { get; init; }
}

public sealed record MasterMapping
{
    public string SourceColumn { get; init; } = "";
    public string TargetArray { get; init; } = "";
    public string Conversion { get; init; } = "";
    public string Placement { get; init; } = "";
}

public sealed record MasterOpcUaDefinition
{
    public MasterArrayDefinition[] Arrays { get; init; } = [];
    public string CountNodeId { get; init; } = "";
    public string RequestNodeId { get; init; } = "";
    public string CompleteNodeId { get; init; } = "";
    public string StatusNodeId { get; init; } = "";
    public int TimeoutSeconds { get; init; } = 60;
    public int PollIntervalMilliseconds { get; init; } = 250;
}

public sealed record MasterArrayDefinition
{
    public string Id { get; init; } = "";
    public string NodeId { get; init; } = "";
    public string DataType { get; init; } = "";
    public int Length { get; init; }
    public int ElementMaxLength { get; init; }
}
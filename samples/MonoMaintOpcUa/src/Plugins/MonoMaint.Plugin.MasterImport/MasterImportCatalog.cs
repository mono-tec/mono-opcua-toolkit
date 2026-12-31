using Microsoft.Extensions.Configuration;

namespace MonoMaint.Plugin.MasterImport;

internal sealed class MasterImportCatalog
{
    public IReadOnlyList<MasterDefinition> Masters { get; }

    private MasterImportCatalog(IReadOnlyList<MasterDefinition> masters) => Masters = masters;

    public static MasterImportCatalog Load(IConfigurationSection section)
    {
        IConfigurationSection masters = section.GetSection("Masters");
        MasterDefinition[] definitions;
        if (section.GetChildren().Any(child => child.Key.Equals("Masters", StringComparison.OrdinalIgnoreCase)))
        {
            IConfigurationSection[] entries = masters.GetChildren().ToArray();
            if (!string.IsNullOrEmpty(masters.Value) ||
                entries.Where((child, index) => child.Key != index.ToString(System.Globalization.CultureInfo.InvariantCulture)).Any())
                throw new InvalidOperationException("Plugins:MasterImport:Masters は配列で指定してください。");

            definitions = masters.Get<MasterDefinition[]>(options => options.ErrorOnUnknownConfiguration = true) ?? [];
            if (definitions.Length != entries.Length)
                throw new InvalidOperationException("Plugins:MasterImport:Masters に空のマスタ定義があります。");
        }
        else
        {
            definitions = [LoadLegacy(section)];
        }

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (MasterDefinition definition in definitions)
        {
            if (definition is null || string.IsNullOrWhiteSpace(definition.Id) ||
                definition.Id != definition.Id.Trim() || !ids.Add(definition.Id))
                throw new InvalidOperationException("Plugins:MasterImport:Masters のマスタ ID が空、または重複しています。");

            if (definition.Enabled)
                definition.Validate();
        }

        return new MasterImportCatalog(Array.AsReadOnly(definitions.Where(master => master.Enabled).ToArray()));
    }

    private static MasterDefinition LoadLegacy(IConfigurationSection section) => new()
    {
        Id = "sample",
        DisplayName = "Sample Master",
        Description = "Transfer values to the PLC in No order.",
        Enabled = true,
        Csv = new()
        {
            HasHeader = true,
            Encoding = "UTF-8",
            MaxRows = CsvMasterReader.Capacity,
            Columns =
            [
                new() { Name = "No", Type = "Integer", Required = true, Min = 1, Max = CsvMasterReader.Capacity },
                new() { Name = "Value", Type = "String", Required = true, MaxLength = 5, Validation = "AsciiAlphanumeric" }
            ],
            RowOrder = new() { Mode = "ContiguousSequence", Column = "No" }
        },
        Mapping = [new() { SourceColumn = "Value", TargetArray = "values", Conversion = "Identity", Placement = "Sequential" }],
        OpcUa = new()
        {
            Arrays = [new() { Id = "values", DataType = "String", Length = CsvMasterReader.Capacity, ElementMaxLength = 5,
                NodeId = section["ValuesNodeId"] ?? "" }],
            CountNodeId = section["CountNodeId"] ?? "",
            RequestNodeId = section["RequestNodeId"] ?? "",
            CompleteNodeId = section["CompleteNodeId"] ?? "",
            StatusNodeId = section["StatusNodeId"] ?? "",
            TimeoutSeconds = section.GetValue("TimeoutSeconds", 60),
            PollIntervalMilliseconds = section.GetValue("PollIntervalMilliseconds", 250)
        }
    };
}
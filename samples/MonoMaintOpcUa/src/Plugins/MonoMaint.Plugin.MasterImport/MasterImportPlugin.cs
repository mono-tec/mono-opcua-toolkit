using Microsoft.Extensions.DependencyInjection;
using MonoMaint.Abstractions;
using Microsoft.Extensions.Configuration;

namespace MonoMaint.Plugin.MasterImport;

public sealed class MasterImportPlugin : PluginBase<MasterImportPlugin>
{
    protected override string Name => "CSV マスタ取り込み";
    protected override string Description => "マスタデータを確認して PLC へ転送します。";
    protected override PluginIcon Icon => PluginIcon.Plugin;

    public static void Register(IServiceCollection services, IConfiguration configuration)
    {
        var transfer = configuration.GetRequiredSection("Plugins:MasterImport").Get<MasterTransferOptions>()
            ?? throw new InvalidOperationException("Plugins:MasterImport を設定してください。");
        transfer.Validate();
        var preview = new MasterPreviewOptions(configuration.GetValue("Plugins:MasterImport:PreviewRowLimit", 5));
        services.AddSingleton(preview);
        services.AddSingleton(transfer);
        services.AddSingleton<CsvMasterReader>();
        services.AddSingleton<IMasterPlc, OpcUaMasterPlc>();
        services.AddSingleton<MasterTransfer>();
    }
}

internal sealed record MasterPreviewOptions
{
    public int RowLimit { get; }

    public MasterPreviewOptions(int rowLimit)
    {
        if (rowLimit is < 1 or > CsvMasterReader.Capacity)
            throw new ArgumentOutOfRangeException(nameof(rowLimit),
                $"PreviewRowLimit は 1～{CsvMasterReader.Capacity} の範囲で設定してください。");

        RowLimit = rowLimit;
    }
}

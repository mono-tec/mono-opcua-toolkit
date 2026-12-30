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
        services.AddSingleton(transfer);
        services.AddSingleton<CsvMasterReader>();
        services.AddSingleton<IMasterPlc, OpcUaMasterPlc>();
        services.AddSingleton<MasterTransfer>();
    }
}

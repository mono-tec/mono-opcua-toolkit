using Microsoft.AspNetCore.Components.Forms;

namespace MonoMaint.Plugin.MasterImport;

internal sealed class MasterImportPageState(MasterImportCatalog catalog)
{
    public MasterDefinition? Selected { get; private set; } = catalog.Masters.Count == 1 ? catalog.Masters[0] : null;
    public IBrowserFile? File { get; private set; }
    public CsvImportResult? Import { get; set; }
    public MasterTransferResult? Result { get; set; }
    public bool Importing { get; set; }
    public bool Transferring { get; set; }
    public string Progress { get; set; } = "";
    public bool Busy => Importing || Transferring;

    public void Select(string? id)
    {
        if (Busy)
            return;

        MasterDefinition? next = catalog.Masters.FirstOrDefault(master => master.Id == id);
        if ((next is null && !string.IsNullOrEmpty(id)) || next == Selected)
            return;

        Selected = next;
        File = null;
        Import = null;
        Result = null;
        Progress = "";
    }

    public void ChooseFile(IBrowserFile file)
    {
        if (Busy || Selected is null)
            return;

        File = file;
        Import = null;
        Result = null;
    }
}
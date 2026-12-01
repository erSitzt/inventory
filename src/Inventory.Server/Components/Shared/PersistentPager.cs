using Inventory.Server.Services;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace Inventory.Server.Components.Shared;

/// <summary>Pager, der die gewählten Zeilen pro Seite je Tabelle (<see cref="Key"/>) im Browser merkt.</summary>
public sealed class PersistentPager<T> : MudDataGridPager<T>
{
    [Parameter, EditorRequired] public string Key { get; set; } = "";

    [Inject] private ViewSettings Settings { get; set; } = default!;

    private int? _saved;

    private string StorageKey => $"{Key}:rowsPerPage";

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await base.OnAfterRenderAsync(firstRender);
        if (!firstRender || DataGrid is null)
            return;
        _saved = await Settings.GetAsync<int?>(StorageKey);
        if (_saved is { } size && PageSizeOptions.Contains(size) && size != DataGrid.RowsPerPage)
            await DataGrid.SetRowsPerPageAsync(size, true);
        _saved = DataGrid.RowsPerPage;
        DataGrid.PagerStateHasChangedEvent += SaveIfChanged;
    }

    private void SaveIfChanged()
    {
        if (DataGrid is null || DataGrid.RowsPerPage == _saved)
            return;
        _saved = DataGrid.RowsPerPage;
        _ = Settings.SetAsync(StorageKey, _saved);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && DataGrid is not null)
            DataGrid.PagerStateHasChangedEvent -= SaveIfChanged;
        base.Dispose(disposing);
    }
}

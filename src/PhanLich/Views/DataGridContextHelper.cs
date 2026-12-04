using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PhanLich.Views;

public static class DataGridContextHelper
{
    public static void SelectRowUnderMouse(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DataGrid grid) return;
        var dep = e.OriginalSource as DependencyObject;
        while (dep is not null and not DataGridRow)
            dep = VisualTreeHelper.GetParent(dep);

        if (dep is DataGridRow row && !row.IsSelected)
        {
            grid.SelectedItems.Clear();
            row.IsSelected = true;
            row.Focus();
        }
    }

    public static void CopyToClipboard(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        try { Clipboard.SetText(text); }
        catch { /* ignore clipboard contention */ }
    }

    public static void AutoFitColumns(DataGrid? grid)
    {
        if (grid is null) return;
        foreach (var col in grid.Columns)
        {
            col.Width = new DataGridLength(1, DataGridLengthUnitType.Auto);
        }
        grid.UpdateLayout();
    }
}

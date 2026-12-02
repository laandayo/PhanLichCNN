using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PhanLich.Models;

namespace PhanLich.Views.Dialogs;

public sealed class SelectableSheetItem : INotifyPropertyChanged
{
    private bool _isSelected;

    public required ExcelSheetInspection Inspection { get; init; }
    public string SheetName => Inspection.SheetName;
    public bool IsMatchingFormat => Inspection.IsMatchingFormat;
    public string DisplaySummary => Inspection.DisplaySummary;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public partial class SheetPickerWindow : Window
{
    private readonly List<SelectableSheetItem> _items;

    public IReadOnlyList<string> SelectedSheetNames { get; private set; } = [];

    public SheetPickerWindow(
        string filePath,
        IReadOnlyList<ExcelSheetInspection> sheets,
        IReadOnlyCollection<string>? previouslySelected = null,
        string? subtitleOverride = null)
    {
        InitializeComponent();
        DialogTitleText.Text = $"Chọn Sheet trong file: {Path.GetFileName(filePath)} ({sheets.Count} sheet)";
        if (!string.IsNullOrWhiteSpace(subtitleOverride))
            DialogSubText.Text = subtitleOverride;

        var prevSet = previouslySelected is { Count: > 0 }
            ? new HashSet<string>(previouslySelected, StringComparer.OrdinalIgnoreCase)
            : null;

        _items = sheets.Select(s => new SelectableSheetItem
        {
            Inspection = s,
            IsSelected = prevSet is not null && prevSet.Contains(s.SheetName)
        }).ToList();

        if (_items.All(i => !i.IsSelected))
        {
            var firstPreferred = _items.FirstOrDefault(i => i.Inspection.IsVisible && i.IsMatchingFormat)
                                 ?? _items.FirstOrDefault(i => i.IsMatchingFormat)
                                 ?? _items.FirstOrDefault(i => i.Inspection.IsVisible)
                                 ?? _items.FirstOrDefault();
            if (firstPreferred is not null)
            {
                firstPreferred.IsSelected = true;
                SheetsGrid.SelectedItem = firstPreferred;
            }
        }

        SheetsGrid.ItemsSource = _items;
    }

    private void SheetsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SheetsGrid.SelectedItem is SelectableSheetItem clicked)
        {
            SelectedSheetNames = [clicked.SheetName];
            DialogResult = true;
        }
    }

    private void SelectValidSheets_Click(object sender, RoutedEventArgs e)
    {
        SheetsGrid.CommitEdit(DataGridEditingUnit.Row, true);
        foreach (var item in _items)
            item.IsSelected = item.IsMatchingFormat;
    }

    private void ClearSelection_Click(object sender, RoutedEventArgs e)
    {
        SheetsGrid.CommitEdit(DataGridEditingUnit.Row, true);
        foreach (var item in _items)
            item.IsSelected = false;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        SheetsGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var checkedNames = _items.Where(i => i.IsSelected).Select(i => i.SheetName).ToList();
        if (checkedNames.Count == 0 && SheetsGrid.SelectedItem is SelectableSheetItem highlighted)
        {
            checkedNames.Add(highlighted.SheetName);
        }

        if (checkedNames.Count == 0)
        {
            MessageBox.Show(this, "Hãy tích chọn hoặc bôi chọn ít nhất 1 Sheet để nạp.", "Chọn Sheet", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SelectedSheetNames = checkedNames;
        DialogResult = true;
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PhanLich.Models;

namespace PhanLich.Views.Dialogs;

public partial class DvhcPickerWindow : Window
{
    private sealed record IndexedDvhcEntry(DvhcItem Item, string SearchKey);

    private readonly List<IndexedDvhcEntry> _allEntries;
    private readonly List<ProvinceOption> _provinceOptions;
    private bool _suppressEvents;

    public DvhcItem? SelectedDvhc { get; private set; }
    public bool ApplyToSameRawAddress => ApplySameAddressCheck.IsChecked == true;

    public DvhcPickerWindow(
        StudentAdmissionPreviewRow row,
        IReadOnlyList<DvhcItem> catalog,
        IReadOnlyList<ProvinceOption> provinces)
    {
        InitializeComponent();

        StudentHeaderText.Text = $"Chọn Đơn vị hành chính 2 cấp — Học viên: {row.HoVaTen}";
        RawAddressHintText.Text = string.IsNullOrWhiteSpace(row.ExcelAddressRaw)
            ? "Địa chỉ gốc trong Excel: (Đang trống)"
            : $"Địa chỉ gốc trong Excel: \"{row.ExcelAddressRaw}\"";

        _allEntries = catalog
            .Select(i => new IndexedDvhcEntry(
                i,
                $"{i.MaDvhc} {i.MaDVQL} {DvhcMatcher.NormalizeSearchText(i.DisplayLabel)} {DvhcMatcher.NormalizeSearchText(i.TenDvhc)}"))
            .ToList();

        _provinceOptions = [new ProvinceOption(string.Empty, "(Tất cả Tỉnh / Thành phố)"), .. provinces];

        _suppressEvents = true;
        try
        {
            ProvinceFilterBox.ItemsSource = _provinceOptions;
            ProvinceFilterBox.DisplayMemberPath = nameof(ProvinceOption.DisplayLabel);
            ProvinceFilterBox.SelectedIndex = 0;

            // Pre-select province if current row or raw address hints at a known province
            if (row.MatchedDvhc is not null)
            {
                var pMatch = _provinceOptions.FirstOrDefault(p =>
                    string.Equals(p.MaDVQL, row.MatchedDvhc.MaDVQL, StringComparison.OrdinalIgnoreCase));
                if (pMatch is not null)
                    ProvinceFilterBox.SelectedItem = pMatch;
            }
            else if (!string.IsNullOrWhiteSpace(row.ExcelAddressRaw))
            {
                var provGuess = DvhcMatcher.NormalizeSearchText(DvhcMatcher.ExtractCleanProvinceName(row.ExcelAddressRaw));
                if (!string.IsNullOrWhiteSpace(provGuess))
                {
                    var pMatch = _provinceOptions.FirstOrDefault(p =>
                        !string.IsNullOrEmpty(p.MaDVQL) &&
                        DvhcMatcher.NormalizeSearchText(p.ProvinceName) == provGuess);
                    if (pMatch is not null)
                        ProvinceFilterBox.SelectedItem = pMatch;
                }

                // Pre-fill ward keyword from first/second-last comma part for instant lookup
                var parts = row.ExcelAddressRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (parts.Length >= 2)
                    SearchDvhcBox.Text = parts[^2];
            }
        }
        finally
        {
            _suppressEvents = false;
        }

        RefreshFilter(row.MatchedDvhc);
        Loaded += (_, _) => SearchDvhcBox.Focus();
    }

    private void RefreshFilter(DvhcItem? preselect = null)
    {
        var selectedProvince = (ProvinceFilterBox.SelectedItem as ProvinceOption)?.MaDVQL ?? string.Empty;
        var keywordNorm = DvhcMatcher.NormalizeSearchText(SearchDvhcBox.Text);
        var tokens = keywordNorm.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        IEnumerable<IndexedDvhcEntry> query = _allEntries;

        if (!string.IsNullOrWhiteSpace(selectedProvince))
        {
            query = query.Where(e => string.Equals(e.Item.MaDVQL, selectedProvince, StringComparison.OrdinalIgnoreCase));
        }

        if (tokens.Length > 0)
        {
            query = query.Where(e => tokens.All(t => e.SearchKey.Contains(t, StringComparison.Ordinal)));
        }

        var list = query.Select(e => e.Item).ToList();
        // If pre-filled ward keyword had a typo and returned 0 rows, relax to province-only so user immediately sees all wards of that province
        if (list.Count == 0 && tokens.Length > 0 && preselect is null && !IsLoaded)
        {
            SearchDvhcBox.Text = string.Empty;
            list = (string.IsNullOrWhiteSpace(selectedProvince)
                ? _allEntries
                : _allEntries.Where(e => string.Equals(e.Item.MaDVQL, selectedProvince, StringComparison.OrdinalIgnoreCase)))
                .Select(e => e.Item)
                .ToList();
        }

        DvhcGrid.ItemsSource = list;
        ResultCountText.Text = $"{list.Count:N0} đơn vị";

        if (preselect is not null)
        {
            var match = list.FirstOrDefault(i => i.CompositeKey.Equals(preselect.CompositeKey, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                DvhcGrid.SelectedItem = match;
                DvhcGrid.ScrollIntoView(match);
            }
        }
        else if (list.Count > 0)
        {
            DvhcGrid.SelectedIndex = 0;
        }
    }

    private void ProvinceFilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents) return;
        RefreshFilter();
    }

    private void SearchDvhcBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressEvents) return;
        RefreshFilter();
    }

    private void DvhcGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DvhcGrid.SelectedItem is DvhcItem item)
        {
            SelectedDvhc = item;
            DialogResult = true;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (DvhcGrid.SelectedItem is not DvhcItem item)
        {
            MessageBox.Show(this, "Hãy chọn 1 Đơn vị hành chính trong bảng.", "Chọn ĐVHC", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SelectedDvhc = item;
        DialogResult = true;
    }
}

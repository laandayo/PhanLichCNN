using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PhanLich.Models;
using PhanLich.ViewModels;

namespace PhanLich.Views.Dialogs;

public sealed record ExportSttIndexedRow(int ExportStt, TuitionReconciliationPreviewRow Row);

public partial class TuitionExportPreviewWindow : Window
{
    private readonly TuitionReconciliationViewModel _vm;
    private readonly IReadOnlyList<TuitionReconciliationPreviewRow> _rows;
    private readonly string _defaultFileName;

    public string? SavedFilePath { get; private set; }

    public TuitionExportPreviewWindow(
        TuitionReconciliationViewModel vm,
        IReadOnlyList<TuitionReconciliationPreviewRow> rowsToExport,
        string courseCodeLabel)
    {
        InitializeComponent();
        _vm = vm;
        _rows = rowsToExport;
        _defaultFileName = $"DanhSachHocVien_{SanitizeFilePart(courseCodeLabel)}_{DateTime.Now:yyyyMMdd}.xlsx";

        PreviewTitleText.Text = $"XEM TRƯỚC FILE EXCEL MẪU — KHÓA {courseCodeLabel} ({_rows.Count} HỌC VIÊN)";
        RowCountHintText.Text = $"Tổng số dòng sẽ xuất: {_rows.Count} học viên · Cột Số CMND/ HC, SĐT và Mã đăng ký sẽ giữ nguyên số 0 ở đầu.";

        var indexed = _rows.Select((r, idx) => new ExportSttIndexedRow(idx + 1, r)).ToList();
        ExportPreviewGrid.ItemsSource = indexed;
    }

    private void IncludeSttCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (ColStt is null) return;
        ColStt.Visibility = IncludeSttCheck.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void SaveExcel_Click(object sender, RoutedEventArgs e)
    {
        ExportPreviewGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        ExportPreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);

        var dlg = new SaveFileDialog
        {
            Title = "Tải xuống / Lưu File Excel Danh sách Học viên",
            Filter = "Excel Workbook (*.xlsx)|*.xlsx",
            FileName = _defaultFileName
        };
        if (dlg.ShowDialog(this) != true)
            return;

        try
        {
            var includeStt = IncludeSttCheck.IsChecked == true;
            var includeDetail = IncludeDetailSheetCheck.IsChecked == true;
            _vm.ExportStandardExcel(dlg.FileName, _rows, includeStt, includeDetail);
            SavedFilePath = dlg.FileName;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không thể lưu file Excel: {ex.Message}", "Lỗi xuất Excel", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string SanitizeFilePart(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "KhoaHoc";
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        var clean = new string(raw.Trim().Select(c => invalid.Contains(c) || c == ' ' ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(clean) ? "KhoaHoc" : clean;
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using PhanLich.Models;
using PhanLich.ViewModels;
using PhanLich.Views.Dialogs;

namespace PhanLich.Views.Pages;

public partial class TuitionReconciliationPage : UserControl
{
    private readonly AppShellController _shell;
    private TuitionReconciliationViewModel Vm => _shell.TuitionWorkspace;
    private List<TuitionReconciliationPreviewRow> _currentFilteredRows = [];
    private bool _syncingUi;

    public TuitionReconciliationPage(AppShellController shell)
    {
        InitializeComponent();
        _shell = shell;
        _shell.StateChanged += RefreshView;
        Vm.PropertyChanged += (_, _) => Dispatcher.Invoke(RefreshView);

        Loaded += (_, _) => RefreshView();
    }

    private void RefreshView()
    {
        if (!IsLoaded && Visibility != Visibility.Visible) return;
        _syncingUi = true;
        try
        {
            var canStudents = _shell.CanLoadCourseStudents;
            var idle = _shell.IsIdle;

            ApplyPageCourseFilter();

            var course = _shell.SelectedCourse;
            if (course is not null)
            {
                ActiveCourseHint.Text = $"Khóa đang đối soát: {course.DisplayName}";
                CourseStudentsCountText.Text = canStudents
                    ? $"✓ Đang chọn khóa {course.DisplayName} — Có {Vm.Summary.TotalCourseStudents} học viên trong phần mềm."
                    : "Database hiện chưa có bảng dbo.NguoiLX để tải danh sách học viên.";
            }
            else
            {
                ActiveCourseHint.Text = "Khóa đang đối soát: (Chưa chọn khóa)";
                CourseStudentsCountText.Text = _shell.AllCourses.Count > 0
                    ? "⚠ Hãy chọn khóa học cần so sánh ở ô trên trước khi nạp file Đã nộp tiền."
                    : "Chưa kết nối SQL Server — mở mục 'Kết nối & Cài đặt' để tải danh sách khóa học.";
            }

            PageCourseSearchBox.IsEnabled = idle && _shell.AllCourses.Count > 0;
            PageCourseBox.IsEnabled = idle && _shell.AllCourses.Count > 0;
            ReloadCourseStudentsBtn.IsEnabled = idle && canStudents && course is not null;

            ImportPaidFileBtn.IsEnabled = idle && canStudents && course is not null;
            SwitchSheetBtn.Visibility = Vm.CanSwitchSheet ? Visibility.Visible : Visibility.Collapsed;
            SwitchSheetBtn.IsEnabled = idle && Vm.CanSwitchSheet;
            ClearPaidFileBtn.IsEnabled = idle && Vm.HasPaidFile;

            FillPhoneCheck.IsChecked = Vm.FillPhoneFromExcelWhenDbEmpty;
            ShortClassCheck.IsChecked = Vm.ExtractShortClassIntoNote;

            PaidFileBadgeText.Text = Vm.PaidFileBadge;
            StatusBannerText.Text = Vm.StatusMessage;

            RefreshClassFilterOptions();
            ApplyGridFilter();

            var s = Vm.Summary;
            SummaryCountersText.Text =
                $"Tổng khóa: {s.TotalCourseStudents} · Đã nộp: {s.TotalPaidCount} (Chuẩn: {s.PaidExactCount}, Lệch nhẹ: {s.PaidPartialCount}) · Chưa nộp: {s.UnpaidCount} · Chọn xuất: {s.SelectedForExportCount}";

            PreviewAndDownloadBtn.Content = $"👁️ Xem trước & Tải xuống Excel mẫu ({s.SelectedForExportCount} HV)";
            PreviewAndDownloadBtn.IsEnabled = idle && s.SelectedForExportCount > 0;

            TabUnmatchedPaidRadio.Content = $"📌 Dòng trong File Nộp tiền ngoài khóa này ({s.UnmatchedPaidFileRowsCount})";
            UnmatchedPaidGrid.ItemsSource = Vm.UnmatchedPaidRows;
        }
        finally
        {
            _syncingUi = false;
        }
    }

    private void ApplyPageCourseFilter()
    {
        var keyword = PageCourseSearchBox.Text?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrWhiteSpace(keyword)
            ? _shell.AllCourses
            : _shell.AllCourses.Where(c =>
                c.MaKH.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                c.TenKH.Contains(keyword, StringComparison.OrdinalIgnoreCase)).ToList();

        PageCourseBox.ItemsSource = filtered;
        if (_shell.SelectedCourse is Course selected)
        {
            PageCourseBox.SelectedItem = filtered.FirstOrDefault(c =>
                string.Equals(c.MaKH, selected.MaKH, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            PageCourseBox.SelectedItem = null;
        }
    }

    private void RefreshClassFilterOptions()
    {
        var prevSelected = FilterClassBox.SelectedItem as string ?? "Tất cả lớp";
        var items = new List<string> { "Tất cả lớp" };
        items.AddRange(Vm.AvailableClassNotes);

        FilterClassBox.ItemsSource = items;
        FilterClassBox.SelectedItem = items.Contains(prevSelected, StringComparer.OrdinalIgnoreCase)
            ? items.First(x => x.Equals(prevSelected, StringComparison.OrdinalIgnoreCase))
            : "Tất cả lớp";
    }

    private void ApplyGridFilter()
    {
        var statusTag = (FilterStatusBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "ALL";
        var classFilter = FilterClassBox.SelectedItem as string ?? "Tất cả lớp";
        var keyword = SearchStudentBox.Text?.Trim() ?? string.Empty;

        var query = Vm.PreviewRows.AsEnumerable();

        query = statusTag switch
        {
            "PAID_ALL" => query.Where(r => r.IsPaid),
            "PAID_EXACT" => query.Where(r => r.Status == TuitionMatchStatus.PaidExactMatch),
            "PAID_PARTIAL" => query.Where(r => r.Status == TuitionMatchStatus.PaidPartialMismatch),
            "UNPAID" => query.Where(r => r.Status == TuitionMatchStatus.UnpaidNotFound),
            _ => query
        };

        if (!string.Equals(classFilter, "Tất cả lớp", StringComparison.OrdinalIgnoreCase))
        {
            if (classFilter == "(Trống)")
                query = query.Where(r => string.IsNullOrWhiteSpace(r.GhiChuExport));
            else
                query = query.Where(r => string.Equals(r.GhiChuExport, classFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            query = query.Where(r =>
                r.HoVaTen.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                r.SoCCCD.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                r.MaDK.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                r.SoDienThoaiExport.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                r.GhiChuExport.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                r.LopGocTrongFile.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                r.DiaChiThuongTru.Contains(keyword, StringComparison.OrdinalIgnoreCase));
        }

        _currentFilteredRows = query.ToList();
        PreviewGrid.ItemsSource = _currentFilteredRows;
    }

    private void PageCourseSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        _syncingUi = true;
        try { ApplyPageCourseFilter(); }
        finally { _syncingUi = false; }
    }

    private async void PageCourseBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        if (PageCourseBox.SelectedItem is Course chosen &&
            !string.Equals(chosen.MaKH, _shell.SelectedCourse?.MaKH, StringComparison.OrdinalIgnoreCase))
        {
            await _shell.SelectCourseAsync(chosen);
        }
    }

    private async void ReloadCourseStudents_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.SelectedCourse is not Course course)
        {
            _shell.RequestMessage("Hãy chọn khóa học ở Bước 1 trước.");
            return;
        }
        try
        {
            var settings = _shell.RequireActiveConnection();
            await Vm.LoadCourseStudentsAsync(settings, course);
            RefreshView();
        }
        catch (Exception ex)
        {
            _shell.ReportError("Không tải được danh sách học viên của khóa", ex);
        }
    }

    private async void ImportPaidFile_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.SelectedCourse is null)
        {
            _shell.RequestMessage("Hãy chọn Khóa học cần so sánh ở Bước 1 trước khi nạp file Đã nộp tiền.");
            return;
        }

        var dlg = new OpenFileDialog
        {
            Title = $"Chọn File Danh sách Đã nộp tiền cho khóa {_shell.SelectedCourse.DisplayName}",
            Filter = "Excel / CSV (*.xlsx;*.xlsm;*.csv)|*.xlsx;*.xlsm;*.csv|Excel Workbook (*.xlsx;*.xlsm)|*.xlsx;*.xlsm|CSV UTF-8 (*.csv)|*.csv|Tất cả file (*.*)|*.*"
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true)
            return;

        await LoadPaidFileWithOptionalSheetPickerAsync(dlg.FileName, previouslySelected: null, forcePicker: false);
    }

    private async void SwitchSheet_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(Vm.PaidFilePath)) return;
        await LoadPaidFileWithOptionalSheetPickerAsync(Vm.PaidFilePath, Vm.SelectedSheets, forcePicker: true);
    }

    private async Task LoadPaidFileWithOptionalSheetPickerAsync(
        string filePath,
        IReadOnlyCollection<string>? previouslySelected,
        bool forcePicker)
    {
        try
        {
            var sheets = await Vm.InspectSheetsAsync(filePath);
            IReadOnlyList<string>? chosenSheets = null;

            if (sheets.Count > 1 || forcePicker)
            {
                var picker = new SheetPickerWindow(
                    filePath,
                    sheets,
                    previouslySelected,
                    "Các Sheet tô nền xanh là những Sheet có đúng cấu trúc danh sách học viên / nộp học phí. Nhấp đúp để chọn nhanh 1 Sheet hoặc tích chọn nhiều Sheet.")
                {
                    Owner = Window.GetWindow(this)
                };
                if (picker.ShowDialog() != true)
                    return;
                chosenSheets = picker.SelectedSheetNames;
            }
            else if (sheets.Count == 1)
            {
                chosenSheets = [sheets[0].SheetName];
            }

            await Vm.ImportPaidFileAsync(filePath, chosenSheets, sheets);
            RefreshView();
        }
        catch (Exception ex)
        {
            _shell.ReportError("Không đọc được file Danh sách Đã nộp tiền", ex);
        }
    }

    private void ClearPaidFile_Click(object sender, RoutedEventArgs e)
    {
        Vm.ClearImportedPaidFile();
        RefreshView();
    }

    private void RuleOptions_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        Vm.FillPhoneFromExcelWhenDbEmpty = FillPhoneCheck.IsChecked == true;
        Vm.ExtractShortClassIntoNote = ShortClassCheck.IsChecked == true;
        RefreshView();
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        ApplyGridFilter();
    }

    private void SearchStudentBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        ApplyGridFilter();
    }

    private void SelectPaid_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        Vm.SelectRowsByCondition(r => r.IsPaid);
        RefreshView();
    }

    private void SelectFiltered_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var set = new HashSet<TuitionReconciliationPreviewRow>(_currentFilteredRows);
        Vm.SelectRowsByCondition(set.Contains);
        RefreshView();
    }

    private void SelectAllCourse_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        Vm.SelectRowsByCondition(_ => true);
        RefreshView();
    }

    private void UnselectAll_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        Vm.SelectRowsByCondition(_ => false);
        RefreshView();
    }

    private void PreviewAndDownload_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);

        var selectedRows = Vm.PreviewRows.Where(r => r.IsSelectedForExport).ToList();
        if (selectedRows.Count == 0)
        {
            _shell.RequestMessage("Chưa có học viên nào được tích chọn xuất. Hãy bấm '☑ Chọn Đã nộp' hoặc '☑ Chọn Cả khóa' trước.");
            return;
        }

        var courseLabel = _shell.SelectedCourse?.DisplayName ?? "KhoaHoc";
        var dialog = new TuitionExportPreviewWindow(Vm, selectedRows, courseLabel)
        {
            Owner = Window.GetWindow(this)
        };
        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.SavedFilePath))
        {
            _shell.SetFooter($"Đã xuất thành công {selectedRows.Count} học viên ra file Excel: {dialog.SavedFilePath}");
            _shell.RequestMessage($"Đã lưu file Excel thành công ({selectedRows.Count} học viên):\n{dialog.SavedFilePath}");
        }
        RefreshView();
    }

    private void Tab_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        var showCourse = TabCourseReconcileRadio.IsChecked == true;
        PreviewGrid.Visibility = showCourse ? Visibility.Visible : Visibility.Collapsed;
        UnmatchedPaidGrid.Visibility = showCourse ? Visibility.Collapsed : Visibility.Visible;
    }

    private void PreviewGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PreviewGrid.SelectedItem is not TuitionReconciliationPreviewRow row)
            return;

        if (row.MatchedExcelRow is TuitionPaidExcelRow exRow)
        {
            SelectedRowSummaryText.Text =
                $"👤 [{row.MaDK}] {row.HoVaTen} ({row.NgaySinhDisplay} · {row.GioiTinh} · CCCD: {row.SoCCCD}) — {row.StatusBadge} | " +
                $"ĐC phần mềm: {row.DiaChiThuongTru} | SĐT xuất: {(string.IsNullOrWhiteSpace(row.SoDienThoaiExport) ? "(trống)" : row.SoDienThoaiExport)} | " +
                $"Ghi Chú lớp: {(string.IsNullOrWhiteSpace(row.GhiChuExport) ? "(trống)" : row.GhiChuExport)} (Lớp gốc file nộp tiền: {exRow.LopHocRaw} · CBTS: {exRow.CanBoTuyenSinh})";
        }
        else
        {
            SelectedRowSummaryText.Text =
                $"👤 [{row.MaDK}] {row.HoVaTen} ({row.NgaySinhDisplay} · {row.GioiTinh} · CCCD: {row.SoCCCD}) — {row.StatusBadge} | " +
                $"ĐC phần mềm: {row.DiaChiThuongTru} | {row.MatchDetail}";
        }
    }

    private void Grid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e) =>
        DataGridContextHelper.SelectRowUnderMouse(sender, e);

    private void CtxCheckSelected_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in PreviewGrid.SelectedItems.OfType<TuitionReconciliationPreviewRow>())
            item.IsSelectedForExport = true;
        RefreshView();
    }

    private void CtxUncheckSelected_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in PreviewGrid.SelectedItems.OfType<TuitionReconciliationPreviewRow>())
            item.IsSelectedForExport = false;
        RefreshView();
    }

    private void CtxCopyStandardRow_Click(object sender, RoutedEventArgs e)
    {
        var rows = PreviewGrid.SelectedItems.OfType<TuitionReconciliationPreviewRow>().ToList();
        if (rows.Count == 0) return;
        var lines = rows.Select(r =>
            string.Join("\t", r.HoVaTen, r.NgaySinhDisplay, r.GioiTinh, r.SoCCCD, r.DiaChiThuongTru, r.SoDienThoaiExport, r.GhiChuExport, r.MaDK));
        DataGridContextHelper.CopyToClipboard(string.Join(Environment.NewLine, lines));
    }

    private void CtxCopyCccd_Click(object sender, RoutedEventArgs e)
    {
        if (PreviewGrid.SelectedItem is TuitionReconciliationPreviewRow r)
            DataGridContextHelper.CopyToClipboard(r.SoCCCD);
    }

    private void CtxCopyMaDk_Click(object sender, RoutedEventArgs e)
    {
        if (PreviewGrid.SelectedItem is TuitionReconciliationPreviewRow r)
            DataGridContextHelper.CopyToClipboard(r.MaDK);
    }

    private void CtxCopyUnmatched_Click(object sender, RoutedEventArgs e)
    {
        if (UnmatchedPaidGrid.SelectedItem is UnmatchedTuitionExcelRow u)
            DataGridContextHelper.CopyToClipboard($"{u.HoVaTen}\t{u.NgaySinhRaw}\t{u.SoCCCD}\t{u.LopHocRaw}");
    }
}

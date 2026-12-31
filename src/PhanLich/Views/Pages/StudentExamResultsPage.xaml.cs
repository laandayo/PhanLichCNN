using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Microsoft.Win32;
using PhanLich.Database;
using PhanLich.Models;
using PhanLich.ViewModels;
using PhanLich.Views.Dialogs;

namespace PhanLich.Views.Pages;

public partial class StudentExamResultsPage : UserControl
{
    private readonly AppShellController _shell;
    private bool _syncingUi;

    public StudentExamResultsPage(AppShellController shell)
    {
        InitializeComponent();
        _shell = shell;
        PreviewGrid.ItemsSource = CollectionViewSource.GetDefaultView(_shell.StudentExamWorkspace.PreviewRows);
        UnmatchedGrid.ItemsSource = _shell.StudentExamWorkspace.UnmatchedExcelRows;

        _shell.StateChanged += RefreshFromShell;
        RefreshFromShell();
    }

    private StudentExamWorkspaceViewModel Vm => _shell.StudentExamWorkspace;
    private Window? OwnerWindow => Window.GetWindow(this);

    public void RefreshFromShell()
    {
        _syncingUi = true;
        try
        {
            var idle = _shell.IsIdle;
            var canLoad = _shell.CanLoadCourseStudents;
            var hasCourse = _shell.SelectedCourse is not null;
            var s = Vm.Summary;

            ActiveCourseHint.Text = _shell.SelectedCourse is Course c
                ? $"Khóa đang chọn: {c.DisplayName} ({s.TotalCourseStudents} học viên)"
                : "Khóa đang chọn: (Chưa chọn — hãy chọn khóa trên thanh tiêu đề)";

            ScoreFileBadgeText.Text = Vm.ScoreFileBadge;
            DatFileBadgeText.Text = Vm.DatFileBadge;
            SwitchScoreSheetBtn.Visibility = Vm.CanSwitchScoreSheet ? Visibility.Visible : Visibility.Collapsed;
            SwitchDatSheetBtn.Visibility = Vm.CanSwitchDatSheet ? Visibility.Visible : Visibility.Collapsed;
            SwitchScoreSheetBtn.IsEnabled = idle;
            SwitchDatSheetBtn.IsEnabled = idle;

            if (!GioHinhBox.IsKeyboardFocusWithin) GioHinhBox.Text = Vm.GioHinhText;
            if (!KmHinhBox.IsKeyboardFocusWithin) KmHinhBox.Text = Vm.KmHinhText;
            if (!TgBatDauBox.IsKeyboardFocusWithin) TgBatDauBox.Text = Vm.TgBatDauText;
            if (!TgKetThucBox.IsKeyboardFocusWithin) TgKetThucBox.Text = Vm.TgKetThucText;
            if (!NgayCapGiayBox.IsKeyboardFocusWithin) NgayCapGiayBox.Text = Vm.NgayCapGiayText;
            KetLuanBox.SelectedIndex = Vm.KetLuanCsdtCode == "0" ? 1 : 0;
            RoundOneDecimalCheck.IsChecked = Vm.RoundToOneDecimal;

            StatusBannerText.Text = Vm.StatusMessage;
            SummaryCountersText.Text =
                $"Tổng khóa: {s.TotalCourseStudents}  ·  ✔ Đủ 2 file: {s.ValidBothFilesCount}  ·  " +
                $"⚠ Thiếu 1 file: {s.MissingDatOnlyCount + s.MissingScoreOnlyCount}  ·  " +
                $"✖ Lỗi/Lệch: {s.ErrorOrMismatchCount}  ·  ⏳ Chưa có: {s.MissingBothFilesCount}";

            TabUnmatchedRadio.Content = $"📌 Dòng Excel ngoài khóa / Lệch ({s.UnmatchedExcelRowsCount})";
            WriteResultsBtn.Content = _shell.IsBrowseOnlyMode
                ? "🔒 Đang ở Chế độ Dò (Chỉ xem)"
                : $"💾 Ghi Kết quả vào Database ({s.SelectedToWriteCount} HV)";

            ImportScoresBtn.IsEnabled = idle && canLoad && hasCourse;
            ImportDatBtn.IsEnabled = idle && canLoad && hasCourse;
            ReloadStudentsBtn.IsEnabled = idle && canLoad && hasCourse;
            ClearFilesBtn.IsEnabled = idle && Vm.HasLoadedFiles;
            ExportReportBtn.IsEnabled = idle && s.TotalCourseStudents > 0;
            SelectAllValidBtn.IsEnabled = idle && s.ValidBothFilesCount > 0;
            UnselectAllBtn.IsEnabled = idle && s.SelectedToWriteCount > 0;
            WriteResultsBtn.ToolTip = _shell.IsBrowseOnlyMode
                ? "Đang ở Chế độ Dò (Chỉ xem). Nhấn giữ nút 'Chế độ Dò' 1 giây ở thanh bên trái để mở khóa lưu kết quả."
                : "Lưu kết quả đào tạo vào database.";
            WriteResultsBtn.IsEnabled = idle && Vm.CanWrite && _shell.CanWriteStudentExamResults;

            UpdateSelectedRowSummary();
        }
        finally { _syncingUi = false; }
    }

    private void CourseParams_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        Vm.GioHinhText = GioHinhBox.Text;
        Vm.KmHinhText = KmHinhBox.Text;
        Vm.TgBatDauText = TgBatDauBox.Text;
        Vm.TgKetThucText = TgKetThucBox.Text;
        Vm.NgayCapGiayText = NgayCapGiayBox.Text;
        RefreshFromShell();
    }

    private void KetLuanBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        var tag = (KetLuanBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "1";
        Vm.KetLuanCsdtCode = tag;
    }

    private void RoundCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        Vm.RoundToOneDecimal = RoundOneDecimalCheck.IsChecked == true;
        ApplyGridFilter();
        _shell.RaiseStateChanged();
    }

    private async void ImportScores_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.SelectedCourse is null)
        {
            _shell.RequestMessage("Hãy chọn khóa học trên thanh tiêu đề trước khi nạp file Excel.");
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Chọn File Excel Điểm 5 môn (Lý thuyết, Mô phỏng, Hình liên hoàn, Chữ chi, Lái xe trên đường)",
            Filter = "Excel Workbook (*.xlsx;*.xlsm;*.xls)|*.xlsx;*.xlsm;*.xls",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(OwnerWindow) != true) return;

        await LoadScoreWorkbookWithSheetPromptAsync(dialog.FileName, previousSelection: null);
    }

    private async void SwitchScoreSheet_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(Vm.ScoreFilePath)) return;
        await LoadScoreWorkbookWithSheetPromptAsync(Vm.ScoreFilePath, Vm.SelectedScoreSheets, forceShowPicker: true);
    }

    private async Task LoadScoreWorkbookWithSheetPromptAsync(
        string filePath,
        IReadOnlyCollection<string>? previousSelection,
        bool forceShowPicker = false)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        try
        {
            _shell.SetBusy(true, "Đang kiểm tra danh sách Sheet trong File Excel Điểm 5 môn…");
            var sheets = await Vm.InspectSheetsAsync(filePath, ExamExcelKind.FiveScores);
            _shell.SetBusy(false);

            IReadOnlyCollection<string>? chosenSheets = null;
            if (sheets.Count > 1 || forceShowPicker)
            {
                var picker = new SheetPickerWindow(filePath, sheets, previousSelection) { Owner = OwnerWindow };
                if (picker.ShowDialog() != true) return;
                chosenSheets = picker.SelectedSheetNames;
            }
            else if (sheets.Count == 1)
            {
                chosenSheets = [sheets[0].SheetName];
            }

            _shell.SetBusy(true, "Đang đọc và bóc tách 5 cột điểm (kể cả Lái xe trên đường)…");
            await Vm.ImportFiveScoresFileAsync(filePath, sheets, chosenSheets);
            ApplyGridFilter();
            _shell.SetFooter(Vm.StatusMessage);
        }
        catch (Exception ex) { _shell.ReportError("Không đọc được File Excel Điểm 5 môn", ex); }
        finally { _shell.SetBusy(false); }
    }

    private async void ImportDat_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.SelectedCourse is null)
        {
            _shell.RequestMessage("Hãy chọn khóa học trên thanh tiêu đề trước khi nạp file Excel.");
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Chọn File Excel DAT (Tổng giờ & Tổng km thực hành đường)",
            Filter = "Excel Workbook (*.xlsx;*.xlsm;*.xls)|*.xlsx;*.xlsm;*.xls",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(OwnerWindow) != true) return;

        await LoadDatWorkbookWithSheetPromptAsync(dialog.FileName, previousSelection: null);
    }

    private async void SwitchDatSheet_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(Vm.DatFilePath)) return;
        await LoadDatWorkbookWithSheetPromptAsync(Vm.DatFilePath, Vm.SelectedDatSheets, forceShowPicker: true);
    }

    private async Task LoadDatWorkbookWithSheetPromptAsync(
        string filePath,
        IReadOnlyCollection<string>? previousSelection,
        bool forceShowPicker = false)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        try
        {
            _shell.SetBusy(true, "Đang kiểm tra danh sách Sheet trong File Excel DAT…");
            var sheets = await Vm.InspectSheetsAsync(filePath, ExamExcelKind.DatDistance);
            _shell.SetBusy(false);

            IReadOnlyCollection<string>? chosenSheets = null;
            if (sheets.Count > 1 || forceShowPicker)
            {
                var picker = new SheetPickerWindow(filePath, sheets, previousSelection) { Owner = OwnerWindow };
                if (picker.ShowDialog() != true) return;
                chosenSheets = picker.SelectedSheetNames;
            }
            else if (sheets.Count == 1)
            {
                chosenSheets = [sheets[0].SheetName];
            }

            _shell.SetBusy(true, "Đang đọc và bóc tách File Excel DAT (Giờ & Km đường)…");
            await Vm.ImportDatDistanceFileAsync(filePath, sheets, chosenSheets);
            ApplyGridFilter();
            _shell.SetFooter(Vm.StatusMessage);
        }
        catch (Exception ex) { _shell.ReportError("Không đọc được File Excel DAT", ex); }
        finally { _shell.SetBusy(false); }
    }

    private async void ReloadStudents_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.SelectedCourse is not Course course) return;
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        try
        {
            var settings = _shell.RequireActiveConnection();
            _shell.SetBusy(true, $"Đang tải danh sách học viên khóa {course.DisplayName}…");
            await Vm.LoadCourseStudentsAsync(settings, course);
            ApplyGridFilter();
        }
        catch (Exception ex) { _shell.ReportError("Không tải được danh sách học viên", ex); }
        finally { _shell.SetBusy(false); }
    }

    private void ClearFiles_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        Vm.ClearImportedFiles();
        ApplyGridFilter();
        _shell.RaiseStateChanged();
    }

    private async void ExportReport_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var course = _shell.SelectedCourse;
        var dialog = new SaveFileDialog
        {
            Filter = "Excel Workbook (*.xlsx)|*.xlsx",
            DefaultExt = ".xlsx",
            FileName = $"DoiSoat_KetQuaDaoTao_{course?.MaKH ?? "Khoa"}_{DateTime.Now:yyyyMMdd_HHmm}.xlsx"
        };
        if (dialog.ShowDialog(OwnerWindow) != true) return;

        try
        {
            _shell.SetBusy(true, "Đang xuất file báo cáo đối soát Excel…");
            await Vm.ExportPreviewWorkbookAsync(dialog.FileName, course);
            _shell.SetFooter($"Đã xuất báo cáo đối soát tại: {dialog.FileName}");
        }
        catch (Exception ex) { _shell.ReportError("Không xuất được báo cáo Excel", ex); }
        finally { _shell.SetBusy(false); }
    }

    private async void WriteResults_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (_shell.IsBrowseOnlyMode)
        {
            _shell.RequestMessage("Phần mềm đang ở Chế độ Dò (Chỉ xem). Hãy nhấn giữ nút 'Chế độ Dò' 1 giây ở thanh bên trái để mở khóa ghi điểm.");
            return;
        }
        if (_shell.SelectedCourse is not Course course) return;

        if (!Vm.TryBuildCommonParameters(out var commonParams, out var paramErr) || commonParams is null)
        {
            _shell.RequestMessage(paramErr);
            return;
        }

        if (!_shell.CanWriteStudentExamResults)
        {
            _shell.RequestMessage("Database chưa xác nhận đủ quyền gọi Stored Procedure usp_NguoiLX_KetQuaDaoTao_CSDT_CapNhat.");
            return;
        }

        var s = Vm.Summary;
        if (s.SelectedToWriteCount == 0)
        {
            _shell.RequestMessage("Chưa có học viên hợp lệ nào được tích chọn để lưu.");
            return;
        }

        SqlConnectionSettings settings;
        try { settings = _shell.RequireActiveConnection(); }
        catch (Exception ex) { _shell.RequestMessage(ex.Message); return; }

        var skipped = s.TotalCourseStudents - s.SelectedToWriteCount;
        var confirmMsg =
            $"Khóa học: {course.DisplayName}\n" +
            $"• Sẽ CẬP NHẬT kết quả đào tạo cho: {s.SelectedToWriteCount} học viên hợp lệ (có mặt đủ cả 2 file Excel).\n" +
            $"• Sẽ BỎ QUA (giữ nguyên): {skipped} học viên còn lại (thiếu 1 file: {s.MissingDatOnlyCount + s.MissingScoreOnlyCount}, chưa có trong 2 file: {s.MissingBothFilesCount}, lỗi/lệch: {s.ErrorOrMismatchCount}).\n" +
            $"• Thông số chung áp dụng: TG Hình = {StudentExamPreviewRow.FormatNumber(commonParams.ThoiGianThucHanhHinhGio, Vm.RoundToOneDecimal)} giờ, QĐ Hình = {StudentExamPreviewRow.FormatNumber(commonParams.QuangDuongThucHanhHinhKm, Vm.RoundToOneDecimal)} km, Thực tế {commonParams.ThoiGianBatDauThucTe:dd/MM/yyyy} → {commonParams.ThoiGianKetThucThucTe:dd/MM/yyyy}.\n\n" +
            $"Toàn bộ {s.SelectedToWriteCount} học viên sẽ được lưu nguyên tử trong 1 transaction. Bạn chắc chắn muốn thực hiện?";

        var answer = MessageBox.Show(OwnerWindow!, confirmMsg, "Xác nhận Cập nhật Kết quả Đào tạo",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        try
        {
            _shell.SetBusy(true, $"Đang ghi kết quả đào tạo cho {s.SelectedToWriteCount} học viên vào SQL Server…");
            AppShellController.Log($"student exam result batch started: {s.SelectedToWriteCount} rows for {course.MaKH}");
            var written = await Vm.WriteValidRowsAsync(settings, course);
            AppShellController.Log($"student exam result batch success: {written} rows");

            await Vm.LoadCourseStudentsAsync(settings, course);
            ApplyGridFilter();
            _shell.SetFooter($"Đã cập nhật thành công kết quả đào tạo cho {written} học viên của khóa {course.DisplayName}.");
            _shell.RequestMessage($"Đã cập nhật thành công kết quả đào tạo cho {written} học viên!");
        }
        catch (Exception ex)
        {
            if (ex is ScheduleWriteException writeErr)
                AppShellController.Log(writeErr.OutcomeUnknown ? "student exam batch outcome unknown" : "student exam batch rolled back");
            else
                AppShellController.Log($"student exam batch error: {ex.GetType().Name}");
            _shell.ReportError("Cập nhật kết quả đào tạo thất bại", ex);
        }
        finally { _shell.SetBusy(false); }
    }

    private void PreviewGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UpdateSelectedRowSummary();

    private void UpdateSelectedRowSummary()
    {
        if (SelectedRowSummaryText is null) return;
        if (PreviewGrid?.SelectedItem is not StudentExamPreviewRow r)
        {
            SelectedRowSummaryText.Text =
                "💡 Nhấp vào một dòng học viên bên dưới để xem tóm tắt trọn bộ 5 đầu điểm (Lý thuyết, Mô phỏng, Hình liên hoàn, Chữ chi, Lái xe trên đường) & 4 chỉ số Giờ/Km.";
            return;
        }

        string ShowVal(string v) => string.IsNullOrWhiteSpace(v) ? "—" : v;
        var gHinh = string.IsNullOrWhiteSpace(Vm.GioHinhText) ? "—" : Vm.GioHinhText;
        var kHinh = string.IsNullOrWhiteSpace(Vm.KmHinhText) ? "—" : Vm.KmHinhText;

        SelectedRowSummaryText.Text =
            $"👤 {r.HoVaTen} ({r.NgaySinhDisplay} · CCCD: {r.SoCCCD})   |   " +
            $"Điểm 5 mục:  Lý thuyết = {ShowVal(r.DiemLyThuyetInput)} · Mô phỏng = {ShowVal(r.DiemMoPhongInput)} · " +
            $"Hình liên hoàn = {ShowVal(r.DiemHinhInput)} · Chữ chi = {ShowVal(r.DiemChuChiInput)} · Lái xe trên đường = {ShowVal(r.DiemDuongInput)}   |   " +
            $"Thực hành:  Giờ Hình = {gHinh} · Km Hình = {kHinh} · Giờ Đường (DAT) = {ShowVal(r.GioDuongInput)} · Km Đường (DAT) = {ShowVal(r.KmDuongInput)}";
    }

    private void SelectAllValid_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        Vm.SetSelectionForAllValidRows(true);
        PreviewGrid.Items.Refresh();
        _shell.RaiseStateChanged();
    }

    private void UnselectAll_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        Vm.SetSelectionForAllValidRows(false);
        PreviewGrid.Items.Refresh();
        _shell.RaiseStateChanged();
    }

    private void PreviewTab_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || PreviewGrid is null || UnmatchedGrid is null) return;
        var showCourse = TabCoursePreviewRadio.IsChecked == true;
        PreviewGrid.Visibility = showCourse ? Visibility.Visible : Visibility.Collapsed;
        UnmatchedGrid.Visibility = showCourse ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyGridFilter();
    }

    private void SearchStudentBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyGridFilter();
    }

    private void ApplyGridFilter()
    {
        if (PreviewGrid?.ItemsSource is null) return;
        if (CollectionViewSource.GetDefaultView(PreviewGrid.ItemsSource) is not ICollectionView view) return;

        var filterTag = (FilterStatusBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "ALL";
        var keyword = SearchStudentBox.Text?.Trim() ?? string.Empty;

        view.Filter = obj =>
        {
            if (obj is not StudentExamPreviewRow row) return false;

            var statusOk = filterTag switch
            {
                "VALID" => row.Status == StudentResultPreviewStatus.ValidReady,
                "MISSING_ONE" => row.Status is StudentResultPreviewStatus.MissingScoreFile or StudentResultPreviewStatus.MissingDatFile,
                "MISSING_SCORE" => row.Status == StudentResultPreviewStatus.MissingScoreFile,
                "MISSING_DAT" => row.Status == StudentResultPreviewStatus.MissingDatFile,
                "ERROR" => row.Status == StudentResultPreviewStatus.IdentityOrValueError,
                "MISSING_BOTH" => row.Status == StudentResultPreviewStatus.MissingBothFiles,
                _ => true
            };
            if (!statusOk) return false;

            if (string.IsNullOrWhiteSpace(keyword)) return true;
            return row.MaDK.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                   row.HoVaTen.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                   row.SoCCCD.Contains(keyword, StringComparison.OrdinalIgnoreCase);
        };
        view.Refresh();
    }

    private void Grid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e) =>
        DataGridContextHelper.SelectRowUnderMouse(sender, e);

    private StudentExamPreviewRow? CurrentRow => PreviewGrid.SelectedItem as StudentExamPreviewRow;

    private void CtxCheckSelectedRows_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        foreach (var r in PreviewGrid.SelectedItems.OfType<StudentExamPreviewRow>())
            r.IsSelectedToWrite = true;
        PreviewGrid.Items.Refresh();
        _shell.RaiseStateChanged();
    }

    private void CtxUncheckSelectedRows_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        foreach (var r in PreviewGrid.SelectedItems.OfType<StudentExamPreviewRow>())
            r.IsSelectedToWrite = false;
        PreviewGrid.Items.Refresh();
        _shell.RaiseStateChanged();
    }

    private void CtxCopyMaDk_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard(CurrentRow?.MaDK);

    private void CtxCopyStudentIdentity_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentRow is { } r)
            DataGridContextHelper.CopyToClipboard($"{r.MaDK}\t{r.HoVaTen}\t{r.NgaySinhDisplay}\t{r.SoCCCD}");
    }

    private void CtxCopyIssue_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard(CurrentRow?.IssuesText);

    private void CtxCopyUnmatched_Click(object sender, RoutedEventArgs e)
    {
        if (UnmatchedGrid.SelectedItem is UnmatchedExcelStudentRow u)
            DataGridContextHelper.CopyToClipboard($"{u.MaHV}\t{u.HoVaTen}\t{u.NgaySinhText}\t{u.SoCCCD}");
    }
}

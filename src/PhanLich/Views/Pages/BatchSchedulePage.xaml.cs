using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Microsoft.Win32;
using PhanLich.Database;
using PhanLich.Models;
using PhanLich.ViewModels;

namespace PhanLich.Views.Pages;

public partial class BatchSchedulePage : UserControl
{
    private readonly AppShellController _shell;
    private bool _syncingUi;

    public BatchSchedulePage(AppShellController shell)
    {
        InitializeComponent();
        _shell = shell;
        ScheduleGrid.ItemsSource = CollectionViewSource.GetDefaultView(_shell.Workspace.Rows);

        _shell.StateChanged += RefreshFromShell;
        _shell.QuickBuilderStagingChanged += SyncStagingFromShell;
        SyncStagingFromShell();
        RefreshFromShell();
    }

    public void SyncStagingFromShell()
    {
        _syncingUi = true;
        try
        {
            QuickTeacherBox.ItemsSource = _shell.CourseTeachers;
            QuickVehicleBox.ItemsSource = _shell.CourseVehicles;

            if (!string.IsNullOrWhiteSpace(_shell.StagedTeacherId))
            {
                var t = _shell.CourseTeachers.FirstOrDefault(x => string.Equals(x.MaGV, _shell.StagedTeacherId, StringComparison.OrdinalIgnoreCase));
                if (t is not null) QuickTeacherBox.SelectedItem = t;
            }
            else if (_shell.CourseTeachers.Count > 0 && QuickTeacherBox.SelectedItem is null)
            {
                QuickTeacherBox.SelectedIndex = 0;
            }

            if (!string.IsNullOrWhiteSpace(_shell.StagedVehiclePlate))
            {
                var v = _shell.CourseVehicles.FirstOrDefault(x => string.Equals(x.BienSoXe, _shell.StagedVehiclePlate, StringComparison.OrdinalIgnoreCase));
                if (v is not null) QuickVehicleBox.SelectedItem = v;
            }
            else if (_shell.CourseVehicles.Count > 0 && QuickVehicleBox.SelectedItem is null)
            {
                QuickVehicleBox.SelectedIndex = 0;
            }

            if (!string.IsNullOrWhiteSpace(_shell.QuickStartText)) QuickStartBox.Text = _shell.QuickStartText;
            if (!string.IsNullOrWhiteSpace(_shell.QuickEndText)) QuickEndBox.Text = _shell.QuickEndText;
            if (string.IsNullOrWhiteSpace(QuickLocationBox.Text))
                QuickLocationBox.Text = string.IsNullOrWhiteSpace(_shell.QuickLocationText) ? _shell.Settings.DefaultLocation : _shell.QuickLocationText;
        }
        finally { _syncingUi = false; }
    }

    public void RefreshFromShell()
    {
        _syncingUi = true;
        try
        {
            var idle = _shell.IsIdle;
            var canEnter = _shell.CanEnterScheduling;
            var hasCourse = _shell.SelectedCourse is not null;
            var hasRows = _shell.Workspace.Rows.Count > 0;

            ActiveCourseHint.Text = _shell.SelectedCourse is Course c
                ? $"Khóa đang chọn: {c.DisplayName} ({_shell.CourseTeachers.Count} GV, {_shell.CourseVehicles.Count} xe)"
                : "Khóa đang chọn: (Chưa chọn — hãy chọn khóa trên thanh tiêu đề)";

            BlockTeacherConflictCheck.IsChecked = _shell.Workspace.BlockTeacherConflicts;
            BatchStatusText.Text = _shell.Workspace.StatusMessage;
            var s = _shell.Workspace.Summary;
            SummaryCountersText.Text = $"Tổng: {s.Total}  ·  Hợp lệ: {s.Valid}  ·  Cảnh báo: {s.Warnings}  ·  Lỗi: {s.Errors}";

            AddRowBtn.IsEnabled = idle && canEnter && hasCourse;
            AutoPairBtn.IsEnabled = idle && canEnter && hasCourse;
            ApplyBulkBtn.IsEnabled = idle && hasRows;
            ImportBtn.IsEnabled = idle && canEnter;
            ExportBtn.IsEnabled = idle && canEnter;
            ValidateBtn.IsEnabled = idle && canEnter && hasRows;
            WriteBtn.IsEnabled = idle && _shell.Workspace.CanWrite && _shell.CanWriteVehicleSchedules;
            WriteBtn.ToolTip = _shell.IsBrowseOnlyMode
                ? "Đang ở Chế độ Dò (Chỉ xem). Nhấn giữ nút 'Chế độ Dò' 1 giây ở thanh bên trái để mở khóa ghi dữ liệu."
                : "Ghi toàn bộ lịch sử dụng xe hợp lệ vào database.";
            DeleteRowsBtn.IsEnabled = idle && hasRows;
            ClearAllBtn.IsEnabled = idle && hasRows;
        }
        finally { _syncingUi = false; }
    }

    private Window? OwnerWindow => Window.GetWindow(this);

    private void AddRow_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.SelectedCourse is not Course course)
        {
            _shell.RequestMessage("Hãy chọn khóa học trên thanh tiêu đề trước khi thêm dòng nhanh.");
            return;
        }
        if (!ScheduleDateParser.TryParse(QuickStartBox.Text, out var start) || !ScheduleDateParser.TryParse(QuickEndBox.Text, out var end))
        {
            _shell.RequestMessage("Ngày bắt đầu / Ngày kết thúc chưa đúng định dạng dd/MM/yyyy HH:mm.");
            return;
        }
        var teacher = QuickTeacherBox.SelectedItem as Teacher;
        var vehicle = QuickVehicleBox.SelectedItem as TrainingVehicle;
        var loc = string.IsNullOrWhiteSpace(QuickLocationBox.Text) ? _shell.Settings.DefaultLocation : QuickLocationBox.Text;
        _shell.Workspace.AddManualRow(course.MaKH, teacher, vehicle, start, end, loc, QuickNoteBox.Text);
        _shell.RaiseStateChanged();
    }

    private async void AutoPair_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.SelectedCourse is not Course course)
        {
            _shell.RequestMessage("Hãy chọn khóa học trên thanh tiêu đề trước khi ghép lịch tự động.");
            return;
        }
        if (!ScheduleDateParser.TryParse(QuickStartBox.Text, out var start) || !ScheduleDateParser.TryParse(QuickEndBox.Text, out var end))
        {
            _shell.RequestMessage("Hãy nhập khung giờ Từ / Đến đúng định dạng dd/MM/yyyy HH:mm.");
            return;
        }
        if (start >= end)
        {
            _shell.RequestMessage("Thời gian bắt đầu phải nhỏ hơn thời gian kết thúc.");
            return;
        }

        try
        {
            var settings = _shell.RequireActiveConnection();
            if (!_shell.Workspace.ExplorerLoaded)
            {
                _shell.SetBusy(true, "Đang tải lịch toàn hệ thống để kiểm tra rảnh/bận…");
                await _shell.ReloadExplorerInternalAsync(settings);
            }
            var loc = string.IsNullOrWhiteSpace(QuickLocationBox.Text) ? _shell.Settings.DefaultLocation : QuickLocationBox.Text;
            var (added, freeT, freeV) = _shell.Workspace.AutoPairFreeResources(
                course,
                _shell.CourseTeachers,
                _shell.CourseVehicles,
                start,
                end,
                loc,
                QuickNoteBox.Text);

            if (added == 0)
            {
                _shell.RequestMessage($"Không còn cặp Giáo viên – Xe rảnh để ghép thêm trong khung giờ này.\n(GV rảnh còn lại: {freeT}, Xe rảnh còn lại: {freeV})");
            }
        }
        catch (Exception ex) { _shell.ReportError("Không thể ghép cặp tự động", ex); }
        finally { _shell.SetBusy(false); }
    }

    private void ApplyBulk_Click(object sender, RoutedEventArgs e)
    {
        ScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (_shell.Workspace.Rows.Count == 0) return;
        if (!ScheduleDateParser.TryParse(QuickStartBox.Text, out var start) || !ScheduleDateParser.TryParse(QuickEndBox.Text, out var end))
        {
            _shell.RequestMessage("Hãy nhập khung giờ Từ / Đến hợp lệ (dd/MM/yyyy HH:mm) trước khi áp dụng đồng loạt.");
            return;
        }
        _shell.Workspace.ApplyBulkFieldsToDraft(start, end, QuickLocationBox.Text, _shell.SelectedCourse?.MaKH);
        ScheduleGrid.Items.Refresh();
        _shell.RaiseStateChanged();
    }

    private async void ImportExcel_Click(object sender, RoutedEventArgs e)
    {
        try { _ = _shell.RequireActiveConnection(); }
        catch (Exception ex) { _shell.RequestMessage(ex.Message); return; }
        if (!_shell.CanEnterScheduling)
        {
            _shell.RequestMessage("Hãy kết nối với database tương thích trước khi nhập Excel.");
            return;
        }

        var dialog = new OpenFileDialog { Filter = "Excel Workbook (*.xlsx)|*.xlsx", CheckFileExists = true, Multiselect = false };
        if (dialog.ShowDialog(OwnerWindow) != true) return;

        ScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        _shell.Workspace.ClearRows();
        var selectedCourse = _shell.SelectedCourse;
        try
        {
            await _shell.Workspace.ImportAsync(dialog.FileName, selectedCourse?.MaKH, fillMissingCourseIds: false);
        }
        catch (InvalidDataException ex) when (ex.Message.Contains("Thiếu cột MaKH", StringComparison.OrdinalIgnoreCase))
        {
            if (selectedCourse is null)
            {
                _shell.ReportError("Excel thiếu MaKH", new InvalidDataException("File không có cột MaKH và chưa chọn khóa học trên thanh tiêu đề để xác nhận tự điền."));
                return;
            }
            var answer = MessageBox.Show(OwnerWindow!,
                $"File Excel không có cột MaKH. Tự điền mã {selectedCourse.MaKH} cho tất cả dòng từ khóa học đang chọn?\n\nThao tác này sẽ được hiển thị rõ trong trạng thái nhập.",
                "Xác nhận điền MaKH", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
            try
            {
                await _shell.Workspace.ImportAsync(dialog.FileName, selectedCourse.MaKH, fillMissingCourseIds: true);
            }
            catch (Exception importException) { _shell.ReportError("Không nhập được Excel", importException); }
        }
        catch (Exception ex) { _shell.ReportError("Không nhập được Excel", ex); }

        _shell.RaiseStateChanged();
    }

    private async void ExportExcel_Click(object sender, RoutedEventArgs e)
    {
        ScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var selectedCourse = _shell.SelectedCourse;
        var defaultName = _shell.Workspace.Rows.Count > 0
            ? $"PhanLich_{selectedCourse?.MaKH ?? "Batch"}_{DateTime.Now:yyyyMMdd_HHmm}.xlsx"
            : $"Mau_PhanLichXe_{selectedCourse?.MaKH ?? "GPLX"}.xlsx";

        var dialog = new SaveFileDialog
        {
            Filter = "Excel Workbook (*.xlsx)|*.xlsx",
            DefaultExt = ".xlsx",
            FileName = defaultName
        };
        if (dialog.ShowDialog(OwnerWindow) != true) return;

        try
        {
            _shell.SetBusy(true, "Đang xuất file Excel…");
            await _shell.Workspace.ExportWorkbookAsync(dialog.FileName, selectedCourse, _shell.CourseTeachers, _shell.CourseVehicles);
            _shell.SetFooter($"Đã xuất file Excel tại: {dialog.FileName}");
        }
        catch (Exception ex) { _shell.ReportError("Không xuất được file Excel", ex); }
        finally { _shell.SetBusy(false); }
    }

    private async void Validate_Click(object sender, RoutedEventArgs e)
    {
        ScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        try
        {
            var settings = _shell.RequireActiveConnection();
            _shell.SetBusy(true, "Đang kiểm tra toàn bộ dòng dữ liệu và xung đột lịch trên SQL Server…");
            AppShellController.Log($"validation started: {_shell.Workspace.Rows.Count} rows");
            await _shell.Workspace.ValidateAsync(settings);
            AppShellController.Log($"validation summary: valid={_shell.Workspace.Summary.Valid}, warnings={_shell.Workspace.Summary.Warnings}, errors={_shell.Workspace.Summary.Errors}");
            ScheduleGrid.Items.Refresh();
        }
        catch (Exception ex) { _shell.ReportError("Kiểm tra lịch thất bại", ex); }
        finally { _shell.SetBusy(false); }
    }

    private async void Write_Click(object sender, RoutedEventArgs e)
    {
        ScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (_shell.IsBrowseOnlyMode)
        {
            _shell.RequestMessage("Phần mềm đang ở Chế độ Dò (Chỉ xem). Hãy nhấn giữ nút 'Chế độ Dò' 1 giây ở thanh bên trái để mở khóa ghi lịch.");
            return;
        }
        if (!_shell.Workspace.CanWrite || !_shell.CanWriteVehicleSchedules) return;

        SqlConnectionSettings settings;
        try { settings = _shell.RequireActiveConnection(); }
        catch (Exception ex) { _shell.RequestMessage(ex.Message); return; }

        var warningNote = _shell.Workspace.Summary.Warnings > 0
            ? $"\nLưu ý: Có {_shell.Workspace.Summary.Warnings} dòng cảnh báo (1 GV dạy nhiều xe trùng giờ do đang tắt chặn cứng)."
            : string.Empty;

        var confirm = MessageBox.Show(OwnerWindow!,
            $"Bạn sắp ghi {_shell.Workspace.Rows.Count} lịch sử dụng xe vào database.\nDatabase: {settings.Database}\nServer: {settings.Server}{warningNote}\n\nỨng dụng sẽ kiểm tra lại bằng Stored Procedure và ghi toàn bộ trong một transaction (all-or-nothing). Bạn có chắc chắn?",
            "Xác nhận ghi lịch", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            _shell.SetBusy(true, "Đang kiểm tra lại trên SQL Server và ghi batch…");
            AppShellController.Log($"batch insert started: {_shell.Workspace.Rows.Count} rows");
            var count = await _shell.Workspace.WriteAsync(settings);
            AppShellController.Log($"batch insert success: {count} rows");

            if (_shell.SelectedCourse is Course course)
                await _shell.Workspace.ReloadSchedulesAsync(settings, course.MaKH);
            await _shell.ReloadExplorerInternalAsync(settings);
            ScheduleGrid.Items.Refresh();
            _shell.SetFooter($"Đã ghi thành công {count} lịch sử dụng xe và đồng bộ lại toàn hệ thống.");
        }
        catch (Exception ex)
        {
            if (ex is ScheduleWriteException writeError)
                AppShellController.Log(writeError.OutcomeUnknown ? "batch insert outcome unknown; manual database check required" : "batch insert failed; rollback confirmed");
            else
                AppShellController.Log($"batch insert error: {ex.GetType().Name}");
            _shell.ReportError("Không ghi được batch lịch", ex);
        }
        finally { _shell.SetBusy(false); }
    }

    private void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        ScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var selected = ScheduleGrid.SelectedItems.OfType<ScheduleImportRow>().ToList();
        if (selected.Count == 0)
        {
            _shell.RequestMessage("Hãy chọn ít nhất một dòng trên bảng trước khi xóa.");
            return;
        }
        _shell.Workspace.RemoveRows(selected);
        _shell.RaiseStateChanged();
    }

    private void ClearAll_Click(object sender, RoutedEventArgs e)
    {
        ScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        _shell.Workspace.ClearRows();
        ScheduleGrid.Items.Refresh();
        _shell.RaiseStateChanged();
    }

    private void BlockTeacherCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        _shell.Workspace.BlockTeacherConflicts = BlockTeacherConflictCheck.IsChecked == true;
        _shell.RaiseStateChanged();
    }

    private void StatusFilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || ScheduleGrid is null || StatusFilterBox is null) return;
        if (CollectionViewSource.GetDefaultView(ScheduleGrid.ItemsSource) is not ICollectionView view) return;
        var filter = (StatusFilterBox.SelectedItem as ComboBoxItem)?.Content?.ToString();
        view.Filter = item => item is ScheduleImportRow row && (filter switch
        {
            "VALID" => row.Status == RowValidationStatus.Valid,
            "WARNING" => row.Status == RowValidationStatus.Warning,
            "ERROR" => row.Status == RowValidationStatus.Error,
            "PENDING" => row.Status == RowValidationStatus.Pending,
            _ => true
        });
        view.Refresh();
    }

    private void Grid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e) =>
        DataGridContextHelper.SelectRowUnderMouse(sender, e);

    private ScheduleImportRow? CurrentRow => ScheduleGrid.SelectedItem as ScheduleImportRow;

    private void CtxDuplicateRow_Click(object sender, RoutedEventArgs e)
    {
        ScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (CurrentRow is not { } row) return;
        var clone = _shell.Workspace.DuplicateRow(row);
        ScheduleGrid.SelectedItem = clone;
        ScheduleGrid.ScrollIntoView(clone);
        _shell.RaiseStateChanged();
    }

    private void CtxFillSelectedCourse_Click(object sender, RoutedEventArgs e)
    {
        ScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (_shell.SelectedCourse is not Course c)
        {
            _shell.RequestMessage("Hãy chọn khóa học trên thanh tiêu đề trước.");
            return;
        }
        var selected = ScheduleGrid.SelectedItems.OfType<ScheduleImportRow>().ToList();
        foreach (var r in selected) r.MaKH = c.MaKH;
        ScheduleGrid.Items.Refresh();
        _shell.RaiseStateChanged();
    }

    private void CtxInspectRowTeacher_Click(object sender, RoutedEventArgs e) =>
        _shell.NavigateAndFocusTeacher(CurrentRow?.MaGV);

    private void CtxInspectRowVehicle_Click(object sender, RoutedEventArgs e) =>
        _shell.NavigateAndFocusVehicle(CurrentRow?.BienSoXe);

    private void CtxCopyRowIssue_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard(CurrentRow?.IssuesText);
}

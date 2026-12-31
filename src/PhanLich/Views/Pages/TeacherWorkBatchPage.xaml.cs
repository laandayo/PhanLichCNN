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
using PhanLich.Views.Dialogs;

namespace PhanLich.Views.Pages;

public partial class TeacherWorkBatchPage : UserControl
{
    private readonly AppShellController _shell;
    private readonly List<(TrainingSubject Subject, CheckBox Box)> _subjectChecks = [];
    private string _loadedSubjectSignature = string.Empty;
    private bool _syncingChecks;

    public TeacherWorkBatchPage(AppShellController shell)
    {
        InitializeComponent();
        _shell = shell;
        WorkScheduleGrid.ItemsSource = CollectionViewSource.GetDefaultView(_shell.TeacherWorkWorkspace.Rows);

        _shell.StateChanged += RefreshFromShell;
        _shell.QuickBuilderStagingChanged += SyncStagingFromShell;
        SyncStagingFromShell();
        RefreshFromShell();
    }

    public void SyncStagingFromShell()
    {
        SingleTeacherBox.ItemsSource = _shell.CourseTeachers;
        if (!string.IsNullOrWhiteSpace(_shell.StagedWorkTeacherId))
        {
            var match = _shell.CourseTeachers.FirstOrDefault(t => string.Equals(t.MaGV, _shell.StagedWorkTeacherId, StringComparison.OrdinalIgnoreCase));
            if (match is not null) SingleTeacherBox.SelectedItem = match;
        }
        else if (_shell.CourseTeachers.Count > 0 && SingleTeacherBox.SelectedItem is null)
        {
            SingleTeacherBox.SelectedIndex = 0;
        }

        if (!string.IsNullOrWhiteSpace(_shell.QuickStartText)) WorkStartBox.Text = _shell.QuickStartText;
        if (!string.IsNullOrWhiteSpace(_shell.QuickEndText)) WorkEndBox.Text = _shell.QuickEndText;
    }

    public void RefreshFromShell()
    {
        RebuildSubjectCheckboxesIfNeeded();

        var idle = _shell.IsIdle;
        var canEnter = _shell.CanEnterScheduling;
        var hasCourse = _shell.SelectedCourse is not null;
        var hasRows = _shell.TeacherWorkWorkspace.Rows.Count > 0;

        ActiveCourseLabel.Text = _shell.SelectedCourse is Course c
            ? $"Khóa đang chọn: {c.DisplayName} ({_shell.CourseTeachers.Count} GV trong khóa)"
            : "Khóa đang chọn: (Chưa chọn — hãy chọn khóa trên thanh tiêu đề)";

        StatusBannerText.Text = _shell.TeacherWorkWorkspace.StatusMessage;
        var s = _shell.TeacherWorkWorkspace.Summary;
        SummaryText.Text = $"Tổng: {s.Total}  ·  Hợp lệ: {s.Valid}  ·  Lỗi: {s.Errors}";

        AddSingleBtn.IsEnabled = idle && canEnter && hasCourse;
        PopulateFreeBtn.IsEnabled = idle && canEnter && hasCourse;
        ApplyBulkBtn.IsEnabled = idle && hasRows;
        ImportBtn.IsEnabled = idle && canEnter;
        ExportBtn.IsEnabled = idle && canEnter;
        ValidateBtn.IsEnabled = idle && canEnter && hasRows;
        WriteBtn.IsEnabled = idle && _shell.TeacherWorkWorkspace.CanWrite && _shell.CanWriteTeacherWorkSchedules;
        WriteBtn.ToolTip = _shell.IsBrowseOnlyMode
            ? "Đang ở Chế độ Dò (Chỉ xem). Nhấn giữ nút 'Chế độ Dò' 1 giây ở thanh bên trái để mở khóa ghi dữ liệu."
            : "Ghi toàn bộ lịch làm việc giáo viên hợp lệ vào database.";
        DeleteSelectedBtn.IsEnabled = idle && hasRows;
        ClearAllBtn.IsEnabled = idle && hasRows;
    }

    private void ExportWordTkb_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new TheoryTimetableExportWindow(_shell)
        {
            Owner = Window.GetWindow(this)
        };
        dlg.ShowDialog();
    }

    private void RebuildSubjectCheckboxesIfNeeded()
    {
        var signature = string.Join("|", _shell.Subjects.Select(s => $"{s.Code}:{s.Name}"));
        if (signature == _loadedSubjectSignature) return;
        _loadedSubjectSignature = signature;

        _syncingChecks = true;
        try
        {
            SubjectsCheckPanel.Children.Clear();
            _subjectChecks.Clear();

            foreach (var subj in _shell.Subjects)
            {
                var cb = new CheckBox
                {
                    Content = subj.DisplayLabel,
                    IsChecked = true,
                    Margin = new Thickness(4, 3, 14, 3)
                };
                cb.Checked += SubjectCheck_Changed;
                cb.Unchecked += SubjectCheck_Changed;
                _subjectChecks.Add((subj, cb));
                SubjectsCheckPanel.Children.Add(cb);
            }

            if (_subjectChecks.Count > 0 && string.IsNullOrWhiteSpace(SubjectsCsvBox.Text))
            {
                SubjectsCsvBox.Text = string.Join(",", _subjectChecks.Select(x => x.Subject.Code));
            }
        }
        finally { _syncingChecks = false; }
    }

    private void SubjectCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingChecks) return;
        SubjectsCsvBox.Text = string.Join(",", _subjectChecks.Where(x => x.Box.IsChecked == true).Select(x => x.Subject.Code));
    }

    private void SelectAllSubjects_Click(object sender, RoutedEventArgs e)
    {
        _syncingChecks = true;
        try
        {
            foreach (var (_, box) in _subjectChecks) box.IsChecked = true;
        }
        finally { _syncingChecks = false; }
        SubjectsCsvBox.Text = string.Join(",", _subjectChecks.Select(x => x.Subject.Code));
    }

    private void UnselectAllSubjects_Click(object sender, RoutedEventArgs e)
    {
        _syncingChecks = true;
        try
        {
            foreach (var (_, box) in _subjectChecks) box.IsChecked = false;
        }
        finally { _syncingChecks = false; }
        SubjectsCsvBox.Text = string.Empty;
    }

    private string GetEffectiveSubjectsCsv() => SubjectsCsvBox.Text?.Trim() ?? string.Empty;

    private Window? OwnerWindow => Window.GetWindow(this);

    private void AddSingleTeacher_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.SelectedCourse is not Course course)
        {
            _shell.RequestMessage("Hãy chọn khóa học trên thanh tiêu đề trước.");
            return;
        }
        if (!ScheduleDateParser.TryParse(WorkStartBox.Text, out var start) || !ScheduleDateParser.TryParse(WorkEndBox.Text, out var end))
        {
            _shell.RequestMessage("Ngày bắt đầu / Ngày kết thúc chưa đúng định dạng dd/MM/yyyy HH:mm.");
            return;
        }
        var subjectsCsv = GetEffectiveSubjectsCsv();
        if (string.IsNullOrWhiteSpace(subjectsCsv))
        {
            _shell.RequestMessage("Hãy tích chọn ít nhất một môn học giảng dạy (hoặc nhập mã môn vào ô Chuỗi mã môn).");
            return;
        }
        var teacher = SingleTeacherBox.SelectedItem as Teacher;
        _shell.TeacherWorkWorkspace.AddManualRow(course.MaKH, teacher, start, end, subjectsCsv, WorkNoteBox.Text);
        _shell.RaiseStateChanged();
    }

    private async void PopulateAllFree_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.SelectedCourse is not Course course)
        {
            _shell.RequestMessage("Hãy chọn khóa học trên thanh tiêu đề trước.");
            return;
        }
        if (_shell.CourseTeachers.Count == 0)
        {
            _shell.RequestMessage("Khóa học này chưa được gán giáo viên nào. Hãy vào mục Quản lý khóa học để gán giáo viên vào khóa trước.");
            return;
        }
        if (!ScheduleDateParser.TryParse(WorkStartBox.Text, out var start) || !ScheduleDateParser.TryParse(WorkEndBox.Text, out var end))
        {
            _shell.RequestMessage("Hãy nhập khung giờ Từ / Đến đúng định dạng dd/MM/yyyy HH:mm.");
            return;
        }
        if (start >= end)
        {
            _shell.RequestMessage("Thời gian bắt đầu phải nhỏ hơn thời gian kết thúc.");
            return;
        }
        var subjectsCsv = GetEffectiveSubjectsCsv();
        if (string.IsNullOrWhiteSpace(subjectsCsv))
        {
            _shell.RequestMessage("Hãy tích chọn ít nhất một môn học giảng dạy trước khi nạp danh sách giáo viên.");
            return;
        }

        try
        {
            var settings = _shell.RequireActiveConnection();
            if (!_shell.Workspace.ExplorerLoaded)
            {
                _shell.SetBusy(true, "Đang tải lịch làm việc giáo viên toàn hệ thống để lọc người rảnh…");
                await _shell.ReloadExplorerInternalAsync(settings);
            }

            var (added, skipped) = _shell.TeacherWorkWorkspace.PopulateAllFreeCourseTeachers(
                course,
                _shell.CourseTeachers,
                _shell.Workspace.RawTeacherWorkSchedules,
                start,
                end,
                subjectsCsv,
                WorkNoteBox.Text);

            if (added == 0)
            {
                _shell.RequestMessage($"Không có giáo viên nào của khóa còn rảnh lịch làm việc trong khung giờ này (đã bỏ qua {skipped} GV đang bận hoặc đã có trên bảng nháp).");
            }
            _shell.RaiseStateChanged();
        }
        catch (Exception ex) { _shell.ReportError("Không thể nạp danh sách giáo viên rảnh", ex); }
        finally { _shell.SetBusy(false); }
    }

    private void ApplyBulkAll_Click(object sender, RoutedEventArgs e)
    {
        WorkScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (_shell.TeacherWorkWorkspace.Rows.Count == 0) return;
        if (!ScheduleDateParser.TryParse(WorkStartBox.Text, out var start) || !ScheduleDateParser.TryParse(WorkEndBox.Text, out var end))
        {
            _shell.RequestMessage("Hãy nhập khung giờ Từ / Đến hợp lệ (dd/MM/yyyy HH:mm) trước khi áp dụng đồng loạt.");
            return;
        }
        var subjectsCsv = GetEffectiveSubjectsCsv();
        if (string.IsNullOrWhiteSpace(subjectsCsv))
        {
            _shell.RequestMessage("Hãy tích chọn ít nhất một môn học giảng dạy trước khi áp dụng đồng loạt.");
            return;
        }

        _shell.TeacherWorkWorkspace.ApplyBulkFields(start, end, subjectsCsv, WorkNoteBox.Text, _shell.SelectedCourse?.MaKH);
        WorkScheduleGrid.Items.Refresh();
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

        WorkScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        _shell.TeacherWorkWorkspace.ClearRows();
        var selectedCourse = _shell.SelectedCourse;
        var defaultSubjects = GetEffectiveSubjectsCsv();

        try
        {
            await _shell.TeacherWorkWorkspace.ImportAsync(dialog.FileName, selectedCourse?.MaKH, fillMissingCourseIds: false, defaultSubjectsCsv: defaultSubjects);
        }
        catch (InvalidDataException ex) when (ex.Message.Contains("Thiếu cột MaKH", StringComparison.OrdinalIgnoreCase))
        {
            if (selectedCourse is null)
            {
                _shell.ReportError("Excel thiếu MaKH", new InvalidDataException("File không có cột MaKH và chưa chọn khóa học trên thanh tiêu đề để xác nhận tự điền."));
                return;
            }
            var answer = MessageBox.Show(OwnerWindow!,
                $"File Excel không có cột MaKH. Tự điền mã {selectedCourse.MaKH} cho tất cả dòng từ khóa học đang chọn?",
                "Xác nhận điền MaKH", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
            try
            {
                await _shell.TeacherWorkWorkspace.ImportAsync(dialog.FileName, selectedCourse.MaKH, fillMissingCourseIds: true, defaultSubjectsCsv: defaultSubjects);
            }
            catch (Exception importException) { _shell.ReportError("Không nhập được Excel lịch giáo viên", importException); }
        }
        catch (Exception ex) { _shell.ReportError("Không nhập được Excel lịch giáo viên", ex); }

        _shell.RaiseStateChanged();
    }

    private async void ExportExcel_Click(object sender, RoutedEventArgs e)
    {
        WorkScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var selectedCourse = _shell.SelectedCourse;
        var defaultName = _shell.TeacherWorkWorkspace.Rows.Count > 0
            ? $"PhanLichGiaoVien_{selectedCourse?.MaKH ?? "Batch"}_{DateTime.Now:yyyyMMdd_HHmm}.xlsx"
            : $"Mau_PhanLichGiaoVien_{selectedCourse?.MaKH ?? "GPLX"}.xlsx";

        var dialog = new SaveFileDialog
        {
            Filter = "Excel Workbook (*.xlsx)|*.xlsx",
            DefaultExt = ".xlsx",
            FileName = defaultName
        };
        if (dialog.ShowDialog(OwnerWindow) != true) return;

        try
        {
            _shell.SetBusy(true, "Đang xuất file Excel lịch làm việc giáo viên…");
            await _shell.TeacherWorkWorkspace.ExportWorkbookAsync(
                dialog.FileName,
                selectedCourse,
                _shell.CourseTeachers,
                _shell.Subjects,
                GetEffectiveSubjectsCsv());
            _shell.SetFooter($"Đã xuất file Excel lịch giáo viên tại: {dialog.FileName}");
        }
        catch (Exception ex) { _shell.ReportError("Không xuất được file Excel", ex); }
        finally { _shell.SetBusy(false); }
    }

    private async void Validate_Click(object sender, RoutedEventArgs e)
    {
        WorkScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        try
        {
            var settings = _shell.RequireActiveConnection();
            _shell.SetBusy(true, "Đang kiểm tra Batch lịch làm việc giáo viên trên SQL Server…");
            AppShellController.Log($"teacher work validation started: {_shell.TeacherWorkWorkspace.Rows.Count} rows");
            await _shell.TeacherWorkWorkspace.ValidateAsync(settings);
            AppShellController.Log($"teacher work validation summary: valid={_shell.TeacherWorkWorkspace.Summary.Valid}, errors={_shell.TeacherWorkWorkspace.Summary.Errors}");
            WorkScheduleGrid.Items.Refresh();
        }
        catch (Exception ex) { _shell.ReportError("Kiểm tra lịch giáo viên thất bại", ex); }
        finally { _shell.SetBusy(false); }
    }

    private async void Write_Click(object sender, RoutedEventArgs e)
    {
        WorkScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (_shell.IsBrowseOnlyMode)
        {
            _shell.RequestMessage("Phần mềm đang ở Chế độ Dò (Chỉ xem). Hãy nhấn giữ nút 'Chế độ Dò' 1 giây ở thanh bên trái để mở khóa ghi lịch.");
            return;
        }
        if (!_shell.TeacherWorkWorkspace.CanWrite || !_shell.CanWriteTeacherWorkSchedules) return;

        SqlConnectionSettings settings;
        try { settings = _shell.RequireActiveConnection(); }
        catch (Exception ex) { _shell.RequestMessage(ex.Message); return; }

        var confirm = MessageBox.Show(OwnerWindow!,
            $"Bạn sắp ghi {_shell.TeacherWorkWorkspace.Rows.Count} lịch làm việc giáo viên vào database.\nDatabase: {settings.Database}\nServer: {settings.Server}\n\nỨng dụng sẽ kiểm tra lại bằng Stored Procedure usp_CheckWarningLichLVGiaoVien và ghi nguyên tử toàn bộ bằng usp_LichLV_KhoaHoc_GiaoVien_Insert (all-or-nothing). Bạn có chắc chắn?",
            "Xác nhận ghi lịch giáo viên", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            _shell.SetBusy(true, "Đang kiểm tra lại trên SQL Server và ghi batch lịch làm việc giáo viên…");
            AppShellController.Log($"teacher work batch insert started: {_shell.TeacherWorkWorkspace.Rows.Count} rows");
            var count = await _shell.TeacherWorkWorkspace.WriteAsync(settings);
            AppShellController.Log($"teacher work batch insert success: {count} rows");

            if (_shell.SelectedCourse is Course course)
            {
                var hasSubjCols = _shell.Capabilities?.HasKhoaHocGiaoVienSubjectColumns == true;
                await _shell.TeacherWorkWorkspace.ReloadCourseWorkSchedulesAsync(settings, course.MaKH, hasSubjCols);
            }
            await _shell.ReloadExplorerInternalAsync(settings);
            WorkScheduleGrid.Items.Refresh();
            _shell.SetFooter($"Đã ghi thành công {count} lịch làm việc giáo viên và đồng bộ lại toàn hệ thống.");
        }
        catch (Exception ex)
        {
            if (ex is ScheduleWriteException writeError)
                AppShellController.Log(writeError.OutcomeUnknown ? "teacher work batch outcome unknown; manual database check required" : "teacher work batch failed; rollback confirmed");
            else
                AppShellController.Log($"teacher work batch error: {ex.GetType().Name}");
            _shell.ReportError("Không ghi được batch lịch làm việc giáo viên", ex);
        }
        finally { _shell.SetBusy(false); }
    }

    private void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        WorkScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var selected = WorkScheduleGrid.SelectedItems.OfType<TeacherWorkImportRow>().ToList();
        if (selected.Count == 0)
        {
            _shell.RequestMessage("Hãy chọn ít nhất một dòng trên bảng trước khi xóa.");
            return;
        }
        _shell.TeacherWorkWorkspace.RemoveRows(selected);
        _shell.RaiseStateChanged();
    }

    private void ClearAll_Click(object sender, RoutedEventArgs e)
    {
        WorkScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        _shell.TeacherWorkWorkspace.ClearRows();
        WorkScheduleGrid.Items.Refresh();
        _shell.RaiseStateChanged();
    }

    private void FilterStatusBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || WorkScheduleGrid is null || FilterStatusBox is null) return;
        if (CollectionViewSource.GetDefaultView(WorkScheduleGrid.ItemsSource) is not ICollectionView view) return;
        var filter = (FilterStatusBox.SelectedItem as ComboBoxItem)?.Content?.ToString();
        view.Filter = item => item is TeacherWorkImportRow row && (filter switch
        {
            "VALID" => row.Status == RowValidationStatus.Valid,
            "ERROR" => row.Status == RowValidationStatus.Error,
            "PENDING" => row.Status == RowValidationStatus.Pending,
            _ => true
        });
        view.Refresh();
    }

    private void Grid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e) =>
        DataGridContextHelper.SelectRowUnderMouse(sender, e);

    private TeacherWorkImportRow? CurrentRow => WorkScheduleGrid.SelectedItem as TeacherWorkImportRow;

    private void CtxApplySubjectsToSelected_Click(object sender, RoutedEventArgs e)
    {
        WorkScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var subjectsCsv = GetEffectiveSubjectsCsv();
        if (string.IsNullOrWhiteSpace(subjectsCsv))
        {
            _shell.RequestMessage("Hãy tích chọn ít nhất một môn học giảng dạy ở phía trên trước.");
            return;
        }
        var selected = WorkScheduleGrid.SelectedItems.OfType<TeacherWorkImportRow>().ToList();
        if (selected.Count == 0) return;
        _shell.TeacherWorkWorkspace.ApplyBulkFields(null, null, subjectsCsv, null, null, selected);
        WorkScheduleGrid.Items.Refresh();
        _shell.RaiseStateChanged();
    }

    private void CtxFillCourseToSelected_Click(object sender, RoutedEventArgs e)
    {
        WorkScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (_shell.SelectedCourse is not Course c)
        {
            _shell.RequestMessage("Hãy chọn khóa học trên thanh tiêu đề trước.");
            return;
        }
        var selected = WorkScheduleGrid.SelectedItems.OfType<TeacherWorkImportRow>().ToList();
        foreach (var r in selected) r.MaKH = c.MaKH;
        WorkScheduleGrid.Items.Refresh();
        _shell.RaiseStateChanged();
    }

    private void CtxDuplicateRow_Click(object sender, RoutedEventArgs e)
    {
        WorkScheduleGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (CurrentRow is not { } row) return;
        var clone = _shell.TeacherWorkWorkspace.DuplicateRow(row);
        WorkScheduleGrid.SelectedItem = clone;
        WorkScheduleGrid.ScrollIntoView(clone);
        _shell.RaiseStateChanged();
    }

    private void CtxInspectTeacher_Click(object sender, RoutedEventArgs e) =>
        _shell.NavigateAndFocusTeacher(CurrentRow?.MaGV);

    private void CtxCopyIssue_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard(CurrentRow?.IssuesText);
}

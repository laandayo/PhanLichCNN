using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PhanLich.Models;
using PhanLich.Services;
using PhanLich.ViewModels;

namespace PhanLich.Views.Dialogs;

public partial class TheoryTimetableExportWindow : Window
{
    private readonly AppShellController _shell;
    private readonly ObservableCollection<SkippedHolidayItem> _skippedHolidays = [];
    private readonly ObservableCollection<TheoryTimetablePreviewRow> _previewRows = [];
    private readonly List<string> _teacherNames = [];
    private TheoryTimetablePageSetup _pageSetup = new();
    private bool _syncingUi;

    public TheoryTimetableExportWindow(AppShellController shell)
    {
        InitializeComponent();
        _shell = shell;

        SkippedHolidaysList.ItemsSource = _skippedHolidays;
        PreviewGrid.ItemsSource = _previewRows;
        AppendCourseBox.ItemsSource = _shell.AllCourses;

        _syncingUi = true;
        try
        {
            if (_shell.SelectedCourse is Course c)
            {
                HangClassesBox.Text = !string.IsNullOrWhiteSpace(c.TenKH) ? c.TenKH : c.MaKH;
                StartDatePicker.SelectedDate = c.NgayKG ?? DateTime.Today;
            }
            else
            {
                StartDatePicker.SelectedDate = DateTime.Today;
            }

            HolidayFromPicker.SelectedDate = StartDatePicker.SelectedDate ?? DateTime.Today;
            HolidayToPicker.SelectedDate = StartDatePicker.SelectedDate ?? DateTime.Today;
        }
        finally
        {
            _syncingUi = false;
        }

        Loaded += async (_, _) =>
        {
            await LoadTeachersFromDbAsync();
            RebuildPreview();
        };
    }

    private async Task LoadTeachersFromDbAsync()
    {
        var collected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var t in _shell.Workspace.AllCenterTeachers)
        {
            if (!string.IsNullOrWhiteSpace(t.DisplayName))
                collected.Add(t.DisplayName.Trim());
        }

        foreach (var t in _shell.CourseTeachers)
        {
            if (!string.IsNullOrWhiteSpace(t.DisplayName))
                collected.Add(t.DisplayName.Trim());
        }

        if (collected.Count == 0 && _shell.LastSuccessfulSettings is not null)
        {
            try
            {
                var (allTeachers, _) = await _shell.Database.LoadAllActiveResourcesAsync(_shell.LastSuccessfulSettings);
                foreach (var t in allTeachers)
                {
                    if (!string.IsNullOrWhiteSpace(t.DisplayName))
                        collected.Add(t.DisplayName.Trim());
                }
            }
            catch
            {
                // Ignore if offline or restricted; user can still type teacher manually
            }
        }

        var viComparer = StringComparer.Create(CultureInfo.GetCultureInfo("vi-VN"), ignoreCase: true);
        _teacherNames.Clear();
        _teacherNames.AddRange(collected.OrderBy(n => n, viComparer));

        _syncingUi = true;
        try
        {
            foreach (var box in AllTeacherBoxes())
                box.ItemsSource = _teacherNames;

            var preferred = _shell.CourseTeachers.FirstOrDefault()?.DisplayName
                            ?? _teacherNames.FirstOrDefault()
                            ?? string.Empty;

            if (!string.IsNullOrWhiteSpace(preferred))
            {
                MainTeacherBox.Text = preferred;
                foreach (var box in PerSubjectBoxes())
                    box.Text = preferred;
            }
        }
        finally
        {
            _syncingUi = false;
        }

        TeacherSourceText.Text = _teacherNames.Count > 0
            ? $"Đã nạp {_teacherNames.Count} giáo viên từ database (có thể chọn hoặc gõ tay)."
            : "Chưa tải được danh sách giáo viên từ DB — bạn có thể gõ tay trực tiếp.";
    }

    private ComboBox[] PerSubjectBoxes() =>
        [Subj1TeacherBox, Subj2TeacherBox, Subj3TeacherBox, Subj4TeacherBox, Subj5TeacherBox];

    private ComboBox[] AllTeacherBoxes() =>
        [MainTeacherBox, Subj1TeacherBox, Subj2TeacherBox, Subj3TeacherBox, Subj4TeacherBox, Subj5TeacherBox];

    private HashSet<DayOfWeek> GetAllowedWeekdays()
    {
        var set = new HashSet<DayOfWeek>();
        if (MonCheck.IsChecked == true) set.Add(DayOfWeek.Monday);
        if (TueCheck.IsChecked == true) set.Add(DayOfWeek.Tuesday);
        if (WedCheck.IsChecked == true) set.Add(DayOfWeek.Wednesday);
        if (ThuCheck.IsChecked == true) set.Add(DayOfWeek.Thursday);
        if (FriCheck.IsChecked == true) set.Add(DayOfWeek.Friday);
        if (SatCheck.IsChecked == true) set.Add(DayOfWeek.Saturday);
        if (SunCheck.IsChecked == true) set.Add(DayOfWeek.Sunday);
        return set;
    }

    private Dictionary<int, string> BuildTeacherMap() => new()
    {
        [1] = (Subj1TeacherBox.Text ?? string.Empty).Trim(),
        [2] = (Subj2TeacherBox.Text ?? string.Empty).Trim(),
        [3] = (Subj3TeacherBox.Text ?? string.Empty).Trim(),
        [4] = (Subj4TeacherBox.Text ?? string.Empty).Trim(),
        [5] = (Subj5TeacherBox.Text ?? string.Empty).Trim()
    };

    private void RebuildPreview()
    {
        if (!IsLoaded || _syncingUi) return;

        var startDate = StartDatePicker.SelectedDate?.Date ?? DateTime.Today;
        var weekdays = GetAllowedWeekdays();
        if (weekdays.Count == 0)
        {
            PreviewSummaryText.Text = "⚠ Hãy chọn ít nhất 1 thứ học trong tuần.";
            return;
        }

        try
        {
            var skips = _skippedHolidays.Select(h => h.Date.Date).ToHashSet();
            var rows = TheoryTimetableWordService.BuildScheduleRows(startDate, weekdays, skips, BuildTeacherMap());

            _previewRows.Clear();
            foreach (var r in rows)
            {
                r.PropertyChanged += (_, _) => UpdateSummaryOnly();
                _previewRows.Add(r);
            }
            UpdateSummaryOnly();
        }
        catch (Exception ex)
        {
            PreviewSummaryText.Text = $"⚠ {ex.Message}";
        }
    }

    private void UpdateSummaryOnly()
    {
        var dated = _previewRows.Where(r => !r.IsStaticExamRow && r.Date is not null).Select(r => r.Date!.Value).ToList();
        if (dated.Count == 0)
        {
            PreviewSummaryText.Text = "Thời gian áp dụng: —";
            return;
        }

        var first = dated.Min();
        var last = dated.Max();
        var skipPart = _skippedHolidays.Count > 0 ? $" · Bỏ qua {_skippedHolidays.Count} ngày nghỉ" : string.Empty;
        PreviewSummaryText.Text =
            $"Thời gian áp dụng: {first:dd/MM/yyyy} đến ngày {last:dd/MM/yyyy} ({TheoryTimetableWordService.RequiredTeachingDays} ngày học){skipPart}";
    }

    private void AppendCourse_Click(object sender, RoutedEventArgs e)
    {
        if (AppendCourseBox.SelectedItem is not Course c) return;
        var token = !string.IsNullOrWhiteSpace(c.TenKH) ? c.TenKH.Trim() : c.MaKH.Trim();
        var current = HangClassesBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(current))
        {
            HangClassesBox.Text = token;
        }
        else if (!current.Contains(token, StringComparison.OrdinalIgnoreCase))
        {
            HangClassesBox.Text = $"{current}, {token}";
        }
    }

    private void HeaderField_Changed(object sender, TextChangedEventArgs e)
    {
        // Live field only; applied on export
    }

    private void MainTeacher_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        if (MainTeacherBox.SelectedItem is string name)
            ApplyMainTeacherToAllSubjects(name);
    }

    private void MainTeacher_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        ApplyMainTeacherToAllSubjects(MainTeacherBox.Text);
    }

    private void ApplyMainTeacherToAllSubjects(string? name)
    {
        var clean = name?.Trim() ?? string.Empty;
        _syncingUi = true;
        try
        {
            foreach (var box in PerSubjectBoxes())
                box.Text = clean;
            foreach (var row in _previewRows.Where(r => !r.IsStaticExamRow))
                row.TeacherName = clean;
        }
        finally
        {
            _syncingUi = false;
        }
    }

    private void PerSubjectTeacher_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        SyncPerSubjectTeachersToRows();
    }

    private void PerSubjectTeacher_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        SyncPerSubjectTeachersToRows();
    }

    private void SyncPerSubjectTeachersToRows()
    {
        var map = BuildTeacherMap();
        foreach (var row in _previewRows.Where(r => !r.IsStaticExamRow))
        {
            if (map.TryGetValue(row.SubjectNumber, out var t))
                row.TeacherName = t;
        }
    }

    private void ScheduleConfig_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        RebuildPreview();
    }

    private void Weekday_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        RebuildPreview();
    }

    private void AddHolidayRange_Click(object sender, RoutedEventArgs e)
    {
        if (HolidayFromPicker.SelectedDate is not DateTime fromDate)
            return;
        var toDate = HolidayToPicker.SelectedDate?.Date ?? fromDate.Date;
        if (toDate < fromDate.Date)
            (fromDate, toDate) = (toDate, fromDate.Date);

        if ((toDate - fromDate.Date).TotalDays > 120)
        {
            MessageBox.Show(this, "Chỉ nên thêm đợt nghỉ tối đa 120 ngày mỗi lần.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var existingSet = _skippedHolidays.Select(h => h.Date.Date).ToHashSet();
        var cur = fromDate.Date;
        while (cur <= toDate)
        {
            if (existingSet.Add(cur))
                _skippedHolidays.Add(new SkippedHolidayItem(cur));
            cur = cur.AddDays(1);
        }

        SortHolidays();
        RebuildPreview();
    }

    private void SuggestHolidays_Click(object sender, RoutedEventArgs e)
    {
        var startYear = (StartDatePicker.SelectedDate ?? DateTime.Today).Year;
        var existingSet = _skippedHolidays.Select(h => h.Date.Date).ToHashSet();
        foreach (var item in TheoryTimetableWordService.SuggestSolarHolidays(startYear))
        {
            if (existingSet.Add(item.Date.Date))
                _skippedHolidays.Add(item);
        }
        SortHolidays();
        RebuildPreview();
    }

    private void ClearHolidays_Click(object sender, RoutedEventArgs e)
    {
        _skippedHolidays.Clear();
        RebuildPreview();
    }

    private void RemoveHoliday_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: SkippedHolidayItem item })
        {
            _skippedHolidays.Remove(item);
            RebuildPreview();
        }
    }

    private void SortHolidays()
    {
        var sorted = _skippedHolidays.OrderBy(h => h.Date).ToList();
        _skippedHolidays.Clear();
        foreach (var item in sorted)
            _skippedHolidays.Add(item);
    }

    private TheoryTimetableExportOptions? BuildCurrentOptions()
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        SyncPerSubjectTeachersToRows();

        var dated = _previewRows.Where(r => !r.IsStaticExamRow && r.Date is not null).ToList();
        if (dated.Count == 0)
        {
            MessageBox.Show(this, "Chưa có dữ liệu lịch để xuất / in. Hãy kiểm tra lại Ngày bắt đầu và Các thứ học.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }

        var startDate = dated.Min(r => r.Date!.Value);
        var endDate = dated.Max(r => r.Date!.Value);
        return new TheoryTimetableExportOptions(
            HangClassesText: HangClassesBox.Text ?? string.Empty,
            TeacherBySubject: BuildTeacherMap(),
            Rows: _previewRows.ToList(),
            AppliedStartDate: startDate,
            AppliedEndDate: endDate,
            PageSetup: _pageSetup.Clone());
    }

    private string? DoExportToWord()
    {
        var options = BuildCurrentOptions();
        if (options is null)
            return null;

        var defaultName = $"TKB_LyThuyet_{DateTime.Now:ddMMyyyy_HHmm}.docx";
        var dlg = new SaveFileDialog
        {
            Title = "Lưu file Thời khóa biểu Word (.docx)",
            Filter = "Word Document (*.docx)|*.docx",
            FileName = defaultName
        };
        if (dlg.ShowDialog(this) != true)
            return null;

        TheoryTimetableWordService.ExportToFile(dlg.FileName, options);
        return dlg.FileName;
    }

    private void ExportWord_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = DoExportToWord();
            if (path is null) return;

            var ask = MessageBox.Show(
                this,
                $"Đã xuất file Word thành công (đã căn giữa ngang trang):\n{path}\n\nBạn có muốn mở file ngay bằng Microsoft Word không?",
                "Xuất TKB Word thành công",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);
            if (ask == MessageBoxResult.Yes)
                OpenFileSafely(path);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Xuất file Word thất bại:\n{ex.Message}", "Lỗi xuất Word", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenPrintPreview_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var options = BuildCurrentOptions();
            if (options is null) return;

            var previewDlg = new TheoryTimetablePrintPreviewWindow(options)
            {
                Owner = this
            };
            previewDlg.ShowDialog();
            _pageSetup = previewDlg.CurrentPageSetup.Clone();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không mở được bản xem trước in:\n{ex.Message}", "Lỗi xem trước in", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static void OpenFileSafely(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch { }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}

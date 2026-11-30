using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PhanLich.Models;
using PhanLich.ViewModels;
using PhanLich.Views.Controls;

namespace PhanLich.Views.Pages;

public partial class TeacherSchedulePage : UserControl
{
    private readonly AppShellController _shell;
    private string? _lastCalendarTeacherId;
    private bool _syncingUi;

    public TeacherSchedulePage(AppShellController shell)
    {
        InitializeComponent();
        _shell = shell;
        TeacherListGrid.ItemsSource = _shell.Workspace.TeacherAvailabilities;
        TeacherVehicleSchedulesGrid.ItemsSource = _shell.Workspace.SelectedTeacherVehicleSchedules;
        TeacherWorkSchedulesGrid.ItemsSource = _shell.Workspace.SelectedTeacherWorkSchedules;

        _shell.StateChanged += RefreshFromShell;
        _shell.FocusTeacherRequested += FocusTeacherById;
        RefreshFromShell();
    }

    public void RefreshFromShell()
    {
        _syncingUi = true;
        try
        {
            if (!StartBox.IsKeyboardFocusWithin) StartBox.Text = _shell.WindowStartText;
            if (!EndBox.IsKeyboardFocusWithin) EndBox.Text = _shell.WindowEndText;
            if (!SearchBox.IsKeyboardFocusWithin) SearchBox.Text = _shell.SearchKeyword;
            OnlyCourseCheck.IsChecked = _shell.OnlySelectedCourseResources;
            OnlyFreeCheck.IsChecked = _shell.OnlyFreeTeachers;

            FilterSummaryText.Text = !string.IsNullOrWhiteSpace(_shell.WindowStartText) && !string.IsNullOrWhiteSpace(_shell.WindowEndText)
                ? $"({_shell.WindowStartText} → {_shell.WindowEndText})"
                : "(Đang xem toàn thời gian)";

            if (TeacherListGrid.SelectedItem is null && _shell.Workspace.TeacherAvailabilities.Count > 0)
                TeacherListGrid.SelectedIndex = 0;
            else
                SyncSelectedTeacherCalendar(autoJump: false);
        }
        finally { _syncingUi = false; }
    }

    public void FocusTeacherById(string maGV)
    {
        var match = _shell.Workspace.TeacherAvailabilities
            .FirstOrDefault(t => string.Equals(t.MaGV, maGV, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            TeacherListGrid.SelectedItem = match;
            TeacherListGrid.ScrollIntoView(match);
        }
        else
        {
            _shell.Workspace.SelectTeacherForDetail(maGV);
            SelectedTeacherTitle.Text = $"Giáo viên: {maGV}";
            SelectedTeacherSub.Text = "Đang xem lịch chi tiết xuyên khóa học.";
            SyncSelectedTeacherCalendar(autoJump: true);
        }
    }

    private void ViewMode_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || TeacherCalendarView is null || TeacherTablesPanel is null) return;
        var showCal = ViewCalendarRadio.IsChecked == true;
        TeacherCalendarView.Visibility = showCal ? Visibility.Visible : Visibility.Collapsed;
        TeacherTablesPanel.Visibility = showCal ? Visibility.Collapsed : Visibility.Visible;
    }

    private void FilterText_Changed(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        var prevId = (TeacherListGrid.SelectedItem as TeacherAvailabilityRow)?.MaGV;
        _shell.WindowStartText = StartBox.Text;
        _shell.WindowEndText = EndBox.Text;
        _shell.SearchKeyword = SearchBox.Text;
        _shell.RefreshExplorerPresentation();
        ReselectTeacher(prevId);
    }

    private void FilterCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        var prevId = (TeacherListGrid.SelectedItem as TeacherAvailabilityRow)?.MaGV;
        _shell.OnlySelectedCourseResources = OnlyCourseCheck.IsChecked == true;
        _shell.OnlyFreeTeachers = OnlyFreeCheck.IsChecked == true;
        _shell.RefreshExplorerPresentation();
        ReselectTeacher(prevId);
    }

    private void ReselectTeacher(string? prevId)
    {
        if (!string.IsNullOrWhiteSpace(prevId))
        {
            var found = _shell.Workspace.TeacherAvailabilities.FirstOrDefault(t => string.Equals(t.MaGV, prevId, StringComparison.OrdinalIgnoreCase));
            if (found is not null) { TeacherListGrid.SelectedItem = found; return; }
        }
        if (_shell.Workspace.TeacherAvailabilities.Count > 0)
            TeacherListGrid.SelectedIndex = 0;
    }

    private void UseCourseWindow_Click(object sender, RoutedEventArgs e) => _shell.ApplySelectedCourseWindowToExplorer();
    private void ClearWindow_Click(object sender, RoutedEventArgs e) => _shell.ClearExplorerWindowFilter();

    private void TeacherListGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TeacherListGrid.SelectedItem is not TeacherAvailabilityRow row)
        {
            _shell.Workspace.SelectTeacherForDetail(null);
            TeacherCalendarView.SetEvents([], showWorkLegend: true, autoJumpToRelevantMonth: false);
            return;
        }
        _shell.Workspace.SelectTeacherForDetail(row.MaGV);
        SelectedTeacherTitle.Text = $"{row.MaGV} — {row.TenGV} ({row.WindowStatusText})";
        SelectedTeacherSub.Text = $"{row.ConflictDetail} · Hạng ĐT: {row.LoaiHinhDaoTao ?? "—"} · Lịch xe: {row.ActiveVehicleScheduleCount}, lịch làm việc: {row.ActiveWorkScheduleCount}.";

        var switchedTeacher = !string.Equals(_lastCalendarTeacherId, row.MaGV, StringComparison.OrdinalIgnoreCase);
        _lastCalendarTeacherId = row.MaGV;
        SyncSelectedTeacherCalendar(autoJump: switchedTeacher);
    }

    private void SyncSelectedTeacherCalendar(bool autoJump)
    {
        var items = new List<CalendarEventItem>();
        foreach (var v in _shell.Workspace.SelectedTeacherVehicleSchedules)
        {
            var courseShort = string.IsNullOrWhiteSpace(v.TenKH) ? v.MaKH : v.TenKH;
            items.Add(new CalendarEventItem(
                CalendarEventKind.VehicleSchedule,
                $"🚗 {v.BienSoXe} · {courseShort}",
                $"[Lịch Xe] Khóa {v.CourseDisplay} · Xe {v.BienSoXe} · {v.NgayBD:dd/MM/yyyy HH:mm} → {v.NgayKT:dd/MM/yyyy HH:mm}",
                v.NgayBD,
                v.NgayKT));
        }

        foreach (var w in _shell.Workspace.SelectedTeacherWorkSchedules)
        {
            var courseShort = string.IsNullOrWhiteSpace(w.TenKH) ? w.MaKH : w.TenKH;
            var subjNote = string.IsNullOrWhiteSpace(w.TenMonHoc) ? "" : $" · Môn: {w.TenMonHoc}";
            items.Add(new CalendarEventItem(
                CalendarEventKind.TeacherWorkSchedule,
                $"📚 LV · {courseShort}",
                $"[Lịch Giáo viên] Khóa {w.CourseDisplay} · {w.NgayBD:dd/MM/yyyy HH:mm} → {w.NgayKT:dd/MM/yyyy HH:mm}{subjNote}",
                w.NgayBD,
                w.NgayKT));
        }

        DateTime? prefDate = ScheduleDateParser.TryParse(_shell.WindowStartText, out var ws)
            ? ws
            : _shell.SelectedCourse?.NgayKG;

        TeacherCalendarView.SetEvents(items, showWorkLegend: true, preferredFocusDate: prefDate, autoJumpToRelevantMonth: autoJump);
    }

    private void Grid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e) =>
        DataGridContextHelper.SelectRowUnderMouse(sender, e);

    private void CtxStageTeacher_Click(object sender, RoutedEventArgs e)
    {
        if (TeacherListGrid.SelectedItem is not TeacherAvailabilityRow row)
        {
            _shell.RequestMessage("Hãy chọn một giáo viên ở danh sách bên trái trước.");
            return;
        }
        _shell.StageForQuickSchedule(row.MaGV, null, navigateToBatch: true);
    }

    private void CtxStageTeacherWork_Click(object sender, RoutedEventArgs e)
    {
        if (TeacherListGrid.SelectedItem is not TeacherAvailabilityRow row)
        {
            _shell.RequestMessage("Hãy chọn một giáo viên ở danh sách bên trái trước.");
            return;
        }
        _shell.StageForTeacherWorkSchedule(row.MaGV, navigateToWorkPage: true);
    }

    private void CtxToggleOnlyFree_Click(object sender, RoutedEventArgs e)
    {
        _shell.OnlyFreeTeachers = !_shell.OnlyFreeTeachers;
        _shell.RefreshExplorerPresentation();
    }

    private void CtxCopyId_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard((TeacherListGrid.SelectedItem as TeacherAvailabilityRow)?.MaGV);

    private void CtxCopyFull_Click(object sender, RoutedEventArgs e)
    {
        if (TeacherListGrid.SelectedItem is TeacherAvailabilityRow r)
            DataGridContextHelper.CopyToClipboard($"{r.MaGV} - {r.TenGV}");
    }

    private void CtxInspectVehicleFromDetail_Click(object sender, RoutedEventArgs e) =>
        _shell.NavigateAndFocusVehicle((TeacherVehicleSchedulesGrid.SelectedItem as CrossCourseVehicleScheduleRow)?.BienSoXe);

    private void CtxCopyDetailCourse_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard((TeacherVehicleSchedulesGrid.SelectedItem as CrossCourseVehicleScheduleRow)?.MaKH);

    private void CtxCopyDetailPlate_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard((TeacherVehicleSchedulesGrid.SelectedItem as CrossCourseVehicleScheduleRow)?.BienSoXe);
}

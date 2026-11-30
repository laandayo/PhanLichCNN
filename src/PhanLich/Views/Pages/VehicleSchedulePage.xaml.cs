using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PhanLich.Models;
using PhanLich.ViewModels;
using PhanLich.Views.Controls;

namespace PhanLich.Views.Pages;

public partial class VehicleSchedulePage : UserControl
{
    private readonly AppShellController _shell;
    private string? _lastCalendarPlate;
    private bool _syncingUi;

    public VehicleSchedulePage(AppShellController shell)
    {
        InitializeComponent();
        _shell = shell;
        VehicleListGrid.ItemsSource = _shell.Workspace.VehicleAvailabilities;
        SelectedVehicleSchedulesGrid.ItemsSource = _shell.Workspace.SelectedVehicleSchedules;

        _shell.StateChanged += RefreshFromShell;
        _shell.FocusVehicleRequested += FocusVehicleByPlate;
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
            OnlyFreeCheck.IsChecked = _shell.OnlyFreeVehicles;

            FilterSummaryText.Text = !string.IsNullOrWhiteSpace(_shell.WindowStartText) && !string.IsNullOrWhiteSpace(_shell.WindowEndText)
                ? $"({_shell.WindowStartText} → {_shell.WindowEndText})"
                : "(Đang xem toàn thời gian)";

            if (VehicleListGrid.SelectedItem is null && _shell.Workspace.VehicleAvailabilities.Count > 0)
                VehicleListGrid.SelectedIndex = 0;
            else
                SyncSelectedVehicleCalendar(autoJump: false);
        }
        finally { _syncingUi = false; }
    }

    public void FocusVehicleByPlate(string bienSoXe)
    {
        var match = _shell.Workspace.VehicleAvailabilities
            .FirstOrDefault(v => string.Equals(v.BienSoXe, bienSoXe, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            VehicleListGrid.SelectedItem = match;
            VehicleListGrid.ScrollIntoView(match);
        }
        else
        {
            _shell.Workspace.SelectVehicleForDetail(bienSoXe);
            SelectedVehicleTitle.Text = $"Xe tập: {bienSoXe}";
            SelectedVehicleSub.Text = "Đang xem lịch chi tiết xuyên khóa học.";
            SyncSelectedVehicleCalendar(autoJump: true);
        }
    }

    private void ViewMode_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || VehicleCalendarView is null || VehicleTablesPanel is null) return;
        var showCal = ViewCalendarRadio.IsChecked == true;
        VehicleCalendarView.Visibility = showCal ? Visibility.Visible : Visibility.Collapsed;
        VehicleTablesPanel.Visibility = showCal ? Visibility.Collapsed : Visibility.Visible;
    }

    private void FilterText_Changed(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        var prevPlate = (VehicleListGrid.SelectedItem as VehicleAvailabilityRow)?.BienSoXe;
        _shell.WindowStartText = StartBox.Text;
        _shell.WindowEndText = EndBox.Text;
        _shell.SearchKeyword = SearchBox.Text;
        _shell.RefreshExplorerPresentation();
        ReselectVehicle(prevPlate);
    }

    private void FilterCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        var prevPlate = (VehicleListGrid.SelectedItem as VehicleAvailabilityRow)?.BienSoXe;
        _shell.OnlySelectedCourseResources = OnlyCourseCheck.IsChecked == true;
        _shell.OnlyFreeVehicles = OnlyFreeCheck.IsChecked == true;
        _shell.RefreshExplorerPresentation();
        ReselectVehicle(prevPlate);
    }

    private void ReselectVehicle(string? prevPlate)
    {
        if (!string.IsNullOrWhiteSpace(prevPlate))
        {
            var found = _shell.Workspace.VehicleAvailabilities.FirstOrDefault(v => string.Equals(v.BienSoXe, prevPlate, StringComparison.OrdinalIgnoreCase));
            if (found is not null) { VehicleListGrid.SelectedItem = found; return; }
        }
        if (_shell.Workspace.VehicleAvailabilities.Count > 0)
            VehicleListGrid.SelectedIndex = 0;
    }

    private void UseCourseWindow_Click(object sender, RoutedEventArgs e) => _shell.ApplySelectedCourseWindowToExplorer();
    private void ClearWindow_Click(object sender, RoutedEventArgs e) => _shell.ClearExplorerWindowFilter();

    private void VehicleListGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (VehicleListGrid.SelectedItem is not VehicleAvailabilityRow row)
        {
            _shell.Workspace.SelectVehicleForDetail(null);
            VehicleCalendarView.SetEvents([], showWorkLegend: false, autoJumpToRelevantMonth: false);
            return;
        }
        _shell.Workspace.SelectVehicleForDetail(row.BienSoXe);
        SelectedVehicleTitle.Text = $"Biển số: {row.BienSoXe} ({row.WindowStatusText})";
        SelectedVehicleSub.Text = $"{row.ConflictDetail} · Nhãn hiệu: {row.NhanHieu ?? "—"} · Hạng: {row.HangXe ?? "—"} · Loại: {row.LoaiXe ?? "—"}.";

        var switchedPlate = !string.Equals(_lastCalendarPlate, row.BienSoXe, StringComparison.OrdinalIgnoreCase);
        _lastCalendarPlate = row.BienSoXe;
        SyncSelectedVehicleCalendar(autoJump: switchedPlate);
    }

    private void SyncSelectedVehicleCalendar(bool autoJump)
    {
        var items = new List<CalendarEventItem>();
        foreach (var v in _shell.Workspace.SelectedVehicleSchedules)
        {
            var courseShort = string.IsNullOrWhiteSpace(v.TenKH) ? v.MaKH : v.TenKH;
            var teacherShort = string.IsNullOrWhiteSpace(v.TenGV) ? (v.MaGV ?? "—") : v.TenGV;
            items.Add(new CalendarEventItem(
                CalendarEventKind.VehicleSchedule,
                $"🚗 {courseShort} · {teacherShort}",
                $"[Lịch Xe] Khóa {v.CourseDisplay} · GV: {teacherShort} · {v.NgayBD:dd/MM/yyyy HH:mm} → {v.NgayKT:dd/MM/yyyy HH:mm}",
                v.NgayBD,
                v.NgayKT));
        }

        DateTime? prefDate = ScheduleDateParser.TryParse(_shell.WindowStartText, out var ws)
            ? ws
            : _shell.SelectedCourse?.NgayKG;

        VehicleCalendarView.SetEvents(items, showWorkLegend: false, preferredFocusDate: prefDate, autoJumpToRelevantMonth: autoJump);
    }

    private void Grid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e) =>
        DataGridContextHelper.SelectRowUnderMouse(sender, e);

    private void CtxStageVehicle_Click(object sender, RoutedEventArgs e)
    {
        if (VehicleListGrid.SelectedItem is not VehicleAvailabilityRow row)
        {
            _shell.RequestMessage("Hãy chọn một xe tập ở danh sách bên trái trước.");
            return;
        }
        _shell.StageForQuickSchedule(null, row.BienSoXe, navigateToBatch: true);
    }

    private void CtxToggleOnlyFree_Click(object sender, RoutedEventArgs e)
    {
        _shell.OnlyFreeVehicles = !_shell.OnlyFreeVehicles;
        _shell.RefreshExplorerPresentation();
    }

    private void CtxCopyPlate_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard((VehicleListGrid.SelectedItem as VehicleAvailabilityRow)?.BienSoXe);

    private void CtxInspectTeacherFromDetail_Click(object sender, RoutedEventArgs e) =>
        _shell.NavigateAndFocusTeacher((SelectedVehicleSchedulesGrid.SelectedItem as CrossCourseVehicleScheduleRow)?.MaGV);

    private void CtxCopyDetailCourse_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard((SelectedVehicleSchedulesGrid.SelectedItem as CrossCourseVehicleScheduleRow)?.MaKH);

    private void CtxCopyDetailTeacher_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedVehicleSchedulesGrid.SelectedItem is CrossCourseVehicleScheduleRow r)
            DataGridContextHelper.CopyToClipboard($"{r.MaGV} - {r.TenGV}".Trim(' ', '-'));
    }
}

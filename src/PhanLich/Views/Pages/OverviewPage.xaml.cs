using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PhanLich.Models;
using PhanLich.ViewModels;

namespace PhanLich.Views.Pages;

public partial class OverviewPage : UserControl
{
    private readonly AppShellController _shell;
    private bool _syncingUi;

    public OverviewPage(AppShellController shell)
    {
        InitializeComponent();
        _shell = shell;
        OverviewGrid.ItemsSource = _shell.Workspace.FilteredOverviewSchedules;
        _shell.StateChanged += RefreshFromShell;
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

            SyncButton.IsEnabled = _shell.IsIdle && _shell.CanEnterScheduling;
            ExplorerBannerText.Text = _shell.Workspace.ExplorerStatusMessage;

            KpiTotalSchedules.Text = _shell.Workspace.TotalRawSchedulesCount.ToString();
            KpiFilteredSchedules.Text = $"Đang hiển thị: {_shell.Workspace.FilteredOverviewSchedules.Count} lịch";
            KpiFreeTeachers.Text = _shell.Workspace.FreeTeachersCount.ToString();
            KpiBusyTeachers.Text = $"Đang bận dạy xe: {_shell.Workspace.BusyTeachersCount}";
            KpiFreeVehicles.Text = _shell.Workspace.FreeVehiclesCount.ToString();
            KpiBusyVehicles.Text = $"Đang kẹt lịch: {_shell.Workspace.BusyVehiclesCount}";

            if (_shell.SelectedCourse is Course c)
            {
                KpiCourseCode.Text = c.DisplayName;
                KpiCourseResources.Text = $"{_shell.CourseTeachers.Count} GV · {_shell.CourseVehicles.Count} xe · {_shell.Workspace.ExistingSchedules.Count} lịch đã phân";
            }
            else
            {
                KpiCourseCode.Text = "(Chưa chọn khóa)";
                KpiCourseResources.Text = "Chọn khóa học trên thanh tiêu đề";
            }
        }
        finally { _syncingUi = false; }
    }

    private void FilterText_Changed(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        _shell.WindowStartText = StartBox.Text;
        _shell.WindowEndText = EndBox.Text;
        _shell.SearchKeyword = SearchBox.Text;
        _shell.RefreshExplorerPresentation();
    }

    private void FilterCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        _shell.OnlySelectedCourseResources = OnlyCourseCheck.IsChecked == true;
        _shell.RefreshExplorerPresentation();
    }

    private void UseCourseWindow_Click(object sender, RoutedEventArgs e) => _shell.ApplySelectedCourseWindowToExplorer();
    private void ClearWindow_Click(object sender, RoutedEventArgs e) => _shell.ClearExplorerWindowFilter();
    private async void SyncSql_Click(object sender, RoutedEventArgs e) => await _shell.ReloadCoursesAndExplorerAsync();

    private void TeacherKpiCard_Click(object sender, MouseButtonEventArgs e) => _shell.RequestNavigate(AppPageId.Teachers);
    private void VehicleKpiCard_Click(object sender, MouseButtonEventArgs e) => _shell.RequestNavigate(AppPageId.Vehicles);
    private void BatchKpiCard_Click(object sender, MouseButtonEventArgs e) => _shell.RequestNavigate(AppPageId.BatchSchedule);

    private void OpenTeachersPage_Click(object sender, RoutedEventArgs e) => _shell.RequestNavigate(AppPageId.Teachers);
    private void OpenVehiclesPage_Click(object sender, RoutedEventArgs e) => _shell.RequestNavigate(AppPageId.Vehicles);
    private void OpenBatchPage_Click(object sender, RoutedEventArgs e) => _shell.RequestNavigate(AppPageId.BatchSchedule);
    private void OpenCoursePage_Click(object sender, RoutedEventArgs e) => _shell.RequestNavigate(AppPageId.CourseResources);

    private void OpenFreeTeachers_Click(object sender, RoutedEventArgs e)
    {
        _shell.OnlyFreeTeachers = true;
        _shell.RefreshExplorerPresentation();
        _shell.RequestNavigate(AppPageId.Teachers);
    }

    private void OpenFreeVehicles_Click(object sender, RoutedEventArgs e)
    {
        _shell.OnlyFreeVehicles = true;
        _shell.RefreshExplorerPresentation();
        _shell.RequestNavigate(AppPageId.Vehicles);
    }

    private void Grid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e) =>
        DataGridContextHelper.SelectRowUnderMouse(sender, e);

    private CrossCourseVehicleScheduleRow? SelectedRow => OverviewGrid.SelectedItem as CrossCourseVehicleScheduleRow;

    private void CtxInspectTeacher_Click(object sender, RoutedEventArgs e) =>
        _shell.NavigateAndFocusTeacher(SelectedRow?.MaGV);

    private void CtxInspectVehicle_Click(object sender, RoutedEventArgs e) =>
        _shell.NavigateAndFocusVehicle(SelectedRow?.BienSoXe);

    private void CtxStagePair_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedRow is not { } row) return;
        _shell.StageForQuickSchedule(row.MaGV, row.BienSoXe, navigateToBatch: true);
    }

    private void CtxCopyCourse_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard(SelectedRow?.MaKH);

    private void CtxCopyPlate_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard(SelectedRow?.BienSoXe);

    private void CtxCopyTeacher_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedRow is not { } r) return;
        DataGridContextHelper.CopyToClipboard($"{r.MaGV} - {r.TenGV}".Trim(' ', '-'));
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PhanLich.Models;
using PhanLich.Validation;
using PhanLich.ViewModels;
using PhanLich.Views.Dialogs;

namespace PhanLich.Views.Pages;

public partial class CourseResourcesPage : UserControl
{
    private readonly AppShellController _shell;

    public CourseResourcesPage(AppShellController shell)
    {
        InitializeComponent();
        _shell = shell;
        CourseSchedulesGrid.ItemsSource = _shell.Workspace.ExistingSchedules;
        CourseWorkSchedulesGrid.ItemsSource = _shell.TeacherWorkWorkspace.ExistingCourseWorkSchedules;
        _shell.StateChanged += RefreshFromShell;
        RefreshFromShell();
    }

    public void RefreshFromShell()
    {
        CourseTeachersGrid.ItemsSource = _shell.CourseTeachers;
        CourseVehiclesGrid.ItemsSource = _shell.CourseVehicles;
        TeacherCountLabel.Text = $"GIÁO VIÊN ĐÃ GÁN VÀO KHÓA ({_shell.CourseTeachers.Count})";
        VehicleCountLabel.Text = $"XE TẬP ĐÃ GÁN VÀO KHÓA ({_shell.CourseVehicles.Count})";
        ExistingScheduleHeader.Text = $"1. LỊCH SỬ DỤNG XE ĐÃ LƯU TRONG KHÓA HỌC NÀY ({_shell.Workspace.ExistingSchedules.Count})";
        ExistingWorkScheduleHeader.Text = $"2. LỊCH LÀM VIỆC GIÁO VIÊN ĐÃ LƯU TRONG KHÓA HỌC NÀY ({_shell.TeacherWorkWorkspace.ExistingCourseWorkSchedules.Count})";

        var hasCourse = _shell.SelectedCourse is not null;
        var canEnter = _shell.IsIdle && _shell.CanEnterScheduling;
        RefreshCourseBtn.IsEnabled = canEnter && hasCourse;
        GoAssignBtn.IsEnabled = canEnter;
        GoBatchBtn.IsEnabled = canEnter;
        GoTeacherWorkBtn.IsEnabled = canEnter;

        if (_shell.SelectedCourse is Course c)
        {
            CourseHeaderTitle.Text = $"Khóa học: {c.DisplayName}";
            if (c.NgayKG is DateTime kg && c.NgayBG is DateTime bg)
            {
                var maxEnd = CourseDateRules.GetExclusiveMaxEnd(bg);
                CourseHeaderSub.Text = $"Khai giảng: {kg:dd/MM/yyyy} · Bế giảng: {bg:dd/MM/yyyy} · Khung lịch hợp lệ: > {kg:dd/MM/yyyy HH:mm:ss} đến < {maxEnd:dd/MM/yyyy HH:mm:ss}";
            }
            else
            {
                CourseHeaderSub.Text = "Khóa học chưa có đầy đủ ngày khai giảng / bế giảng.";
            }
        }
        else
        {
            CourseHeaderTitle.Text = "Chưa chọn khóa học";
            CourseHeaderSub.Text = "Hãy chọn một khóa học ở thanh tiêu đề phía trên để xem danh sách giáo viên, xe tập, lịch xe và lịch làm việc giáo viên đã lưu.";
        }
    }

    private async void RefreshCourse_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.SelectedCourse is Course c)
            await _shell.SelectCourseAsync(c);
    }

    private void GoAssign_Click(object sender, RoutedEventArgs e) => _shell.RequestNavigate(AppPageId.CourseAssignment);
    private void GoBatch_Click(object sender, RoutedEventArgs e) => _shell.RequestNavigate(AppPageId.BatchSchedule);
    private void GoTeacherWork_Click(object sender, RoutedEventArgs e) => _shell.RequestNavigate(AppPageId.TeacherWorkBatch);

    private void ExportWordTkb_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new TheoryTimetableExportWindow(_shell)
        {
            Owner = Window.GetWindow(this)
        };
        dlg.ShowDialog();
    }

    private void Grid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e) =>
        DataGridContextHelper.SelectRowUnderMouse(sender, e);

    private void CtxInspectTeacher_Click(object sender, RoutedEventArgs e) =>
        _shell.NavigateAndFocusTeacher((CourseTeachersGrid.SelectedItem as Teacher)?.MaGV);

    private void CtxStageTeacher_Click(object sender, RoutedEventArgs e) =>
        _shell.StageForQuickSchedule((CourseTeachersGrid.SelectedItem as Teacher)?.MaGV, null, navigateToBatch: true);

    private void CtxStageTeacherWork_Click(object sender, RoutedEventArgs e) =>
        _shell.StageForTeacherWorkSchedule((CourseTeachersGrid.SelectedItem as Teacher)?.MaGV, navigateToWorkPage: true);

    private void CtxCopyTeacherId_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard((CourseTeachersGrid.SelectedItem as Teacher)?.MaGV);

    private void CtxInspectVehicle_Click(object sender, RoutedEventArgs e) =>
        _shell.NavigateAndFocusVehicle((CourseVehiclesGrid.SelectedItem as TrainingVehicle)?.BienSoXe);

    private void CtxStageVehicle_Click(object sender, RoutedEventArgs e) =>
        _shell.StageForQuickSchedule(null, (CourseVehiclesGrid.SelectedItem as TrainingVehicle)?.BienSoXe, navigateToBatch: true);

    private void CtxCopyVehiclePlate_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard((CourseVehiclesGrid.SelectedItem as TrainingVehicle)?.BienSoXe);

    private void CtxScheduleInspectTeacher_Click(object sender, RoutedEventArgs e) =>
        _shell.NavigateAndFocusTeacher((CourseSchedulesGrid.SelectedItem as ScheduledVehicleRow)?.MaGV);

    private void CtxScheduleInspectVehicle_Click(object sender, RoutedEventArgs e) =>
        _shell.NavigateAndFocusVehicle((CourseSchedulesGrid.SelectedItem as ScheduledVehicleRow)?.BienSoXe);

    private void CtxScheduleCopyPlate_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard((CourseSchedulesGrid.SelectedItem as ScheduledVehicleRow)?.BienSoXe);

    private void CtxScheduleCopyTeacher_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard((CourseSchedulesGrid.SelectedItem as ScheduledVehicleRow)?.MaGV);

    private void CtxWorkScheduleInspectTeacher_Click(object sender, RoutedEventArgs e) =>
        _shell.NavigateAndFocusTeacher((CourseWorkSchedulesGrid.SelectedItem as TeacherWorkScheduleRow)?.MaGV);

    private void CtxWorkScheduleCopyTeacher_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard((CourseWorkSchedulesGrid.SelectedItem as TeacherWorkScheduleRow)?.MaGV);

    private void CtxWorkScheduleCopySubjects_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard((CourseWorkSchedulesGrid.SelectedItem as TeacherWorkScheduleRow)?.TenMonHoc);
}

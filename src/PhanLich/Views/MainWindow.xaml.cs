using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Data.SqlClient;
using PhanLich.Database;
using PhanLich.Models;
using PhanLich.Services;
using PhanLich.Themes;
using PhanLich.ViewModels;
using PhanLich.Views.Pages;

namespace PhanLich.Views;

public partial class MainWindow : Window
{
    private readonly AppShellController _shell = new();
    private readonly SystemClockDriftService _clockService = new();
    private readonly DispatcherTimer _clockWatchTimer;
    private readonly DispatcherTimer _browseHoldTimer;
    private DateTime _browseHoldStartedUtc;
    private bool _isHoldingBrowseButton;
    private bool _browseHoldCompletedThisPress;
    private const double BrowseHoldDurationMs = 1000.0;
    private ClockDriftSnapshot? _latestClockSnapshot;
    private int _clockTicksSinceNetworkSync;
    private bool _checkingClockNetwork;
    private readonly CourseAssignmentPage _assignPage;
    private readonly BatchSchedulePage _batchPage;
    private readonly TeacherWorkBatchPage _teacherWorkPage;
    private readonly StudentAdmissionPage _admissionPage;
    private readonly StudentExamResultsPage _examResultsPage;
    private readonly TuitionReconciliationPage _tuitionPage;
    private readonly PhotoAuditPage _photoAuditPage;
    private readonly LegacyCourseCopyPage _legacyCopyPage;
    private readonly CourseResourcesPage _coursePage;
    private readonly OverviewPage _overviewPage;
    private readonly TeacherSchedulePage _teachersPage;
    private readonly VehicleSchedulePage _vehiclesPage;
    private readonly SettingsConnectionPage _settingsPage;
    private bool _syncingHeader;

    public MainWindow()
    {
        InitializeComponent();

        _assignPage = new CourseAssignmentPage(_shell);
        _batchPage = new BatchSchedulePage(_shell);
        _teacherWorkPage = new TeacherWorkBatchPage(_shell);
        _admissionPage = new StudentAdmissionPage(_shell);
        _examResultsPage = new StudentExamResultsPage(_shell);
        _tuitionPage = new TuitionReconciliationPage(_shell);
        _photoAuditPage = new PhotoAuditPage(_shell);
        _legacyCopyPage = new LegacyCourseCopyPage(_shell);
        _coursePage = new CourseResourcesPage(_shell);
        _overviewPage = new OverviewPage(_shell);
        _teachersPage = new TeacherSchedulePage(_shell);
        _vehiclesPage = new VehicleSchedulePage(_shell);
        _settingsPage = new SettingsConnectionPage(_shell);

        _shell.StateChanged += RefreshShellChrome;
        _shell.NavigationRequested += NavigateToPage;
        _shell.ErrorOccurred += ShowErrorDialog;
        _shell.MessageRequested += ShowInfoMessage;

        Title = AppMetadata.MainWindowTitle;
        SidebarBrandNameText.Text = AppMetadata.AppName;
        SidebarVersionText.Text = AppMetadata.VersionLabel;
        SidebarAuthorText.Text = AppMetadata.AuthorLabel;

        FontSize = _shell.Settings.BaseFontSize;
        ApplySidebarState(_shell.Settings.IsSidebarCollapsed);
        NavigateToPage(AppPageId.SettingsConnection);
        RefreshShellChrome();

        _clockWatchTimer = new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background, OnClockWatchTick, Dispatcher);
        _browseHoldTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(25), DispatcherPriority.Input, OnBrowseHoldTick, Dispatcher);
        Loaded += async (_, _) =>
        {
            _clockWatchTimer.Start();
            if (_shell.LastSuccessfulSettings is null && _shell.HasSavedMainConnection)
            {
                var connected = await _shell.TryAutoConnectOnStartupAsync();
                if (connected)
                    NavigateToPage(AppPageId.Overview);
            }
            await RefreshClockDriftFromNetworkAsync();
        };
        Closed += (_, _) =>
        {
            _clockWatchTimer.Stop();
            _browseHoldTimer.Stop();
        };
    }

    private void BrowseModeHoldCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isHoldingBrowseButton = true;
        _browseHoldCompletedThisPress = false;
        _browseHoldStartedUtc = DateTime.UtcNow;
        BrowseHoldProgressFill.Width = 0;
        BrowseModeHoldCard.CaptureMouse();
        _browseHoldTimer.Start();
        e.Handled = true;
    }

    private void BrowseModeHoldCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        CancelBrowseHoldIfIncomplete();
        e.Handled = true;
    }

    private void BrowseModeHoldCard_LostMouseCapture(object sender, MouseEventArgs e)
    {
        CancelBrowseHoldIfIncomplete();
    }

    private void OnBrowseHoldTick(object? sender, EventArgs e)
    {
        if (!_isHoldingBrowseButton)
        {
            _browseHoldTimer.Stop();
            BrowseHoldProgressFill.Width = 0;
            return;
        }

        var elapsedMs = (DateTime.UtcNow - _browseHoldStartedUtc).TotalMilliseconds;
        var ratio = Math.Clamp(elapsedMs / BrowseHoldDurationMs, 0.0, 1.0);
        BrowseHoldProgressFill.Width = Math.Max(0, BrowseModeHoldCard.ActualWidth * ratio);
        if (!_shell.Settings.IsSidebarCollapsed)
            BrowseModeHintText.Text = $"Đang giữ… {(int)(ratio * 100)}%";

        if (ratio >= 1.0)
        {
            _browseHoldCompletedThisPress = true;
            _isHoldingBrowseButton = false;
            _browseHoldTimer.Stop();
            BrowseHoldProgressFill.Width = 0;
            if (BrowseModeHoldCard.IsMouseCaptured)
                BrowseModeHoldCard.ReleaseMouseCapture();
            _shell.ToggleBrowseOnlyMode();
        }
    }

    private void CancelBrowseHoldIfIncomplete()
    {
        var wasIncomplete = _isHoldingBrowseButton && !_browseHoldCompletedThisPress;
        _isHoldingBrowseButton = false;
        _browseHoldCompletedThisPress = false;
        _browseHoldTimer.Stop();
        BrowseHoldProgressFill.Width = 0;
        if (BrowseModeHoldCard.IsMouseCaptured)
            BrowseModeHoldCard.ReleaseMouseCapture();

        if (wasIncomplete)
        {
            RefreshBrowseModeCard();
            _shell.SetFooter("Nhấn và GIỮ nút 'Chế độ Dò' khoảng 1 giây để chuyển đổi giữa Chế độ Dò (Chỉ xem) và Chế độ Thường.");
        }
    }

    private void RefreshBrowseModeCard()
    {
        if (_shell.IsBrowseOnlyMode)
        {
            BrowseModeIconPath.Data = (Geometry)FindResource("IconBrowseEyeGeometry");
            BrowseModeIconPath.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
            BrowseModeTitleText.Text = "Chế độ Dò (Chỉ xem)";
            BrowseModeTitleText.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            BrowseModeHintText.Text = "Nhấn giữ 1 giây để mở khóa ghi";
            BrowseModeHoldCard.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            BrowseModeHoldCard.ToolTip = "Đang ở Chế độ Dò (Chỉ xem & tra cứu dữ liệu).\nNhấn giữ nút này khoảng 1 giây để chuyển sang Chế độ Thường.";
        }
        else
        {
            BrowseModeIconPath.Data = (Geometry)FindResource("IconEditUnlockGeometry");
            BrowseModeIconPath.SetResourceReference(Shape.StrokeProperty, "TextSecondaryBrush");
            BrowseModeTitleText.Text = "Chế độ Thường (Ghi)";
            BrowseModeTitleText.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            BrowseModeHintText.Text = "Nhấn giữ 1 giây để bật Chế độ Dò";
            BrowseModeHoldCard.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");
            BrowseModeHoldCard.ToolTip = "Đang ở Chế độ Thường (Cho phép lưu/cập nhật DB).\nNhấn giữ nút này khoảng 1 giây để quay về Chế độ Dò.";
        }
    }

    private async void OnClockWatchTick(object? sender, EventArgs e)
    {
        _clockTicksSinceNetworkSync++;

        if (_clockService.HasSyncedReference && _clockTicksSinceNetworkSync < 120)
        {
            // Every 5 seconds: zero-network monotonic check catches Windows clock edits immediately
            if (_clockService.TryGetLiveSnapshot() is ClockDriftSnapshot live)
                ApplyClockDriftBanner(live);
            return;
        }

        // Re-sync with authoritative NTP / HTTP / SQL clock every ~10 minutes (or sooner if not yet synced)
        if (!_clockService.HasSyncedReference && _clockTicksSinceNetworkSync < 6)
            return;

        await RefreshClockDriftFromNetworkAsync();
    }

    private async Task RefreshClockDriftFromNetworkAsync()
    {
        if (_checkingClockNetwork) return;
        _checkingClockNetwork = true;
        try
        {
            _clockTicksSinceNetworkSync = 0;
            var snap = await _clockService.CheckClockDriftAsync(_shell.LastSuccessfulSettings);
            ApplyClockDriftBanner(snap);
        }
        finally
        {
            _checkingClockNetwork = false;
        }
    }

    private void ApplyClockDriftBanner(ClockDriftSnapshot snapshot)
    {
        _latestClockSnapshot = snapshot;
        if (snapshot.IsVerified && snapshot.IsDrifted)
        {
            ClockDriftText.Text = snapshot.ShortBannerText;
            ClockDriftBorder.ToolTip = snapshot.DetailedMessage + "\n\n(Nhấp vào đây để kiểm tra lại ngay)";
            ClockDriftBorder.Visibility = Visibility.Visible;
        }
        else
        {
            ClockDriftBorder.Visibility = Visibility.Collapsed;
        }
    }

    private async void ClockDriftBorder_Click(object sender, MouseButtonEventArgs e)
    {
        await RefreshClockDriftFromNetworkAsync();
        if (_latestClockSnapshot is ClockDriftSnapshot snap)
        {
            MessageBox.Show(
                this,
                snap.DetailedMessage,
                snap.IsDrifted ? "Cảnh báo lệch thời gian hệ thống" : AppMetadata.AppName,
                MessageBoxButton.OK,
                snap.IsDrifted ? MessageBoxImage.Warning : MessageBoxImage.Information);
        }
    }

    private void SidebarToggle_Click(object sender, RoutedEventArgs e)
    {
        _shell.Settings.IsSidebarCollapsed = !_shell.Settings.IsSidebarCollapsed;
        _shell.SettingsService.TrySave(_shell.Settings);
        ApplySidebarState(_shell.Settings.IsSidebarCollapsed);
    }

    private void ApplySidebarState(bool collapsed)
    {
        SidebarColumn.Width = new GridLength(collapsed ? 68 : 236);
        SidebarDock.Margin = collapsed ? new Thickness(6, 12, 6, 10) : new Thickness(8, 12, 8, 10);
        SidebarToggleBtn.Content = collapsed ? "☰" : "◀";
        SidebarToggleBtn.HorizontalAlignment = collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Right;

        var vis = collapsed ? Visibility.Collapsed : Visibility.Visible;
        BrandPanel.Visibility = vis;
        NavGroupManageLabel.Visibility = vis;
        NavGroupExamLabel.Visibility = vis;
        NavGroupLookupLabel.Visibility = vis;
        NavGroupSysLabel.Visibility = vis;

        NavAssignText.Visibility = vis;
        NavBatchText.Visibility = vis;
        NavTeacherWorkText.Visibility = vis;
        NavAdmissionText.Visibility = vis;
        NavExamResultsText.Visibility = vis;
        NavTuitionText.Visibility = vis;
        NavPhotoAuditText.Visibility = vis;
        NavLegacyCopyText.Visibility = vis;
        NavCourseText.Visibility = vis;
        NavOverviewText.Visibility = vis;
        NavTeachersText.Visibility = vis;
        NavVehiclesText.Visibility = vis;
        NavSettingsText.Visibility = vis;

        var navStyleKey = collapsed ? "NavRadioCompactStyle" : "NavRadioStyle";
        foreach (var radio in new[]
        {
            NavAssign, NavBatch, NavTeacherWork, NavCourse,
            NavAdmission, NavExamResults, NavTuition, NavPhotoAudit, NavLegacyCopy,
            NavOverview, NavTeachers, NavVehicles, NavSettings
        })
        {
            radio.SetResourceReference(StyleProperty, navStyleKey);
        }

        BrowseModeTitleText.Visibility = vis;
        BrowseModeHintText.Visibility = vis;
        BrowseModeIconHost.Margin = collapsed ? new Thickness(0) : new Thickness(0, 0, 7, 0);
        BrowseModeHeaderRow.HorizontalAlignment = collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left;

        SidebarConnTitle.Visibility = vis;
        SidebarConnDetail.Visibility = vis;
        ConnDot.Margin = collapsed ? new Thickness(0) : new Thickness(0, 0, 7, 0);
        ConnHeaderRow.HorizontalAlignment = collapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left;
    }

    private void NavigateToPage(AppPageId page)
    {
        switch (page)
        {
            case AppPageId.CourseAssignment:
                NavAssign.IsChecked = true;
                PageHost.Content = _assignPage;
                PageTitleText.Text = "Quản lý khóa học";
                PageSubtitleText.Text = "Chọn và gán Giáo viên, Xe tập vào khóa học kèm kiểm tra cấn lịch trước";
                break;
            case AppPageId.BatchSchedule:
                NavBatch.IsChecked = true;
                PageHost.Content = _batchPage;
                PageTitleText.Text = "Phân lịch Xe tập";
                PageSubtitleText.Text = "Tự động ghép cặp GV–Xe rảnh, nhập/xuất Excel và ghi hàng loạt vào SQL Server";
                break;
            case AppPageId.TeacherWorkBatch:
                NavTeacherWork.IsChecked = true;
                PageHost.Content = _teacherWorkPage;
                PageTitleText.Text = "Phân lịch Giáo viên";
                PageSubtitleText.Text = "Tích môn học 1 lần, nạp danh sách Giáo viên rảnh của khóa và lưu hàng loạt";
                break;
            case AppPageId.StudentAdmission:
                NavAdmission.IsChecked = true;
                PageHost.Content = _admissionPage;
                PageTitleText.Text = "Nhập hồ sơ Học viên";
                PageSubtitleText.Text = "Nhập hồ sơ người học từ Excel / CSV, tự quy đổi Nơi thường trú sang mã ĐVHC 2 cấp, sắp xếp & thu nhận hàng loạt";
                break;
            case AppPageId.StudentExamResults:
                NavExamResults.IsChecked = true;
                PageHost.Content = _examResultsPage;
                PageTitleText.Text = "Nhập điểm Đào tạo";
                PageSubtitleText.Text = "Bóc tách tự động từ 2 file Excel gốc (Điểm 5 môn & DAT Giờ/Km), đối soát nháp và lưu vào SQL Server";
                break;
            case AppPageId.TuitionReconciliation:
                NavTuition.IsChecked = true;
                PageHost.Content = _tuitionPage;
                PageTitleText.Text = "Đối soát Học phí";
                PageSubtitleText.Text = "So sánh học viên khóa học với File Đã nộp tiền (Họ tên, CCCD/CMND, Năm sinh) & xuất danh sách Lớp chuẩn";
                break;
            case AppPageId.PhotoAudit:
                NavPhotoAudit.IsChecked = true;
                PageHost.Content = _photoAuditPage;
                PageTitleText.Text = "Dò ảnh";
                PageSubtitleText.Text = "Đối chiếu đường dẫn ảnh theo Mã học viên (MaDK), phát hiện hồ sơ thiếu ảnh và hiển thị Cán bộ tuyển sinh";
                break;
            case AppPageId.LegacyCourseCopy:
                NavLegacyCopy.IsChecked = true;
                PageHost.Content = _legacyCopyPage;
                PageTitleText.Text = "Copy Khóa Mới → Cũ";
                PageSubtitleText.Text = "Copy khóa học, đổi mã hạng, đổi mã CSĐT, nhất quán MaDK & ảnh .jp2 (tự bỏ qua phân lịch xe/giáo viên)";
                break;
            case AppPageId.CourseResources:
                NavCourse.IsChecked = true;
                PageHost.Content = _coursePage;
                PageTitleText.Text = "Chi tiết khóa học";
                PageSubtitleText.Text = "Danh sách Giáo viên, Xe tập thuộc khóa đang chọn cùng các lịch đã lưu";
                break;
            case AppPageId.Overview:
                NavOverview.IsChecked = true;
                PageHost.Content = _overviewPage;
                PageTitleText.Text = "Lịch Tổng quát";
                PageSubtitleText.Text = "Toàn cảnh lịch sử dụng xe tập lái và số lượng tài nguyên rảnh trong khung giờ";
                break;
            case AppPageId.Teachers:
                NavTeachers.IsChecked = true;
                PageHost.Content = _teachersPage;
                PageTitleText.Text = "Lịch theo Giáo viên";
                PageSubtitleText.Text = "Biểu đồ Calendar trực quan & danh sách lịch dạy xe, lịch làm việc của từng giáo viên";
                break;
            case AppPageId.Vehicles:
                NavVehicles.IsChecked = true;
                PageHost.Content = _vehiclesPage;
                PageTitleText.Text = "Lịch theo Xe tập";
                PageSubtitleText.Text = "Biểu đồ Calendar trực quan & lịch sử dụng xuyên khóa của từng xe tập lái";
                break;
            default:
                NavSettings.IsChecked = true;
                PageHost.Content = _settingsPage;
                PageTitleText.Text = "Kết nối & Cài đặt";
                PageSubtitleText.Text = $"Quản lý kết nối SQL Server, tùy chỉnh giao diện và kiểm tra cập nhật ({AppMetadata.VersionTag})";
                break;
        }
    }

    private void RefreshShellChrome()
    {
        _syncingHeader = true;
        try
        {
            FontSize = _shell.Settings.BaseFontSize;
            ThemeToggleBtn.Content = ThemeManager.IsDark ? "☀️ Tông Sáng" : "🌙 Tông Tối";
            QuickSyncBtn.IsEnabled = _shell.IsIdle && _shell.CanEnterScheduling;
            FooterStatusText.Text = _shell.FooterMessage;

            if (!_shell.IsIdle)
            {
                ShellProgressPanel.Visibility = Visibility.Visible;
                if (_shell.ProgressPercentage is double pct)
                {
                    ShellProgressBar.IsIndeterminate = false;
                    ShellProgressBar.Value = pct;
                    ShellProgressPercentText.Text = $"{pct:0}%";
                }
                else
                {
                    ShellProgressBar.IsIndeterminate = true;
                    ShellProgressPercentText.Text = "Đang xử lý…";
                }
            }
            else
            {
                ShellProgressBar.IsIndeterminate = false;
                ShellProgressPanel.Visibility = Visibility.Collapsed;
                ShellProgressPercentText.Text = string.Empty;
            }

            RefreshBrowseModeCard();

            if (_shell.CanEnterScheduling && _shell.IsBrowseOnlyMode)
            {
                ConnDot.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
                SidebarConnTitle.Text = "Đã kết nối · Chế độ Dò";
                SidebarConnDetail.Text = _shell.ConnectionBanner;
                SidebarConnCard.ToolTip = $"Đã kết nối (Chế độ Dò - Chỉ xem) · {_shell.ConnectionBanner}";
            }
            else if (_shell.RawCanWriteVehicleSchedules && _shell.RawCanWriteTeacherWorkSchedules)
            {
                ConnDot.SetResourceReference(Border.BackgroundProperty, "SuccessBrush");
                SidebarConnTitle.Text = "Đã kết nối (Đủ quyền)";
                SidebarConnDetail.Text = _shell.ConnectionBanner;
                SidebarConnCard.ToolTip = $"Đã kết nối (Đủ quyền) · {_shell.ConnectionBanner}";
            }
            else if (_shell.RawCanWriteVehicleSchedules)
            {
                ConnDot.SetResourceReference(Border.BackgroundProperty, "SuccessBrush");
                SidebarConnTitle.Text = "Đã kết nối (Quyền Lịch Xe)";
                SidebarConnDetail.Text = _shell.ConnectionBanner;
                SidebarConnCard.ToolTip = $"Đã kết nối · {_shell.ConnectionBanner}";
            }
            else if (_shell.CanEnterScheduling)
            {
                ConnDot.SetResourceReference(Border.BackgroundProperty, "WarningBrush");
                SidebarConnTitle.Text = "Chế độ Chỉ đọc";
                SidebarConnDetail.Text = _shell.ConnectionBanner;
                SidebarConnCard.ToolTip = $"Chế độ Chỉ đọc · {_shell.ConnectionBanner}";
            }
            else
            {
                ConnDot.SetResourceReference(Border.BackgroundProperty, "TextMutedBrush");
                SidebarConnTitle.Text = "Chưa kết nối DB";
                SidebarConnDetail.Text = "Nhấp để cấu hình SQL Server";
                SidebarConnCard.ToolTip = "Chưa kết nối DB — Nhấp để mở Kết nối & Cài đặt";
            }

            ApplyHeaderCourseFilter();
            if (_shell.SelectedCourse is Course c)
            {
                HeaderCourseMetaText.Text = c.NgayKG is DateTime kg && c.NgayBG is DateTime bg
                    ? $"{kg:dd/MM/yyyy} → {bg:dd/MM/yyyy}"
                    : c.MaKH;
            }
            else
            {
                HeaderCourseMetaText.Text = "Chưa chọn khóa";
            }

            var vehSum = _shell.Workspace.Summary;
            var gvSum = _shell.TeacherWorkWorkspace.Summary;
            var admSum = _shell.StudentAdmissionWorkspace.Summary;
            var totalDraft = vehSum.Total + gvSum.Total + admSum.TotalRows;
            var totalErrors = vehSum.Errors + gvSum.Errors + admSum.ErrorCount;

            if (totalDraft == 0)
            {
                BatchBadgeText.Text = "Bảng nháp: 0 dòng";
                BatchBadgeBorder.SetResourceReference(Border.BackgroundProperty, "SurfaceAltBrush");
            }
            else if (totalErrors > 0)
            {
                BatchBadgeText.Text = $"✖ Nháp lỗi: {totalErrors}/{totalDraft} (HS: {admSum.TotalRows}, Xe: {vehSum.Total}, GV: {gvSum.Total})";
                BatchBadgeBorder.SetResourceReference(Border.BackgroundProperty, "DangerSubtleBrush");
            }
            else if ((vehSum.Total == 0 || (_shell.Workspace.CanWrite && _shell.CanWriteVehicleSchedules)) &&
                     (gvSum.Total == 0 || (_shell.TeacherWorkWorkspace.CanWrite && _shell.CanWriteTeacherWorkSchedules)) &&
                     (admSum.TotalRows == 0 || _shell.CanWriteStudentAdmissions))
            {
                BatchBadgeText.Text = $"✔ Sẵn sàng ghi (HS: {admSum.SelectedCount}, Xe: {vehSum.Total}, GV: {gvSum.Total})";
                BatchBadgeBorder.SetResourceReference(Border.BackgroundProperty, "SuccessSubtleBrush");
            }
            else
            {
                BatchBadgeText.Text = $"⏳ Nháp chờ kiểm tra (HS: {admSum.TotalRows}, Xe: {vehSum.Total}, GV: {gvSum.Total})";
                BatchBadgeBorder.SetResourceReference(Border.BackgroundProperty, "WarningSubtleBrush");
            }
        }
        finally { _syncingHeader = false; }
    }

    private void ApplyHeaderCourseFilter()
    {
        var keyword = HeaderCourseSearchBox.Text?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrWhiteSpace(keyword)
            ? _shell.AllCourses
            : _shell.AllCourses.Where(c =>
                c.MaKH.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                c.TenKH.Contains(keyword, StringComparison.OrdinalIgnoreCase)).ToList();

        HeaderCourseBox.ItemsSource = filtered;
        if (_shell.SelectedCourse is Course selected)
        {
            var match = filtered.FirstOrDefault(c => string.Equals(c.MaKH, selected.MaKH, StringComparison.OrdinalIgnoreCase));
            HeaderCourseBox.SelectedItem = match;
        }
    }

    private void HeaderCourseSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _syncingHeader) return;
        _syncingHeader = true;
        try { ApplyHeaderCourseFilter(); }
        finally { _syncingHeader = false; }
    }

    private async void HeaderCourseBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingHeader) return;
        if (HeaderCourseBox.SelectedItem is Course course &&
            !string.Equals(course.MaKH, _shell.SelectedCourse?.MaKH, StringComparison.OrdinalIgnoreCase))
        {
            await _shell.SelectCourseAsync(course);
        }
    }

    private void NavAssign_Checked(object sender, RoutedEventArgs e) { if (IsLoaded && PageHost.Content != _assignPage) NavigateToPage(AppPageId.CourseAssignment); }
    private void NavBatch_Checked(object sender, RoutedEventArgs e) { if (IsLoaded && PageHost.Content != _batchPage) NavigateToPage(AppPageId.BatchSchedule); }
    private void NavTeacherWork_Checked(object sender, RoutedEventArgs e) { if (IsLoaded && PageHost.Content != _teacherWorkPage) NavigateToPage(AppPageId.TeacherWorkBatch); }
    private void NavAdmission_Checked(object sender, RoutedEventArgs e) { if (IsLoaded && PageHost.Content != _admissionPage) NavigateToPage(AppPageId.StudentAdmission); }
    private void NavExamResults_Checked(object sender, RoutedEventArgs e) { if (IsLoaded && PageHost.Content != _examResultsPage) NavigateToPage(AppPageId.StudentExamResults); }
    private void NavTuition_Checked(object sender, RoutedEventArgs e) { if (IsLoaded && PageHost.Content != _tuitionPage) NavigateToPage(AppPageId.TuitionReconciliation); }
    private void NavPhotoAudit_Checked(object sender, RoutedEventArgs e) { if (IsLoaded && PageHost.Content != _photoAuditPage) NavigateToPage(AppPageId.PhotoAudit); }
    private void NavLegacyCopy_Checked(object sender, RoutedEventArgs e) { if (IsLoaded && PageHost.Content != _legacyCopyPage) NavigateToPage(AppPageId.LegacyCourseCopy); }
    private void NavCourse_Checked(object sender, RoutedEventArgs e) { if (IsLoaded && PageHost.Content != _coursePage) NavigateToPage(AppPageId.CourseResources); }
    private void NavOverview_Checked(object sender, RoutedEventArgs e) { if (IsLoaded && PageHost.Content != _overviewPage) NavigateToPage(AppPageId.Overview); }
    private void NavTeachers_Checked(object sender, RoutedEventArgs e) { if (IsLoaded && PageHost.Content != _teachersPage) NavigateToPage(AppPageId.Teachers); }
    private void NavVehicles_Checked(object sender, RoutedEventArgs e) { if (IsLoaded && PageHost.Content != _vehiclesPage) NavigateToPage(AppPageId.Vehicles); }
    private void NavSettings_Checked(object sender, RoutedEventArgs e) { if (IsLoaded && PageHost.Content != _settingsPage) NavigateToPage(AppPageId.SettingsConnection); }

    private void SidebarConnectionCard_Click(object sender, MouseButtonEventArgs e) => NavigateToPage(AppPageId.SettingsConnection);

    private void BatchBadge_Click(object sender, MouseButtonEventArgs e)
    {
        if (_shell.StudentAdmissionWorkspace.PreviewRows.Count > 0 &&
            _shell.Workspace.Rows.Count == 0 &&
            _shell.TeacherWorkWorkspace.Rows.Count == 0)
            NavigateToPage(AppPageId.StudentAdmission);
        else if (_shell.Workspace.Rows.Count == 0 && _shell.TeacherWorkWorkspace.Rows.Count > 0)
            NavigateToPage(AppPageId.TeacherWorkBatch);
        else
            NavigateToPage(AppPageId.BatchSchedule);
    }

    private void CtxNavSettings_Click(object sender, RoutedEventArgs e) => NavigateToPage(AppPageId.SettingsConnection);
    private void CtxGoAssign_Click(object sender, RoutedEventArgs e) => NavigateToPage(AppPageId.CourseAssignment);
    private void CtxGoBatch_Click(object sender, RoutedEventArgs e) => NavigateToPage(AppPageId.BatchSchedule);
    private void CtxGoTeacherWork_Click(object sender, RoutedEventArgs e) => NavigateToPage(AppPageId.TeacherWorkBatch);
    private void CtxGoAdmission_Click(object sender, RoutedEventArgs e) => NavigateToPage(AppPageId.StudentAdmission);
    private void CtxGoExamResults_Click(object sender, RoutedEventArgs e) => NavigateToPage(AppPageId.StudentExamResults);
    private void CtxGoTuition_Click(object sender, RoutedEventArgs e) => NavigateToPage(AppPageId.TuitionReconciliation);
    private void CtxGoPhotoAudit_Click(object sender, RoutedEventArgs e) => NavigateToPage(AppPageId.PhotoAudit);
    private void CtxGoCourse_Click(object sender, RoutedEventArgs e) => NavigateToPage(AppPageId.CourseResources);
    private void CtxCopySelectedCourse_Click(object sender, RoutedEventArgs e) => DataGridContextHelper.CopyToClipboard(_shell.SelectedCourse?.MaKH);

    private async void QuickSync_Click(object sender, RoutedEventArgs e) => await _shell.ReloadCoursesAndExplorerAsync();
    private void ThemeToggle_Click(object sender, RoutedEventArgs e) => _shell.ToggleTheme();

    private void ShowInfoMessage(string message) =>
        MessageBox.Show(this, message, AppMetadata.AppName, MessageBoxButton.OK, MessageBoxImage.Information);

    private void ShowErrorDialog(string title, Exception exception)
    {
        var sqlException = FindSqlException(exception);
        var detail = sqlException is not null
            ? $"SQL error {sqlException.Number}\n{sqlException.Message}\n\n{exception}"
            : exception.ToString();

        var dialog = new Window
        {
            Title = title,
            Icon = Icon,
            Width = 700,
            Height = 430,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ErrorDetailsView(GetFriendlyMessage(exception), detail)
        };
        dialog.SetResourceReference(BackgroundProperty, "SurfaceBrush");
        dialog.SetResourceReference(ForegroundProperty, "TextPrimaryBrush");
        dialog.ShowDialog();
    }

    private static string GetFriendlyMessage(Exception exception)
    {
        if (exception is ScheduleWriteException writeFailure) return writeFailure.Message;
        var sql = FindSqlException(exception);
        if (sql is null) return exception.Message;
        return sql.Number switch
        {
            18456 => "SQL Server từ chối đăng nhập. Hãy kiểm tra chế độ xác thực và thông tin tài khoản.",
            4060 or 262 => "Không mở được database hoặc tài khoản chưa có quyền truy cập database này.",
            -2 => "Kết nối SQL Server đã hết thời gian chờ.",
            53 or 40 or 2 => "Không tìm thấy SQL Server/instance. Hãy kiểm tra địa chỉ server và mạng.",
            _ => sql.Message
        };
    }

    private static SqlException? FindSqlException(Exception exception) => exception switch
    {
        SqlException sql => sql,
        AggregateException aggregate => aggregate.Flatten().InnerExceptions.Select(FindSqlException).FirstOrDefault(e => e is not null),
        _ when exception.InnerException is not null => FindSqlException(exception.InnerException),
        _ => null
    };
}

internal sealed class ErrorDetailsView : StackPanel
{
    public ErrorDetailsView(string message, string details)
    {
        Margin = new Thickness(16);
        Children.Add(new TextBlock { Text = message, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 4, 4, 12) });
        var box = new TextBox
        {
            Text = details,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Height = 275
        };
        Children.Add(box);
        var button = new Button { Content = "📋 Copy chi tiết kỹ thuật", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(4, 10, 4, 0) };
        button.Click += (_, _) => DataGridContextHelper.CopyToClipboard(details);
        Children.Add(button);
    }
}

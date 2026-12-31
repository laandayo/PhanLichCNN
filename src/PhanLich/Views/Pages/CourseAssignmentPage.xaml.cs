using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PhanLich.Models;
using PhanLich.Validation;
using PhanLich.ViewModels;

namespace PhanLich.Views.Pages;

public sealed record CandidateTeacherItem(
    Teacher Source,
    string MaGV,
    string TenGV,
    string? LoaiHinh,
    bool IsPendingNew,
    bool HasConflict,
    string WorkStatusText,
    string VehicleStatusText,
    string CombinedConflictNote)
{
    public string AssignStateText => IsPendingNew ? "➕ MỚI CHỜ LƯU" : "✓ Đã trong khóa";
}

public sealed record CandidateVehicleItem(
    TrainingVehicle Source,
    string BienSoXe,
    string? NhanHieu,
    string? HangXe,
    string? LoaiXe,
    bool IsPendingNew,
    bool HasConflict,
    string ConflictText)
{
    public string AssignStateText => IsPendingNew ? "➕ MỚI CHỜ LƯU" : "✓ Đã trong khóa";
}

public partial class CourseAssignmentPage : UserControl
{
    private readonly AppShellController _shell;
    private readonly HashSet<string> _pendingTeacherIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _pendingVehiclePlates = new(StringComparer.OrdinalIgnoreCase);
    private readonly ObservableCollection<CandidateTeacherItem> _availableTeachers = [];
    private readonly ObservableCollection<CandidateTeacherItem> _assignedTeachers = [];
    private readonly ObservableCollection<CandidateVehicleItem> _availableVehicles = [];
    private readonly ObservableCollection<CandidateVehicleItem> _assignedVehicles = [];
    private string? _lastCourseId;
    private bool _syncingUi;

    public CourseAssignmentPage(AppShellController shell)
    {
        InitializeComponent();
        _shell = shell;
        AvailableTeachersGrid.ItemsSource = _availableTeachers;
        AssignedTeachersGrid.ItemsSource = _assignedTeachers;
        AvailableVehiclesGrid.ItemsSource = _availableVehicles;
        AssignedVehiclesGrid.ItemsSource = _assignedVehicles;

        _shell.StateChanged += RefreshFromShell;
        RefreshFromShell();
    }

    public void RefreshFromShell()
    {
        _syncingUi = true;
        try
        {
            var currentCourseId = _shell.SelectedCourse?.MaKH;
            if (!string.Equals(_lastCourseId, currentCourseId, StringComparison.OrdinalIgnoreCase))
            {
                _lastCourseId = currentCourseId;
                _pendingTeacherIds.Clear();
                _pendingVehiclePlates.Clear();
                if (!CheckStartBox.IsKeyboardFocusWithin) CheckStartBox.Text = _shell.WindowStartText;
                if (!CheckEndBox.IsKeyboardFocusWithin) CheckEndBox.Text = _shell.WindowEndText;
            }
            else if (string.IsNullOrWhiteSpace(CheckStartBox.Text) && !string.IsNullOrWhiteSpace(_shell.WindowStartText))
            {
                CheckStartBox.Text = _shell.WindowStartText;
                CheckEndBox.Text = _shell.WindowEndText;
            }

            if (_shell.SelectedCourse is Course c)
            {
                CourseBannerTitle.Text = $"Khóa đang quản lý: {c.DisplayName}";
                CourseBannerSub.Text = c.NgayKG is DateTime kg && c.NgayBG is DateTime bg
                    ? $"Khai giảng: {kg:dd/MM/yyyy} · Bế giảng: {bg:dd/MM/yyyy} · Các dòng màu cam/đỏ là người/xe đang bận lịch ở khóa khác."
                    : "Chọn giáo viên và xe ở bảng bên trái để đưa vào khóa học.";
            }
            else
            {
                CourseBannerTitle.Text = "Hãy chọn khóa học trên thanh tiêu đề để quản lý Giáo viên & Xe tập";
                CourseBannerSub.Text = "Hệ thống tự động kiểm tra lịch bận xuyên khóa của từng giáo viên và xe tập trước khi gán.";
            }

            RebuildLists();
        }
        finally { _syncingUi = false; }
    }

    private void RebuildLists()
    {
        _availableTeachers.Clear();
        _assignedTeachers.Clear();
        _availableVehicles.Clear();
        _assignedVehicles.Clear();

        var hasStart = ScheduleDateParser.TryParse(CheckStartBox.Text, out var wStart);
        var hasEnd = ScheduleDateParser.TryParse(CheckEndBox.Text, out var wEnd);
        var hasWindow = hasStart && hasEnd && wStart < wEnd;
        WindowSummaryHint.Text = hasWindow ? $"({wStart:dd/MM/yyyy HH:mm} → {wEnd:dd/MM/yyyy HH:mm})" : "(Chưa chọn khung giờ)";
        var hideConflicts = HideConflictingCheck.IsChecked == true;
        var tSearch = TeacherSearchBox.Text?.Trim() ?? string.Empty;
        var vSearch = VehicleSearchBox.Text?.Trim() ?? string.Empty;

        var existingTeacherSet = new HashSet<string>(_shell.CourseTeachers.Select(t => t.MaGV), StringComparer.OrdinalIgnoreCase);
        var existingVehicleSet = new HashSet<string>(_shell.CourseVehicles.Select(v => v.BienSoXe), StringComparer.OrdinalIgnoreCase);

        // Clean any pending IDs that are now already saved in DB
        _pendingTeacherIds.RemoveWhere(existingTeacherSet.Contains);
        _pendingVehiclePlates.RemoveWhere(existingVehicleSet.Contains);

        var vehicleSchedByTeacher = _shell.Workspace.RawVehicleSchedules
            .Where(s => !string.IsNullOrWhiteSpace(s.MaGV))
            .GroupBy(s => s.MaGV!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);
        var workSchedByTeacher = _shell.Workspace.RawTeacherWorkSchedules
            .GroupBy(s => s.MaGV, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);
        var schedByPlate = _shell.Workspace.RawVehicleSchedules
            .GroupBy(s => s.BienSoXe, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);

        var allTeachers = _shell.Workspace.AllCenterTeachers.Count > 0 ? _shell.Workspace.AllCenterTeachers : _shell.CourseTeachers;
        var teacherLookup = allTeachers.ToDictionary(t => t.MaGV, StringComparer.OrdinalIgnoreCase);
        foreach (var ct in _shell.CourseTeachers) teacherLookup.TryAdd(ct.MaGV, ct);

        foreach (var t in teacherLookup.Values.OrderBy(x => x.MaGV))
        {
            vehicleSchedByTeacher.TryGetValue(t.MaGV, out var vList);
            workSchedByTeacher.TryGetValue(t.MaGV, out var wList);
            var vHit = hasWindow ? vList?.FirstOrDefault(s => ScheduleConflictEngine.Overlaps(wStart, wEnd, s.NgayBD, s.NgayKT)) : null;
            var wHit = hasWindow ? wList?.FirstOrDefault(s => ScheduleConflictEngine.Overlaps(wStart, wEnd, s.NgayBD, s.NgayKT)) : null;

            var hasConflict = vHit is not null || wHit is not null;
            var wText = !hasWindow ? "Chưa nhập giờ" : (wHit is not null ? $"⚠ Cấn LV ({wHit.MaKH} đến {wHit.NgayKT:dd/MM HH:mm})" : "✓ Rảnh LV");
            var vText = !hasWindow ? "Chưa nhập giờ" : (vHit is not null ? $"⚠ Bận xe ({vHit.BienSoXe} đến {vHit.NgayKT:dd/MM HH:mm})" : "✓ Rảnh xe");
            var combined = (wHit, vHit) switch
            {
                (not null, not null) => $"Cấn LV ({wHit.MaKH} đến {wHit.NgayKT:dd/MM HH:mm}) & Xe ({vHit.BienSoXe} đến {vHit.NgayKT:dd/MM HH:mm})",
                (not null, null) => $"Cấn LV khóa {wHit.MaKH} (đến {wHit.NgayKT:dd/MM HH:mm})",
                (null, not null) => $"Bận xe {vHit.BienSoXe} ({vHit.MaKH} đến {vHit.NgayKT:dd/MM HH:mm})",
                _ => hasWindow ? "✓ Rảnh cả LV & Xe" : "—"
            };

            var isExisting = existingTeacherSet.Contains(t.MaGV);
            var isPending = _pendingTeacherIds.Contains(t.MaGV);
            var item = new CandidateTeacherItem(t, t.MaGV, t.DisplayName, t.LoaiHinhDaoTao, isPending, hasConflict, wText, vText, combined);

            if (isExisting || isPending)
            {
                _assignedTeachers.Add(item);
            }
            else
            {
                if (hideConflicts && hasConflict) continue;
                if (!string.IsNullOrWhiteSpace(tSearch) &&
                    !t.MaGV.Contains(tSearch, StringComparison.OrdinalIgnoreCase) &&
                    !t.DisplayName.Contains(tSearch, StringComparison.OrdinalIgnoreCase))
                    continue;
                _availableTeachers.Add(item);
            }
        }

        var allVehicles = _shell.Workspace.AllCenterVehicles.Count > 0 ? _shell.Workspace.AllCenterVehicles : _shell.CourseVehicles;
        var vehicleLookup = allVehicles.ToDictionary(v => v.BienSoXe, StringComparer.OrdinalIgnoreCase);
        foreach (var cv in _shell.CourseVehicles) vehicleLookup.TryAdd(cv.BienSoXe, cv);

        foreach (var v in vehicleLookup.Values.OrderBy(x => x.BienSoXe))
        {
            schedByPlate.TryGetValue(v.BienSoXe, out var sList);
            var hit = hasWindow ? sList?.FirstOrDefault(s => ScheduleConflictEngine.Overlaps(wStart, wEnd, s.NgayBD, s.NgayKT)) : null;
            var hasConflict = hit is not null;
            var cText = !hasWindow
                ? "Nhập khung giờ để kiểm tra"
                : (hit is not null ? $"⚠ Kẹt khóa {hit.MaKH} ({ScheduleDateParser.Format(hit.NgayBD)} – {ScheduleDateParser.Format(hit.NgayKT)})" : "✓ Rảnh trong khung giờ");

            var isExisting = existingVehicleSet.Contains(v.BienSoXe);
            var isPending = _pendingVehiclePlates.Contains(v.BienSoXe);
            var item = new CandidateVehicleItem(v, v.BienSoXe, v.NhanHieu, v.HangXe, v.LoaiXe, isPending, hasConflict, cText);

            if (isExisting || isPending)
            {
                _assignedVehicles.Add(item);
            }
            else
            {
                if (hideConflicts && hasConflict) continue;
                if (!string.IsNullOrWhiteSpace(vSearch) &&
                    !v.BienSoXe.Contains(vSearch, StringComparison.OrdinalIgnoreCase) &&
                    !(v.NhanHieu?.Contains(vSearch, StringComparison.OrdinalIgnoreCase) == true) &&
                    !(v.HangXe?.Contains(vSearch, StringComparison.OrdinalIgnoreCase) == true))
                    continue;
                _availableVehicles.Add(item);
            }
        }

        var pendingTotal = _pendingTeacherIds.Count + _pendingVehiclePlates.Count;
        AvailTeachersHeader.Text = $"GIÁO VIÊN CHƯA GÁN ({_availableTeachers.Count})";
        AssignedTeachersHeader.Text = $"GIÁO VIÊN TRONG KHÓA ({_shell.CourseTeachers.Count} đã lưu + {_pendingTeacherIds.Count} chờ lưu)";
        AvailVehiclesHeader.Text = $"XE TẬP CHƯA GÁN ({_availableVehicles.Count})";
        AssignedVehiclesHeader.Text = $"XE TẬP TRONG KHÓA ({_shell.CourseVehicles.Count} đã lưu + {_pendingVehiclePlates.Count} chờ lưu)";

        SaveAssignBtn.Content = _shell.IsBrowseOnlyMode
            ? "🔒 Đang ở Chế độ Dò (Chỉ xem)"
            : $"💾 Lưu Gán vào Khóa học ({pendingTotal} mới)";
        SaveAssignBtn.ToolTip = _shell.IsBrowseOnlyMode
            ? "Đang ở Chế độ Dò (Chỉ xem). Nhấn giữ nút 'Chế độ Dò' 1 giây ở thanh bên trái để mở khóa ghi dữ liệu."
            : "Lưu danh sách Giáo viên và Xe tập mới vào khóa học đang chọn.";
        SaveAssignBtn.IsEnabled = _shell.IsIdle && _shell.SelectedCourse is not null && _shell.CanWriteCourseMemberships && pendingTotal > 0;
        ClearPendingBtn.IsEnabled = _shell.IsIdle && pendingTotal > 0;
    }

    private void WindowOrFilter_Changed(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        RebuildLists();
    }

    private void HideConflict_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        RebuildLists();
    }

    private void UseCourseDates_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.SelectedCourse is not Course c)
        {
            _shell.RequestMessage("Hãy chọn khóa học trên thanh tiêu đề trước.");
            return;
        }
        var (s, en) = CourseDateRules.SuggestDefaultWindow(c, _shell.Settings);
        CheckStartBox.Text = ScheduleDateParser.Format(s);
        CheckEndBox.Text = ScheduleDateParser.Format(en);
        RebuildLists();
    }

    private void AddSelectedTeachers_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.SelectedCourse is null) { _shell.RequestMessage("Hãy chọn khóa học trên thanh tiêu đề trước."); return; }
        var selected = AvailableTeachersGrid.SelectedItems.OfType<CandidateTeacherItem>().ToList();
        if (selected.Count == 0) return;
        foreach (var item in selected) _pendingTeacherIds.Add(item.MaGV);
        RebuildLists();
    }

    private void RemovePendingTeachers_Click(object sender, RoutedEventArgs e)
    {
        var selected = AssignedTeachersGrid.SelectedItems.OfType<CandidateTeacherItem>().Where(x => x.IsPendingNew).ToList();
        if (selected.Count == 0) return;
        foreach (var item in selected) _pendingTeacherIds.Remove(item.MaGV);
        RebuildLists();
    }

    private void StageAllFreeTeachers_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.SelectedCourse is null) { _shell.RequestMessage("Hãy chọn khóa học trên thanh tiêu đề trước."); return; }
        foreach (var item in _availableTeachers.Where(x => !x.HasConflict).ToList())
            _pendingTeacherIds.Add(item.MaGV);
        RebuildLists();
    }

    private void AddSelectedVehicles_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.SelectedCourse is null) { _shell.RequestMessage("Hãy chọn khóa học trên thanh tiêu đề trước."); return; }
        var selected = AvailableVehiclesGrid.SelectedItems.OfType<CandidateVehicleItem>().ToList();
        if (selected.Count == 0) return;
        foreach (var item in selected) _pendingVehiclePlates.Add(item.BienSoXe);
        RebuildLists();
    }

    private void RemovePendingVehicles_Click(object sender, RoutedEventArgs e)
    {
        var selected = AssignedVehiclesGrid.SelectedItems.OfType<CandidateVehicleItem>().Where(x => x.IsPendingNew).ToList();
        if (selected.Count == 0) return;
        foreach (var item in selected) _pendingVehiclePlates.Remove(item.BienSoXe);
        RebuildLists();
    }

    private void StageAllFreeVehicles_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.SelectedCourse is null) { _shell.RequestMessage("Hãy chọn khóa học trên thanh tiêu đề trước."); return; }
        foreach (var item in _availableVehicles.Where(x => !x.HasConflict).ToList())
            _pendingVehiclePlates.Add(item.BienSoXe);
        RebuildLists();
    }

    private void ClearPending_Click(object sender, RoutedEventArgs e)
    {
        _pendingTeacherIds.Clear();
        _pendingVehiclePlates.Clear();
        RebuildLists();
    }

    private async void SaveAssignments_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.IsBrowseOnlyMode)
        {
            _shell.RequestMessage("Phần mềm đang ở Chế độ Dò (Chỉ xem). Hãy nhấn giữ nút 'Chế độ Dò' 1 giây ở thanh bên trái để mở khóa lưu dữ liệu.");
            return;
        }
        if (_shell.SelectedCourse is not Course course) return;
        var newTeachers = _assignedTeachers.Where(x => x.IsPendingNew).Select(x => x.Source).ToList();
        var newVehicles = _assignedVehicles.Where(x => x.IsPendingNew).Select(x => x.Source).ToList();
        if (newTeachers.Count == 0 && newVehicles.Count == 0) return;

        var conflictCount = _assignedTeachers.Count(x => x.IsPendingNew && x.HasConflict) +
                            _assignedVehicles.Count(x => x.IsPendingNew && x.HasConflict);
        var warnText = conflictCount > 0
            ? $"\n\n⚠ CẢNH BÁO: Có {conflictCount} người/xe mới chọn đang có dấu hiệu cấn lịch trong khung giờ dự kiến!"
            : string.Empty;

        var owner = Window.GetWindow(this)!;
        var confirm = MessageBox.Show(
            owner,
            $"Xác nhận gán vào khóa {course.DisplayName}:\n• Giáo viên mới: {newTeachers.Count}\n• Xe tập mới: {newVehicles.Count}{warnText}\n\nHệ thống sẽ gọi Stored Procedure gốc trong một transaction. Tiếp tục?",
            "Xác nhận Gán vào Khóa học",
            MessageBoxButton.YesNo,
            conflictCount > 0 ? MessageBoxImage.Warning : MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            var (addedT, addedV) = await _shell.AssignResourcesToSelectedCourseAsync(newTeachers, newVehicles);
            _pendingTeacherIds.Clear();
            _pendingVehiclePlates.Clear();
            RebuildLists();
            _shell.RequestMessage($"Đã lưu thành công vào khóa {course.DisplayName}:\n• Giáo viên thêm mới: {addedT}\n• Xe tập thêm mới: {addedV}");
        }
        catch (Exception ex)
        {
            _shell.ReportError("Không lưu được danh sách gán vào khóa học", ex);
        }
    }

    private void SyncCheckWindowToQuickBuilder()
    {
        if (ScheduleDateParser.TryParse(CheckStartBox.Text, out var wStart) &&
            ScheduleDateParser.TryParse(CheckEndBox.Text, out var wEnd) &&
            wStart < wEnd)
        {
            _shell.QuickStartText = ScheduleDateParser.Format(wStart);
            _shell.QuickEndText = ScheduleDateParser.Format(wEnd);
            _shell.StageForQuickSchedule(null, null, navigateToBatch: false);
        }
    }

    private void GoStep2_Click(object sender, RoutedEventArgs e)
    {
        SyncCheckWindowToQuickBuilder();
        _shell.RequestNavigate(AppPageId.BatchSchedule);
    }

    private void GoStep3_Click(object sender, RoutedEventArgs e)
    {
        SyncCheckWindowToQuickBuilder();
        _shell.RequestNavigate(AppPageId.TeacherWorkBatch);
    }

    private void Grid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e) =>
        DataGridContextHelper.SelectRowUnderMouse(sender, e);

    private void CtxInspectAvailTeacher_Click(object sender, RoutedEventArgs e) =>
        _shell.NavigateAndFocusTeacher((AvailableTeachersGrid.SelectedItem as CandidateTeacherItem)?.MaGV);

    private void CtxCopyAvailTeacher_Click(object sender, RoutedEventArgs e)
    {
        if (AvailableTeachersGrid.SelectedItem is CandidateTeacherItem item)
            DataGridContextHelper.CopyToClipboard($"{item.MaGV} - {item.TenGV}");
    }

    private void CtxInspectAssignedTeacher_Click(object sender, RoutedEventArgs e) =>
        _shell.NavigateAndFocusTeacher((AssignedTeachersGrid.SelectedItem as CandidateTeacherItem)?.MaGV);

    private void CtxSendTeacherToStep2_Click(object sender, RoutedEventArgs e) =>
        _shell.StageForQuickSchedule((AssignedTeachersGrid.SelectedItem as CandidateTeacherItem)?.MaGV, null, navigateToBatch: true);

    private void CtxSendTeacherToStep3_Click(object sender, RoutedEventArgs e) =>
        _shell.StageForTeacherWorkSchedule((AssignedTeachersGrid.SelectedItem as CandidateTeacherItem)?.MaGV, navigateToWorkPage: true);

    private void CtxInspectAvailVehicle_Click(object sender, RoutedEventArgs e) =>
        _shell.NavigateAndFocusVehicle((AvailableVehiclesGrid.SelectedItem as CandidateVehicleItem)?.BienSoXe);

    private void CtxCopyAvailPlate_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard((AvailableVehiclesGrid.SelectedItem as CandidateVehicleItem)?.BienSoXe);

    private void CtxInspectAssignedVehicle_Click(object sender, RoutedEventArgs e) =>
        _shell.NavigateAndFocusVehicle((AssignedVehiclesGrid.SelectedItem as CandidateVehicleItem)?.BienSoXe);

    private void CtxSendVehicleToStep2_Click(object sender, RoutedEventArgs e) =>
        _shell.StageForQuickSchedule(null, (AssignedVehiclesGrid.SelectedItem as CandidateVehicleItem)?.BienSoXe, navigateToBatch: true);
}

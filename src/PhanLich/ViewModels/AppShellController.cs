using System.IO;
using Microsoft.Data.SqlClient;
using PhanLich.Database;
using PhanLich.Models;
using PhanLich.Services;
using PhanLich.Settings;
using PhanLich.Themes;
using PhanLich.Validation;

namespace PhanLich.ViewModels;

public enum AppPageId
{
    CourseAssignment,
    BatchSchedule,
    TeacherWorkBatch,
    StudentAdmission,
    StudentExamResults,
    TuitionReconciliation,
    PhotoAudit,
    LegacyCourseCopy,
    Overview,
    Teachers,
    Vehicles,
    CourseResources,
    SettingsConnection
}

public sealed class AppShellController
{
    public AppSettingsService SettingsService { get; } = new();
    public AppSettings Settings { get; }
    public GplxDatabaseAdapter Database { get; } = new(new DatabaseDiscoveryService());
    public GplxScheduleRepository ScheduleRepository { get; } = new();
    public GplxStudentResultRepository StudentResultRepository { get; } = new();
    public GplxStudentAdmissionRepository StudentAdmissionRepository { get; } = new();
    public RecruiterCompanionRepository CompanionRepository { get; } = new();
    public LegacyCourseMigrationRepository LegacyMigrationRepository { get; } = new();
    public GitHubUpdateService UpdateService { get; } = new();
    public ScheduleWorkspaceViewModel Workspace { get; }
    public TeacherWorkWorkspaceViewModel TeacherWorkWorkspace { get; }
    public StudentAdmissionWorkspaceViewModel StudentAdmissionWorkspace { get; }
    public StudentExamWorkspaceViewModel StudentExamWorkspace { get; }
    public TuitionReconciliationViewModel TuitionWorkspace { get; }
    public PhotoAuditViewModel PhotoAuditWorkspace { get; }
    public LegacyCourseCopyViewModel LegacyCourseCopyWorkspace { get; }

    public SqlConnectionSettings? LastSuccessfulSettings { get; private set; }
    public SqlConnectionSettings? ActiveCompanionSettings { get; private set; }
    public string CompanionConnectionBanner { get; private set; } = "Chưa cấu hình CSDL phụ lưu Cán bộ tuyển sinh.";
    public DatabaseCapabilities? Capabilities { get; private set; }
    public IReadOnlyList<Course> AllCourses { get; private set; } = [];
    public IReadOnlyList<TrainingSubject> Subjects { get; private set; } = [];
    public Course? SelectedCourse { get; private set; }
    public IReadOnlyList<Teacher> CourseTeachers { get; private set; } = [];
    public IReadOnlyList<TrainingVehicle> CourseVehicles { get; private set; } = [];

    public bool IsBusy { get; private set; }
    public bool IsBrowseOnlyMode { get; private set; } = true;
    public double? ProgressPercentage { get; private set; }
    public string FooterMessage { get; private set; } = "Chưa kết nối SQL Server — mở mục 'Kết nối & Cài đặt' để bắt đầu.";
    public string ConnectionBanner { get; private set; } = "Chưa kết nối";
    public string CompatibilityBanner { get; private set; } = "Chưa kiểm tra tương thích";
    public IReadOnlyList<string> CapabilityLines { get; private set; } = [];

    // Shared filter window across Explorer & Assignment pages
    public string WindowStartText { get; set; } = string.Empty;
    public string WindowEndText { get; set; } = string.Empty;
    public string SearchKeyword { get; set; } = string.Empty;
    public bool OnlySelectedCourseResources { get; set; }
    public bool OnlyFreeTeachers { get; set; }
    public bool OnlyFreeVehicles { get; set; }

    // Staged quick-builder values
    public string QuickStartText { get; set; } = string.Empty;
    public string QuickEndText { get; set; } = string.Empty;
    public string QuickLocationText { get; set; } = string.Empty;
    public string QuickNoteText { get; set; } = string.Empty;
    public string? StagedTeacherId { get; set; }
    public string? StagedVehiclePlate { get; set; }
    public string? StagedWorkTeacherId { get; set; }

    public bool CanEnterScheduling => Capabilities?.CanEnterScheduling == true;
    public bool CanLoadCourseStudents => Capabilities?.CanLoadCourseStudents == true;
    public bool RawCanWriteVehicleSchedules => Capabilities?.CanWriteVehicleSchedules == true;
    public bool RawCanWriteTeacherWorkSchedules => Capabilities?.CanWriteTeacherWorkSchedules == true;
    public bool CanWriteCourseMemberships => !IsBrowseOnlyMode && Capabilities?.CanWriteCourseMemberships == true;
    public bool CanWriteVehicleSchedules => !IsBrowseOnlyMode && Capabilities?.CanWriteVehicleSchedules == true;
    public bool CanWriteTeacherWorkSchedules => !IsBrowseOnlyMode && Capabilities?.CanWriteTeacherWorkSchedules == true;
    public bool CanWriteStudentExamResults => !IsBrowseOnlyMode && Capabilities?.CanWriteStudentExamResults == true;
    public bool CanWriteStudentAdmissions => !IsBrowseOnlyMode && Capabilities?.CanWriteStudentAdmissions == true;
    public bool IsIdle => !IsBusy && !Workspace.IsBusy && !TeacherWorkWorkspace.IsBusy && !StudentAdmissionWorkspace.IsBusy && !StudentExamWorkspace.IsBusy && !TuitionWorkspace.IsBusy && !PhotoAuditWorkspace.IsBusy && !LegacyCourseCopyWorkspace.IsBusy;

    public bool HasSavedMainConnection =>
        !string.IsNullOrWhiteSpace(Settings.LastServer) &&
        !string.IsNullOrWhiteSpace(Settings.LastDatabase);

    public event Action? StateChanged;
    public event Action<AppPageId>? NavigationRequested;
    public event Action<string>? FocusTeacherRequested;
    public event Action<string>? FocusVehicleRequested;
    public event Action? QuickBuilderStagingChanged;
    public event Action<string, Exception>? ErrorOccurred;
    public event Action<string>? MessageRequested;

    public AppShellController()
    {
        Settings = SettingsService.Load();
        ThemeManager.ApplyTheme(Settings.IsDarkTheme, IsBrowseOnlyMode);

        var vehicleValidation = new ScheduleValidationService(ScheduleRepository, new ScheduleConflictEngine());
        Workspace = new ScheduleWorkspaceViewModel(ScheduleRepository, vehicleValidation)
        {
            BlockTeacherConflicts = Settings.BlockTeacherDoubleBooking
        };
        Workspace.PropertyChanged += (_, _) => RaiseStateChanged();

        var teacherWorkValidation = new TeacherWorkValidationService(ScheduleRepository);
        TeacherWorkWorkspace = new TeacherWorkWorkspaceViewModel(ScheduleRepository, teacherWorkValidation);
        TeacherWorkWorkspace.PropertyChanged += (_, _) => RaiseStateChanged();

        StudentAdmissionWorkspace = new StudentAdmissionWorkspaceViewModel(StudentAdmissionRepository);
        StudentAdmissionWorkspace.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(StudentAdmissionWorkspaceViewModel.LastImportedRawRows))
                PhotoAuditWorkspace.UpdateAdmissionRecruitersSnapshot(StudentAdmissionWorkspace.LastImportedRawRows);
            RaiseStateChanged();
        };

        StudentExamWorkspace = new StudentExamWorkspaceViewModel(StudentResultRepository);
        StudentExamWorkspace.PropertyChanged += (_, _) => RaiseStateChanged();

        PhotoAuditWorkspace = new PhotoAuditViewModel();
        PhotoAuditWorkspace.PropertyChanged += (_, _) => RaiseStateChanged();

        LegacyCourseCopyWorkspace = new LegacyCourseCopyViewModel(LegacyMigrationRepository);
        LegacyCourseCopyWorkspace.PropertyChanged += (_, _) => RaiseStateChanged();

        TuitionWorkspace = new TuitionReconciliationViewModel(StudentResultRepository);
        TuitionWorkspace.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(TuitionReconciliationViewModel.PaidFileBadge) or nameof(TuitionReconciliationViewModel.Summary))
                PhotoAuditWorkspace.UpdateTuitionRecruitersSnapshot(TuitionWorkspace.PreviewRows);
            RaiseStateChanged();
        };

        var (defStart, defEnd) = CourseDateRules.SuggestDefaultWindow(null, Settings);
        QuickStartText = ScheduleDateParser.Format(defStart);
        QuickEndText = ScheduleDateParser.Format(defEnd);
        QuickLocationText = Settings.DefaultLocation;

        InitializeCompanionSettingsFromConfig();
    }

    private void InitializeCompanionSettingsFromConfig()
    {
        if (Settings.CompanionDbEnabled &&
            !string.IsNullOrWhiteSpace(Settings.CompanionServer) &&
            !string.IsNullOrWhiteSpace(Settings.CompanionDatabase))
        {
            ActiveCompanionSettings = new SqlConnectionSettings(
                Settings.CompanionServer.Trim(),
                Settings.CompanionDatabase.Trim(),
                Settings.CompanionUseWindowsAuthentication,
                Settings.CompanionUseWindowsAuthentication ? string.Empty : Settings.CompanionUserName,
                Settings.CompanionUseWindowsAuthentication ? string.Empty : LocalSecretProtector.Unprotect(Settings.CompanionPasswordProtected));
            CompanionConnectionBanner = $"Đã cấu hình CSDL phụ · Server: {ActiveCompanionSettings.Server} · DB: {ActiveCompanionSettings.Database}";
        }
        else
        {
            ActiveCompanionSettings = null;
            CompanionConnectionBanner = "Chưa bật / chưa cấu hình CSDL phụ lưu Cán bộ tuyển sinh.";
        }
    }

    public async Task<IReadOnlyList<string>> TestCompanionConnectionAsync(SqlConnectionSettings candidate)
    {
        try
        {
            SetBusy(true, "Đang kiểm tra kết nối CSDL phụ (SQL Server)…");
            var dbs = await CompanionRepository.TestConnectionAndListDatabasesAsync(candidate);
            CompanionConnectionBanner = $"Kết nối OK tới Server CSDL phụ '{candidate.Server}' ({dbs.Count} database khả dụng).";
            FooterMessage = CompanionConnectionBanner;
            return dbs;
        }
        catch (Exception ex)
        {
            CompanionConnectionBanner = $"Lỗi kết nối CSDL phụ: {ex.Message}";
            ReportError("Không thể kết nối CSDL phụ lưu CBTS", ex);
            return [];
        }
        finally { SetBusy(false); }
    }

    public async Task<bool> ConnectAndSaveCompanionDatabaseAsync(SqlConnectionSettings candidate, bool enabled)
    {
        try
        {
            SetBusy(true, enabled ? "Đang kết nối & kiểm tra bảng trên CSDL phụ…" : "Đang lưu cấu hình tắt CSDL phụ…");

            Settings.CompanionDbEnabled = enabled;
            Settings.CompanionServer = candidate.Server?.Trim() ?? string.Empty;
            Settings.CompanionDatabase = string.IsNullOrWhiteSpace(candidate.Database)
                ? RecruiterCompanionRepository.DefaultDatabaseName
                : candidate.Database.Trim();
            Settings.CompanionUseWindowsAuthentication = candidate.UseWindowsAuthentication;
            Settings.CompanionUserName = candidate.UseWindowsAuthentication ? string.Empty : (candidate.UserName?.Trim() ?? string.Empty);
            Settings.CompanionPasswordProtected = (!candidate.UseWindowsAuthentication && Settings.RememberConnectionInfo)
                ? LocalSecretProtector.Protect(candidate.Password)
                : string.Empty;

            if (enabled)
            {
                if (string.IsNullOrWhiteSpace(Settings.CompanionServer) || string.IsNullOrWhiteSpace(Settings.CompanionDatabase))
                {
                    MessageRequested?.Invoke("Hãy nhập đầy đủ Server / Instance và tên Database phụ (VD: PhanLich_Support).");
                    return false;
                }

                var normalized = new SqlConnectionSettings(
                    Settings.CompanionServer,
                    Settings.CompanionDatabase,
                    Settings.CompanionUseWindowsAuthentication,
                    Settings.CompanionUserName,
                    candidate.Password);

                if (IsBrowseOnlyMode)
                {
                    await CompanionRepository.TestConnectionAndListDatabasesAsync(normalized);
                    ActiveCompanionSettings = normalized;
                    CompanionConnectionBanner = $"Đã kết nối CSDL phụ (Chế độ Dò - chỉ đọc) · DB: {normalized.Database} ({normalized.Server})";
                }
                else
                {
                    await CompanionRepository.EnsureSchemaAsync(normalized);
                    ActiveCompanionSettings = normalized;
                    CompanionConnectionBanner = $"Đã kết nối & sẵn sàng bảng CBTS · DB: {normalized.Database} ({normalized.Server})";
                }

                if (SelectedCourse is Course c)
                    await RefreshPhotoAuditCompanionRecruitersAsync(c);
            }
            else
            {
                ActiveCompanionSettings = null;
                CompanionConnectionBanner = "Đã tắt CSDL phụ lưu Cán bộ tuyển sinh (vẫn dùng bộ nhớ cục bộ nếu có).";
            }

            SettingsService.TrySave(Settings);
            FooterMessage = CompanionConnectionBanner;
            RaiseStateChanged();
            return true;
        }
        catch (Exception ex)
        {
            CompanionConnectionBanner = $"Không kết nối được CSDL phụ: {ex.Message}";
            ReportError("Không thể kết nối hoặc khởi tạo bảng trên CSDL phụ", ex);
            return false;
        }
        finally { SetBusy(false); }
    }

    public async Task RefreshPhotoAuditCompanionRecruitersAsync(Course course)
    {
        if (ActiveCompanionSettings is null)
        {
            PhotoAuditWorkspace.UpdateCompanionDbRecruiters([]);
            return;
        }

        try
        {
            var entries = await CompanionRepository.LoadRecruitersForCourseAsync(ActiveCompanionSettings, course.MaKH);
            PhotoAuditWorkspace.UpdateCompanionDbRecruiters(entries);
            CompanionConnectionBanner = $"CSDL phụ OK · DB: {ActiveCompanionSettings.Database} ({entries.Count} CBTS ở khóa {course.MaKH})";
        }
        catch (Exception ex)
        {
            CompanionConnectionBanner = $"⚠ Chưa đọc được CSDL phụ ({ActiveCompanionSettings.Database}): {ex.Message}";
            Log($"companion db load error: {ex.Message}");
        }
    }

    public async Task<int> SyncRecruitersToCompanionDbAsync(string maKH, IEnumerable<RecruiterCompanionEntry> entries)
    {
        EnsureEditableMode("lưu/đồng bộ Cán bộ tuyển sinh vào CSDL phụ");
        if (ActiveCompanionSettings is null)
            return 0;

        var saved = await CompanionRepository.UpsertRecruitersAsync(ActiveCompanionSettings, maKH, entries);
        if (SelectedCourse is Course c && string.Equals(c.MaKH, maKH, StringComparison.OrdinalIgnoreCase))
            await RefreshPhotoAuditCompanionRecruitersAsync(c);
        return saved;
    }

    public void SetBrowseOnlyMode(bool browseOnly)
    {
        if (IsBrowseOnlyMode == browseOnly)
            return;

        IsBrowseOnlyMode = browseOnly;
        ThemeManager.ApplyTheme(Settings.IsDarkTheme, IsBrowseOnlyMode);
        FooterMessage = browseOnly
            ? "Đã bật Chế độ Dò (Chỉ xem & tra cứu — Đã khóa mọi thao tác thay đổi dữ liệu)."
            : "Đã chuyển sang Chế độ Thường (Cho phép lưu và cập nhật dữ liệu).";
        RaiseStateChanged();
    }

    public void ToggleBrowseOnlyMode() => SetBrowseOnlyMode(!IsBrowseOnlyMode);

    public void EnsureEditableMode(string actionDescription)
    {
        if (IsBrowseOnlyMode)
        {
            throw new InvalidOperationException(
                $"Phần mềm đang ở Chế độ Dò (Chỉ xem) — không thể {actionDescription}. " +
                "Hãy nhấn giữ nút 'Chế độ Dò' ở góc dưới thanh bên trái khoảng 1 giây để chuyển sang Chế độ Thường.");
        }
    }

    public SqlConnectionSettings? BuildSavedMainConnectionSettings()
    {
        if (!HasSavedMainConnection)
            return null;

        return new SqlConnectionSettings(
            Settings.LastServer.Trim(),
            Settings.LastDatabase.Trim(),
            Settings.UseWindowsAuthentication,
            Settings.UseWindowsAuthentication ? string.Empty : Settings.LastUserName.Trim(),
            Settings.UseWindowsAuthentication ? string.Empty : LocalSecretProtector.Unprotect(Settings.LastPasswordProtected));
    }

    public async Task<bool> TryAutoConnectOnStartupAsync()
    {
        if (BuildSavedMainConnectionSettings() is not SqlConnectionSettings saved)
            return false;

        return await DiscoverDatabaseAsync(saved, reportFailureDialog: false);
    }

    public void RequestNavigate(AppPageId page) => NavigationRequested?.Invoke(page);

    public void NavigateAndFocusTeacher(string? maGV)
    {
        if (string.IsNullOrWhiteSpace(maGV)) return;
        Workspace.SelectTeacherForDetail(maGV);
        NavigationRequested?.Invoke(AppPageId.Teachers);
        FocusTeacherRequested?.Invoke(maGV);
    }

    public void NavigateAndFocusVehicle(string? bienSoXe)
    {
        if (string.IsNullOrWhiteSpace(bienSoXe)) return;
        Workspace.SelectVehicleForDetail(bienSoXe);
        NavigationRequested?.Invoke(AppPageId.Vehicles);
        FocusVehicleRequested?.Invoke(bienSoXe);
    }

    public void StageForQuickSchedule(string? maGV, string? bienSoXe, bool navigateToBatch = true)
    {
        if (!string.IsNullOrWhiteSpace(maGV)) StagedTeacherId = maGV;
        if (!string.IsNullOrWhiteSpace(bienSoXe)) StagedVehiclePlate = bienSoXe;
        QuickBuilderStagingChanged?.Invoke();
        if (navigateToBatch)
            NavigationRequested?.Invoke(AppPageId.BatchSchedule);
    }

    public void StageForTeacherWorkSchedule(string? maGV, bool navigateToWorkPage = true)
    {
        if (!string.IsNullOrWhiteSpace(maGV)) StagedWorkTeacherId = maGV;
        QuickBuilderStagingChanged?.Invoke();
        if (navigateToWorkPage)
            NavigationRequested?.Invoke(AppPageId.TeacherWorkBatch);
    }

    public void ToggleTheme()
    {
        var nextDark = !ThemeManager.IsDark;
        Settings.Theme = nextDark ? "Dark" : "Light";
        ThemeManager.ApplyTheme(nextDark, IsBrowseOnlyMode);
        SettingsService.TrySave(Settings);
        FooterMessage = nextDark ? "Đã chuyển sang giao diện Tông Tối (Dark Mode)." : "Đã chuyển sang giao diện Tông Sáng (Light Mode).";
        RaiseStateChanged();
    }

    public void SaveAndApplySettings()
    {
        Settings.Sanitize();
        ThemeManager.ApplyTheme(Settings.IsDarkTheme, IsBrowseOnlyMode);
        Workspace.BlockTeacherConflicts = Settings.BlockTeacherDoubleBooking;
        if (string.IsNullOrWhiteSpace(QuickLocationText))
            QuickLocationText = Settings.DefaultLocation;
        SettingsService.TrySave(Settings);
        FooterMessage = $"Đã lưu cài đặt vào {SettingsService.ActiveFilePath}";
        RaiseStateChanged();
    }

    public SqlConnectionSettings RequireActiveConnection()
    {
        if (LastSuccessfulSettings is null)
            throw new InvalidOperationException("Chưa kết nối database. Hãy mở trang 'Kết nối & Cài đặt' và bấm 'Kết nối & Discover DB'.");
        return LastSuccessfulSettings;
    }

    public async Task<IReadOnlyList<string>> TestConnectionAsync(SqlConnectionSettings candidate)
    {
        try
        {
            SetBusy(true, "Đang kiểm tra kết nối SQL Server…");
            if (LastSuccessfulSettings is not null && !SameSettings(LastSuccessfulSettings, candidate))
                ResetDatabaseSession();

            var result = await Database.TestConnectionAsync(candidate);
            LastSuccessfulSettings = candidate;
            SaveConnectionToSettingsIfEnabled(candidate);

            ConnectionBanner = string.IsNullOrWhiteSpace(candidate.Database)
                ? $"Đã kết nối Server · SQL Server {result.Version} · Hãy chọn Database."
                : $"Connected · SQL Server {result.Version} · DB: {result.Database}";
            FooterMessage = ConnectionBanner;

            IReadOnlyList<string> dbs = [];
            try { dbs = await Database.GetVisibleDatabasesAsync(candidate); }
            catch (SqlException) { }
            Log("connection test ok");
            return dbs;
        }
        catch (Exception ex)
        {
            ReportError("Không thể kết nối SQL Server", ex);
            return [];
        }
        finally { SetBusy(false); }
    }

    public async Task<bool> DiscoverDatabaseAsync(SqlConnectionSettings candidate, bool reportFailureDialog = true)
    {
        try
        {
            SetBusy(true, "Đang đọc metadata, kiểm tra tương thích và tải danh mục…");
            if (string.IsNullOrWhiteSpace(candidate.Database))
            {
                if (reportFailureDialog)
                    MessageRequested?.Invoke("Hãy chọn hoặc nhập tên Database trước khi bấm Kết nối & Discover DB.");
                return false;
            }

            var report = await Database.DiscoverAsync(candidate);
            if (LastSuccessfulSettings is not null && !SameSettings(LastSuccessfulSettings, candidate))
                ResetDatabaseSession();

            LastSuccessfulSettings = candidate;
            Capabilities = report.Capabilities;
            SaveConnectionToSettingsIfEnabled(candidate);

            ConnectionBanner = $"SQL Server {report.ServerVersion} · DB: {report.DatabaseName}";
            CompatibilityBanner = report.Capabilities.CanWriteVehicleSchedules && report.Capabilities.CanWriteTeacherWorkSchedules
                ? "READY — Đủ quyền Gán khóa học, Phân lịch Xe & Phân lịch Giáo viên"
                : (report.Capabilities.CanWriteVehicleSchedules
                    ? "READY (Lịch Xe) — Xem mục Báo cáo tương thích để biết quyền từng chức năng"
                    : (report.Capabilities.CanEnterScheduling
                        ? "READ / VALIDATE ONLY — Các chức năng Ghi đang khóa"
                        : "INCOMPATIBLE — Thiếu bảng hoặc cột bắt buộc"));
            CapabilityLines = BuildCapabilityLines(report.Capabilities);
            Log($"discovery complete for {report.DatabaseName}");

            if (report.Capabilities.CanLoadCourses)
                AllCourses = await Database.LoadCoursesAsync(candidate);

            if (report.Capabilities.CanEnterScheduling)
            {
                Subjects = await Database.LoadSubjectsAsync(candidate, report.Capabilities.HasSubjectsProcedure);
                if (Settings.AutoLoadExplorerOnConnect)
                    await ReloadExplorerInternalAsync(candidate);
            }

            if (AllCourses.Count > 0 && SelectedCourse is null)
                await SelectCourseAsync(AllCourses[0]);

            FooterMessage = report.Capabilities.CanEnterScheduling
                ? $"Kết nối sẵn sàng ({AllCourses.Count} khóa học, {Subjects.Count} môn học, {Workspace.TotalRawSchedulesCount} lịch xe, {Workspace.TotalRawTeacherWorkCount} lịch GV)."
                : "Database chưa tương thích đầy đủ — xem chi tiết ở mục Kết nối & Cài đặt.";
            RaiseStateChanged();
            return report.Capabilities.CanEnterScheduling;
        }
        catch (Exception ex)
        {
            if (reportFailureDialog)
            {
                ReportError("Discover Database thất bại", ex);
            }
            else
            {
                Log($"startup auto-connect failed: {ex.Message}");
                ConnectionBanner = $"Chưa tự kết nối được ({Settings.LastDatabase})";
                FooterMessage = $"Tự động kết nối DB '{candidate.Database}' chưa thành công: {ex.Message} — Hãy kiểm tra ở mục Kết nối & Cài đặt.";
                RaiseStateChanged();
            }
            return false;
        }
        finally { SetBusy(false); }
    }

    public async Task ReloadCoursesAndExplorerAsync()
    {
        if (!CanEnterScheduling) return;
        try
        {
            var settings = RequireActiveConnection();
            SetBusy(true, "Đang đồng bộ danh sách khóa học, môn học và toàn bộ lịch hệ thống…");
            var prevMaKH = SelectedCourse?.MaKH;
            AllCourses = await Database.LoadCoursesAsync(settings);
            Subjects = await Database.LoadSubjectsAsync(settings, Capabilities?.HasSubjectsProcedure == true);
            await ReloadExplorerInternalAsync(settings);

            if (!string.IsNullOrWhiteSpace(prevMaKH))
            {
                var match = AllCourses.FirstOrDefault(c => string.Equals(c.MaKH, prevMaKH, StringComparison.OrdinalIgnoreCase));
                if (match is not null) await SelectCourseInternalAsync(settings, match);
            }
            FooterMessage = $"Đã đồng bộ dữ liệu mới nhất từ SQL Server ({DateTime.Now:HH:mm:ss}).";
        }
        catch (Exception ex) { ReportError("Không thể làm mới dữ liệu", ex); }
        finally { SetBusy(false); }
    }

    public async Task<(int AddedTeachers, int AddedVehicles)> AssignResourcesToSelectedCourseAsync(
        IReadOnlyList<Teacher> teachersToAdd,
        IReadOnlyList<TrainingVehicle> vehiclesToAdd)
    {
        EnsureEditableMode("gán Giáo viên / Xe tập vào khóa học");
        if (SelectedCourse is not Course course)
            throw new InvalidOperationException("Chưa chọn khóa học.");
        if (!CanWriteCourseMemberships)
            throw new InvalidOperationException("Database chưa xác nhận đủ quyền gọi usp_KhoaHoc_GiaoVien_Insert / usp_KhoaHoc_XeTap_Insert.");

        var settings = RequireActiveConnection();
        try
        {
            SetBusy(true, $"Đang lưu gán {teachersToAdd.Count} giáo viên và {vehiclesToAdd.Count} xe tập vào khóa {course.MaKH}…");
            Log($"course membership insert started: teachers={teachersToAdd.Count}, vehicles={vehiclesToAdd.Count}");
            var result = await ScheduleRepository.WriteCourseMembershipsAsync(
                settings, course.MaKH, teachersToAdd, vehiclesToAdd, Environment.UserName);
            Log($"course membership insert success: addedTeachers={result.AddedTeachers}, addedVehicles={result.AddedVehicles}");

            await SelectCourseInternalAsync(settings, course);
            FooterMessage = $"Đã gán thêm {result.AddedTeachers} giáo viên và {result.AddedVehicles} xe tập vào khóa {course.DisplayName}.";
            return result;
        }
        finally { SetBusy(false); }
    }

    public async Task SelectCourseAsync(Course? course)
    {
        if (course is null)
        {
            SelectedCourse = null;
            CourseTeachers = [];
            CourseVehicles = [];
            Workspace.ExistingSchedules.Clear();
            TeacherWorkWorkspace.ExistingCourseWorkSchedules.Clear();
            RefreshExplorerPresentation();
            RaiseStateChanged();
            return;
        }

        if (!CanEnterScheduling) return;
        try
        {
            var settings = RequireActiveConnection();
            SetBusy(true, $"Đang tải khóa học {course.DisplayName}…");
            await SelectCourseInternalAsync(settings, course);
        }
        catch (Exception ex) { ReportError("Không tải được dữ liệu khóa học", ex); }
        finally { SetBusy(false); }
    }

    private async Task SelectCourseInternalAsync(SqlConnectionSettings settings, Course course)
    {
        SelectedCourse = course;
        var resources = await Database.LoadCourseResourcesAsync(settings, course.MaKH);
        CourseTeachers = resources.Teachers;
        CourseVehicles = resources.Vehicles;

        var (sugStart, sugEnd) = CourseDateRules.SuggestDefaultWindow(course, Settings);
        var startStr = ScheduleDateParser.Format(sugStart);
        var endStr = ScheduleDateParser.Format(sugEnd);
        WindowStartText = startStr;
        WindowEndText = endStr;
        QuickStartText = startStr;
        QuickEndText = endStr;
        if (string.IsNullOrWhiteSpace(QuickLocationText))
            QuickLocationText = Settings.DefaultLocation;

        StagedTeacherId = CourseTeachers.FirstOrDefault()?.MaGV;
        StagedVehiclePlate = CourseVehicles.FirstOrDefault()?.BienSoXe;
        StagedWorkTeacherId = CourseTeachers.FirstOrDefault()?.MaGV;

        var hasSubjCols = Capabilities?.HasKhoaHocGiaoVienSubjectColumns == true;
        var tasks = new List<Task>
        {
            Workspace.ReloadSchedulesAsync(settings, course.MaKH),
            TeacherWorkWorkspace.ReloadCourseWorkSchedulesAsync(settings, course.MaKH, hasSubjCols)
        };
        if (CanLoadCourseStudents)
        {
            tasks.Add(StudentExamWorkspace.LoadCourseStudentsAsync(settings, course));
            if (Capabilities?.HasDmDvhc == true)
                tasks.Add(StudentAdmissionWorkspace.LoadCourseContextAsync(settings, course));
        }
        await Task.WhenAll(tasks);

        if (CanLoadCourseStudents)
        {
            TuitionWorkspace.SetCourseStudents(course, StudentExamWorkspace.LoadedCourseStudents);
            StudentAdmissionWorkspace.UpdateExistingCourseStudentsSnapshot(StudentExamWorkspace.LoadedCourseStudents);
            PhotoAuditWorkspace.SetCourseStudents(course, StudentExamWorkspace.LoadedCourseStudents, TuitionWorkspace.PreviewRows);
            await RefreshPhotoAuditCompanionRecruitersAsync(course);
        }

        RefreshExplorerPresentation();
        QuickBuilderStagingChanged?.Invoke();

        FooterMessage = $"{course.DisplayName}: {CourseTeachers.Count} GV, {CourseVehicles.Count} xe, {StudentExamWorkspace.Summary.TotalCourseStudents} HV · {Workspace.ExistingSchedules.Count} lịch xe · {TeacherWorkWorkspace.ExistingCourseWorkSchedules.Count} lịch LV.";
        RaiseStateChanged();
    }

    public async Task ReloadExplorerInternalAsync(SqlConnectionSettings settings)
    {
        var includeTeacherWork = Capabilities?.HasKhoaHocGiaoVien == true;
        var includeSubjectCols = Capabilities?.HasKhoaHocGiaoVienSubjectColumns == true;
        await Workspace.LoadScheduleExplorerAsync(
            settings,
            Database,
            queryFrom: null,
            queryTo: null,
            includeTeacherWorkSchedules: includeTeacherWork,
            includeSubjectCols: includeSubjectCols);
        RefreshExplorerPresentation();
    }

    public void RefreshExplorerPresentation()
    {
        if (!Workspace.ExplorerLoaded) return;
        DateTime? checkStart = ScheduleDateParser.TryParse(WindowStartText, out var s) ? s : null;
        DateTime? checkEnd = ScheduleDateParser.TryParse(WindowEndText, out var e) ? e : null;

        Workspace.RefreshExplorerPresentation(
            SelectedCourse,
            CourseTeachers,
            CourseVehicles,
            checkStart,
            checkEnd,
            OnlySelectedCourseResources,
            SearchKeyword,
            OnlyFreeTeachers,
            OnlyFreeVehicles);
        RaiseStateChanged();
    }

    public void ApplySelectedCourseWindowToExplorer()
    {
        if (SelectedCourse is null)
        {
            MessageRequested?.Invoke("Hãy chọn một khóa học trên thanh tiêu đề trước.");
            return;
        }
        var (start, end) = CourseDateRules.SuggestDefaultWindow(SelectedCourse, Settings);
        WindowStartText = ScheduleDateParser.Format(start);
        WindowEndText = ScheduleDateParser.Format(end);
        RefreshExplorerPresentation();
    }

    public void ClearExplorerWindowFilter()
    {
        WindowStartText = string.Empty;
        WindowEndText = string.Empty;
        RefreshExplorerPresentation();
    }

    public async Task RefreshSelectedCourseStudentsEverywhereAsync()
    {
        if (SelectedCourse is not Course course || !CanLoadCourseStudents) return;
        var settings = RequireActiveConnection();
        await StudentExamWorkspace.LoadCourseStudentsAsync(settings, course);
        TuitionWorkspace.SetCourseStudents(course, StudentExamWorkspace.LoadedCourseStudents);
        PhotoAuditWorkspace.SetCourseStudents(course, StudentExamWorkspace.LoadedCourseStudents, TuitionWorkspace.PreviewRows);
        await RefreshPhotoAuditCompanionRecruitersAsync(course);
        if (Capabilities?.HasDmDvhc == true)
            await StudentAdmissionWorkspace.LoadCourseContextAsync(settings, course, StudentExamWorkspace.LoadedCourseStudents);
        RaiseStateChanged();
    }

    public void ResetDatabaseSession()
    {
        LastSuccessfulSettings = null;
        Capabilities = null;
        AllCourses = [];
        Subjects = [];
        SelectedCourse = null;
        CourseTeachers = [];
        CourseVehicles = [];
        CapabilityLines = [];
        ConnectionBanner = "Chưa kết nối";
        CompatibilityBanner = "Chưa kiểm tra tương thích";
        Workspace.ClearRows();
        Workspace.ExistingSchedules.Clear();
        Workspace.ClearExplorer();
        TeacherWorkWorkspace.ClearRows();
        TeacherWorkWorkspace.ExistingCourseWorkSchedules.Clear();
        StudentAdmissionWorkspace.ResetSession();
        StudentExamWorkspace.ResetSession();
        TuitionWorkspace.ResetSession();
        PhotoAuditWorkspace.ResetSession();
        LegacyCourseCopyWorkspace.ResetSession();
        RaiseStateChanged();
    }

    private void SaveConnectionToSettingsIfEnabled(SqlConnectionSettings conn)
    {
        if (Settings.RememberConnectionInfo)
        {
            Settings.LastServer = conn.Server.Trim();
            Settings.LastDatabase = conn.Database?.Trim() ?? string.Empty;
            Settings.UseWindowsAuthentication = conn.UseWindowsAuthentication;
            Settings.LastUserName = conn.UseWindowsAuthentication ? string.Empty : (conn.UserName?.Trim() ?? string.Empty);
            Settings.LastPasswordProtected = conn.UseWindowsAuthentication ? string.Empty : LocalSecretProtector.Protect(conn.Password);
        }
        else
        {
            Settings.LastServer = string.Empty;
            Settings.LastDatabase = string.Empty;
            Settings.LastUserName = string.Empty;
            Settings.LastPasswordProtected = string.Empty;
        }
        SettingsService.TrySave(Settings);
    }

    public static bool SameSettings(SqlConnectionSettings first, SqlConnectionSettings second) =>
        first.Server.Trim().Equals(second.Server.Trim(), StringComparison.OrdinalIgnoreCase) &&
        string.Equals(first.Database?.Trim(), second.Database?.Trim(), StringComparison.OrdinalIgnoreCase) &&
        first.UseWindowsAuthentication == second.UseWindowsAuthentication &&
        (first.UseWindowsAuthentication || (string.Equals(first.UserName, second.UserName, StringComparison.Ordinal) && string.Equals(first.Password, second.Password, StringComparison.Ordinal)));

    private static string[] BuildCapabilityLines(DatabaseCapabilities c) =>
    [
        Mark(c.HasKhoaHoc, "dbo.KhoaHoc: MaKH, TenKH, NgayKG, NgayBG"),
        Mark(c.HasGiaoVien, "dbo.GiaoVien: mã, tên hiển thị, trạng thái"),
        Mark(c.HasXeTap, "dbo.XeTap: biển số, trạng thái"),
        Mark(c.HasKhoaHocGiaoVien, "dbo.KhoaHoc_GiaoVien: membership & lịch làm việc giáo viên"),
        Mark(c.HasKhoaHocXeTap, "dbo.KhoaHoc_XeTap: membership & lịch sử dụng xe tập"),
        Mark(c.HasTeacherMembershipInsert && c.HasVehicleMembershipInsert, "Quản lý khóa học: usp_KhoaHoc_GiaoVien_Insert & usp_KhoaHoc_XeTap_Insert"),
        Mark(c.HasVerifiedMembershipInsertBehavior, "Quản lý khóa học: Xác nhận cấu trúc SP gán tài nguyên từ sys.sql_modules"),
        Mark(c.HasVehicleScheduleValidation && c.HasVehicleScheduleInsert && c.HasVehicleScheduleIdentity, "Phân lịch Xe tập: usp_CheckWarningLichLSDXeTap & LichSD_KhoaHoc_XeTap_Insert"),
        Mark(c.HasVerifiedInsertTransactionBehavior, "Phân lịch Xe tập: Xác nhận transaction của LichSD_KhoaHoc_XeTap_Insert từ sys.sql_modules"),
        Mark(c.HasTeacherScheduleValidation && c.HasTeacherWorkScheduleInsert && c.HasTeacherScheduleIdentity, "Phân lịch Giáo viên: usp_CheckWarningLichLVGiaoVien & usp_LichLV_KhoaHoc_GiaoVien_Insert"),
        Mark(c.HasVerifiedTeacherWorkTransactionBehavior, "Phân lịch Giáo viên: Xác nhận transaction của usp_LichLV_KhoaHoc_GiaoVien_Insert từ sys.sql_modules"),
        Mark(c.HasSubjectsProcedure, "Danh mục môn học: dbo.usp_DM_MonHoc_SelectAll"),
        Mark(c.CanWriteStudentAdmissions, "Nhập hồ sơ Học viên: dbo.DM_DVHC & dbo.usp_QuangLA_PM4_ThuNhanHS_ThemMoiCapNhat"),
        Mark(c.HasNguoiLX && c.HasStudentResultUpdateProc && c.HasVerifiedStudentResultTxBehavior, "Nhập điểm đào tạo: dbo.NguoiLX & dbo.usp_NguoiLX_KetQuaDaoTao_CSDT_CapNhat"),
        Mark(c.HasTeacherMembershipForeignKeys && c.HasVehicleMembershipForeignKeys, "Foreign keys vật lý (tùy chọn)"),
        .. c.Issues.Select(i => "! " + i)
    ];

    private static string Mark(bool available, string label) => $"{(available ? "✓" : "✗")} {label}";

    public void SetBusy(bool busy, string? status = null)
    {
        IsBusy = busy;
        if (!busy) ProgressPercentage = null;
        if (status is not null) FooterMessage = status;
        RaiseStateChanged();
    }

    public void ReportProgress(double? percentage, string? status = null)
    {
        ProgressPercentage = percentage is double p ? Math.Clamp(p, 0, 100) : null;
        if (status is not null) FooterMessage = status;
        RaiseStateChanged();
    }

    public void SetFooter(string message)
    {
        FooterMessage = message;
        RaiseStateChanged();
    }

    public void ReportError(string title, Exception ex)
    {
        Log($"{title}: {ex.GetType().Name}");
        ErrorOccurred?.Invoke(title, ex);
    }

    public void RequestMessage(string message) => MessageRequested?.Invoke(message);

    public void RaiseStateChanged() => StateChanged?.Invoke();

    public static void Log(string message)
    {
        try
        {
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhanLich", "logs");
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, $"app-{DateTime.Now:yyyy-MM-dd}.log"), $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

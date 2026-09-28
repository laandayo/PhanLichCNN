using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Win32;
using PhanLich.Database;
using PhanLich.Models;
using PhanLich.Services;
using PhanLich.Validation;
using PhanLich.ViewModels;

namespace PhanLich.Views;

public partial class MainWindow : Window
{
    private readonly GplxDatabaseAdapter _database = new(new DatabaseDiscoveryService());
    private readonly GplxScheduleRepository _scheduleRepository = new();
    private readonly ScheduleWorkspaceViewModel _workspace;
    private SqlConnectionSettings? _lastSuccessfulSettings;
    private DatabaseCapabilities? _capabilities;
    private bool _busy;

    public MainWindow()
    {
        InitializeComponent();
        var validation = new ScheduleValidationService(_scheduleRepository, new ScheduleConflictEngine());
        _workspace = new ScheduleWorkspaceViewModel(_scheduleRepository, validation);
        _workspace.PropertyChanged += Workspace_PropertyChanged;
        ScheduleGrid.ItemsSource = CollectionViewSource.GetDefaultView(_workspace.Rows);
        ExistingScheduleGrid.ItemsSource = _workspace.ExistingSchedules;
    }

    private void Workspace_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ScheduleWorkspaceViewModel.StatusMessage) or nameof(ScheduleWorkspaceViewModel.IsBusy))
            ScheduleStatus.Text = _workspace.StatusMessage;
        if (e.PropertyName == nameof(ScheduleWorkspaceViewModel.IsBusy)) UpdateSummary();
        if (e.PropertyName is nameof(ScheduleWorkspaceViewModel.Summary) or nameof(ScheduleWorkspaceViewModel.CanWrite))
            UpdateSummary();
        if (e.PropertyName == nameof(ScheduleWorkspaceViewModel.CanWrite)) WriteButton.IsEnabled = _workspace.CanWrite && HasWriteCapabilities && !_busy;
    }

    private bool HasWriteCapabilities => _capabilities is
    {
        HasVehicleScheduleInsert: true,
        HasTeacherScheduleValidation: true,
        HasVehicleScheduleValidation: true,
        HasTeacherScheduleIdentity: true,
        HasVehicleScheduleIdentity: true,
        HasVerifiedInsertTransactionBehavior: true
    };

    private void AuthChanged(object sender, RoutedEventArgs e)
    {
        var windows = WindowsAuthBox.IsChecked == true;
        UserBox.IsEnabled = !windows;
        PasswordBox.IsEnabled = !windows;
    }

    private SqlConnectionSettings ReadSettings() => new(ServerBox.Text, DatabaseBox.Text,
        WindowsAuthBox.IsChecked == true, UserBox.Text, PasswordBox.Password);

    private async void TestConnection_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SetBusy(true, "Đang kiểm tra kết nối…");
            var settings = ReadSettings();
            if (_lastSuccessfulSettings is not null && !SameSettings(_lastSuccessfulSettings, settings)) ClearDatabaseState();
            var result = await _database.TestConnectionAsync(settings);
            _lastSuccessfulSettings = settings;
            ConnectionStatus.Text = string.IsNullOrWhiteSpace(settings.Database)
                ? $"Server connected · SQL Server {result.Version} · Chọn database để tiếp tục."
                : $"Connected · SQL Server {result.Version} · Database: {result.Database}";
            try
            {
                DatabaseBox.ItemsSource = await _database.GetVisibleDatabasesAsync(settings);
                if (!string.IsNullOrWhiteSpace(settings.Database)) DatabaseBox.Text = result.Database;
            }
            catch (SqlException) { /* visibility of the database catalog is optional */ }
            Log("connection success");
        }
        catch (Exception ex) { ShowError("Không thể kết nối SQL Server", ex); }
        finally { SetBusy(false); }
    }

    private async void Discover_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SetBusy(true, "Đang đọc metadata và kiểm tra database…");
            var settings = ReadSettings();
            if (string.IsNullOrWhiteSpace(settings.Database))
            {
                DatabaseBox.ItemsSource = await _database.GetVisibleDatabasesAsync(settings);
                ConnectionStatus.Text = "Đã kết nối server. Chọn database trong danh sách rồi bấm Discover Database.";
                FooterStatus.Text = "Chưa chọn database để discovery.";
                return;
            }
            var report = await _database.DiscoverAsync(settings);
            if (_lastSuccessfulSettings is not null && !SameSettings(_lastSuccessfulSettings, settings)) ClearDatabaseState();
            _lastSuccessfulSettings = settings;
            _capabilities = report.Capabilities;
            ConnectionStatus.Text = $"Connected · SQL Server {report.ServerVersion} · Database: {report.DatabaseName}";
            CompatibilityStatus.Text = report.Capabilities.CanEnterScheduling ? "Compatibility: READY" : "Compatibility: INCOMPATIBLE — xem tab Compatibility";
            CapabilityList.ItemsSource = BuildCapabilityLines(report.Capabilities);
            FooterStatus.Text = report.Capabilities.CanEnterScheduling
                ? "Schema tương thích. Xác thực ban đầu chỉ đọc; ghi chỉ bật khi batch hợp lệ và các procedure cần thiết tương thích."
                : "Database chưa đủ capability để tải đầy đủ dữ liệu phân lịch.";
            Log($"discovery complete for {report.DatabaseName}");
            if (report.Capabilities.CanLoadCourses) await LoadCoursesAsync();
            UpdateSummary();
        }
        catch (Exception ex) { ShowError("Database discovery thất bại", ex); }
        finally { SetBusy(false); }
    }

    private async void LoadCourses_Click(object sender, RoutedEventArgs e)
    {
        try { await LoadCoursesAsync(); }
        catch (Exception ex) { ShowError("Không tải được danh sách khóa học", ex); }
    }

    private async Task LoadCoursesAsync()
    {
        var settings = RequireCurrentSettings();
        if (_capabilities?.CanLoadCourses != true) throw new InvalidOperationException("Cần Discover Database thành công và database phải có dbo.KhoaHoc tương thích.");
        CourseBox.ItemsSource = await _database.LoadCoursesAsync(settings);
    }

    private async void CourseBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CourseBox.SelectedItem is not Course course || _capabilities?.CanEnterScheduling != true) return;
        try
        {
            var settings = RequireCurrentSettings();
            SetBusy(true, "Đang tải giáo viên, xe và lịch hiện tại…");
            var resources = await _database.LoadCourseResourcesAsync(settings, course.MaKH);
            TeacherGrid.ItemsSource = resources.Teachers;
            VehicleGrid.ItemsSource = resources.Vehicles;
            CourseDates.Text = $"Ngày khai giảng: {course.NgayKG:dd/MM/yyyy}   ·   Ngày bế giảng: {course.NgayBG:dd/MM/yyyy}";
            await _workspace.ReloadSchedulesAsync(settings, course.MaKH);
            FooterStatus.Text = $"{course.DisplayName}: {resources.Teachers.Count} giáo viên, {resources.Vehicles.Count} xe; {_workspace.ExistingSchedules.Count} lịch hiện tại.";
        }
        catch (Exception ex) { ShowError("Không tải được dữ liệu khóa học", ex); }
        finally { SetBusy(false); }
    }

    private async void ImportExcel_Click(object sender, RoutedEventArgs e)
    {
        try { _ = RequireCurrentSettings(); }
        catch (Exception ex) { ShowMessage(ex.Message); return; }
        if (_capabilities?.CanEnterScheduling != true)
        {
            ShowMessage("Hãy kết nối và hoàn tất discovery với database tương thích trước khi nhập Excel.");
            return;
        }
        var dialog = new OpenFileDialog { Filter = "Excel Workbook (*.xlsx)|*.xlsx", CheckFileExists = true, Multiselect = false };
        if (dialog.ShowDialog(this) != true) return;
        _workspace.ClearRows();
        UpdateSummary();
        var selectedCourse = CourseBox.SelectedItem as Course;
        var fillMissing = false;
        try
        {
            // First parse detects a missing MaKH header without changing the imported values.
            var result = await _workspace.ImportAsync(dialog.FileName, selectedCourse?.MaKH, false);
            UpdateSummary();
        }
        catch (InvalidDataException ex) when (ex.Message.Contains("Thiếu cột MaKH", StringComparison.OrdinalIgnoreCase))
        {
            if (selectedCourse is null)
            {
                ShowError("Excel thiếu MaKH", new InvalidDataException("File không có cột MaKH và chưa chọn khóa học để xác nhận tự điền."));
                return;
            }
            var answer = MessageBox.Show(this,
                $"File Excel không có cột MaKH. Tự điền mã {selectedCourse.MaKH} cho tất cả dòng từ khóa học đang chọn?\n\nThao tác này sẽ được hiển thị trong trạng thái nhập.",
                "Xác nhận điền MaKH", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
            fillMissing = true;
            try { await _workspace.ImportAsync(dialog.FileName, selectedCourse.MaKH, fillMissing); UpdateSummary(); }
            catch (Exception importException) { ShowError("Không nhập được Excel", importException); }
        }
        catch (Exception ex) { ShowError("Không nhập được Excel", ex); }
        ValidateButton.IsEnabled = _workspace.Rows.Count > 0 && _capabilities?.CanEnterScheduling == true && !_busy && !_workspace.IsBusy;
        ClearButton.IsEnabled = _workspace.Rows.Count > 0;
        ScheduleStatus.Text = _workspace.StatusMessage;
    }

    private async void Validate_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var settings = RequireCurrentSettings();
            SetBusy(true, "Đang kiểm tra dữ liệu import và lịch xung đột…");
            Log($"validation started: {_workspace.Rows.Count} rows");
            await _workspace.ValidateAsync(settings);
            Log($"validation summary: valid={_workspace.Summary.Valid}, errors={_workspace.Summary.Errors}, warnings={_workspace.Summary.Warnings}");
            ScheduleGrid.Items.Refresh();
        }
        catch (Exception ex) { ShowError("Kiểm tra lịch thất bại", ex); }
        finally { SetBusy(false); UpdateSummary(); }
    }

    private async void Write_Click(object sender, RoutedEventArgs e)
    {
        if (!_workspace.CanWrite || !HasWriteCapabilities) return;
        SqlConnectionSettings settings;
        try { settings = RequireCurrentSettings(); }
        catch (Exception ex) { ShowMessage(ex.Message); return; }
        var confirm = MessageBox.Show(this,
            $"Bạn sắp ghi {_workspace.Rows.Count} lịch vào database.\nDatabase: {settings.Database}\nServer: {settings.Server}\n\nỨng dụng sẽ kiểm tra xung đột lại và ghi trong một transaction. Bạn có chắc chắn?",
            "Xác nhận ghi lịch", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (confirm != MessageBoxResult.Yes) return;
        try
        {
            SetBusy(true, "Đang kiểm tra lại database và ghi batch…");
            Log($"batch insert started: {_workspace.Rows.Count} rows");
            var count = await _workspace.WriteAsync(settings);
            Log($"batch insert success: {count} rows");
            if (CourseBox.SelectedItem is Course course) await _workspace.ReloadSchedulesAsync(settings, course.MaKH);
            ScheduleGrid.Items.Refresh();
        }
        catch (Exception ex)
        {
            if (ex is ScheduleWriteException writeError)
                Log(writeError.OutcomeUnknown ? "batch insert outcome unknown; manual database check required" : "batch insert failed; rollback confirmed");
            else Log($"batch insert error: {ex.GetType().Name}");
            ShowError("Không ghi được batch lịch", ex);
        }
        finally { SetBusy(false); UpdateSummary(); }
    }

    private void ClearRows_Click(object sender, RoutedEventArgs e)
    {
        _workspace.ClearRows();
        ScheduleGrid.Items.Refresh();
        UpdateSummary();
    }

    private void FilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || ScheduleGrid is null || FilterBox is null) return;
        if (CollectionViewSource.GetDefaultView(ScheduleGrid.ItemsSource) is not ICollectionView view) return;
        var filter = (FilterBox.SelectedItem as ComboBoxItem)?.Content?.ToString();
        view.Filter = item => item is ScheduleImportRow row && (filter switch
        {
            "VALID" => row.Status == RowValidationStatus.Valid,
            "ERROR" => row.Status == RowValidationStatus.Error,
            _ => true
        });
        view.Refresh();
    }

    private static string[] BuildCapabilityLines(DatabaseCapabilities c) =>
    [
        Mark(c.HasKhoaHoc, "dbo.KhoaHoc: MaKH, TenKH, NgayKG, NgayBG"),
        Mark(c.HasGiaoVien, "dbo.GiaoVien: mã, tên hiển thị, trạng thái"),
        Mark(c.HasXeTap, "dbo.XeTap: biển số, trạng thái"),
        Mark(c.HasKhoaHocGiaoVien, "dbo.KhoaHoc_GiaoVien: membership giáo viên"),
        Mark(c.HasKhoaHocXeTap, "dbo.KhoaHoc_XeTap: membership xe"),
        Mark(c.HasTeacherMembershipForeignKeys, "Foreign keys giáo viên-khóa học"),
        Mark(c.HasVehicleMembershipForeignKeys, "Foreign keys xe-khóa học"),
        Mark(c.HasTeacherScheduleIdentity, "Identity KhoaHoc_GiaoVien.MaLichLV (1,1)"),
        Mark(c.HasVehicleScheduleIdentity, "Identity KhoaHoc_XeTap.MaLichSD (1,1)"),
        Mark(c.HasTeacherScheduleValidation, "usp_CheckWarningLichLVGiaoVien"),
        Mark(c.HasVehicleScheduleValidation, "usp_CheckWarningLichLSDXeTap"),
        Mark(c.HasVehicleScheduleInsert, "LichSD_KhoaHoc_XeTap_Insert"),
        Mark(c.HasVerifiedInsertTransactionBehavior, "Insert procedure transaction behavior verified from sys.sql_modules"),
        .. c.Issues.Select(i => "! " + i)
    ];

    private static string Mark(bool available, string label) => $"{(available ? "✓" : "✗")} {label}";

    private SqlConnectionSettings RequireCurrentSettings()
    {
        var current = ReadSettings();
        if (_lastSuccessfulSettings is null || !SameSettings(_lastSuccessfulSettings, current))
            throw new InvalidOperationException("Thông tin kết nối đã thay đổi. Hãy Test Connection, Discover Database và kiểm tra lại dữ liệu trước khi tiếp tục.");
        return _lastSuccessfulSettings;
    }

    private static bool SameSettings(SqlConnectionSettings first, SqlConnectionSettings second) =>
        first.Server.Trim().Equals(second.Server.Trim(), StringComparison.OrdinalIgnoreCase) &&
        string.Equals(first.Database?.Trim(), second.Database?.Trim(), StringComparison.OrdinalIgnoreCase) &&
        first.UseWindowsAuthentication == second.UseWindowsAuthentication &&
        (first.UseWindowsAuthentication || (string.Equals(first.UserName, second.UserName, StringComparison.Ordinal) && string.Equals(first.Password, second.Password, StringComparison.Ordinal)));

    private void ClearDatabaseState()
    {
        _lastSuccessfulSettings = null;
        _capabilities = null;
        _workspace.ClearRows();
        _workspace.ExistingSchedules.Clear();
        CourseBox.ItemsSource = null;
        TeacherGrid.ItemsSource = null;
        VehicleGrid.ItemsSource = null;
        CourseDates.Text = "Ngày khai giảng / bế giảng: —";
        CompatibilityStatus.Text = "Chưa kiểm tra tương thích";
        CapabilityList.ItemsSource = null;
        ImportButton.IsEnabled = false;
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        ValidationSummaryText.Text = $"Total: {_workspace.Summary.Total} · Valid: {_workspace.Summary.Valid} · Error: {_workspace.Summary.Errors} · Warning: {_workspace.Summary.Warnings}";
        WriteButton.IsEnabled = _workspace.CanWrite && HasWriteCapabilities && !_busy;
        ClearButton.IsEnabled = _workspace.Rows.Count > 0 && !_busy;
        ValidateButton.IsEnabled = _workspace.Rows.Count > 0 && _capabilities?.CanEnterScheduling == true && !_busy && !_workspace.IsBusy;
        ImportButton.IsEnabled = !_busy && !_workspace.IsBusy && _capabilities?.CanEnterScheduling == true;
    }

    private void SetBusy(bool busy, string? status = null)
    {
        _busy = busy;
        if (status is not null) FooterStatus.Text = status;
        ImportButton.IsEnabled = !busy && !_workspace.IsBusy && _capabilities?.CanEnterScheduling == true;
        UpdateSummary();
    }

    private void ShowError(string title, Exception exception)
    {
        var sqlException = FindSqlException(exception);
        var detail = sqlException is not null
            ? $"SQL error {sqlException.Number}\n{sqlException.Message}\n\n{exception}"
            : exception.ToString();
        Log($"{title}: {exception.GetType().Name}");
        var dialog = new Window
        {
            Title = title, Width = 700, Height = 420, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ErrorDetailsView(GetFriendlyMessage(exception), detail)
        };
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

    private void ShowMessage(string message) => MessageBox.Show(this, message, "Phân lịch xe tập lái", MessageBoxButton.OK, MessageBoxImage.Information);

    private static SqlException? FindSqlException(Exception exception) => exception switch
    {
        SqlException sql => sql,
        AggregateException aggregate => aggregate.Flatten().InnerExceptions.Select(FindSqlException).FirstOrDefault(e => e is not null),
        _ when exception.InnerException is not null => FindSqlException(exception.InnerException),
        _ => null
    };

    private static void Log(string message)
    {
        try
        {
            var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhanLich", "logs");
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, $"app-{DateTime.Now:yyyy-MM-dd}.log"), $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
        }
        catch (IOException) { /* logging failure must not mask the operation result */ }
        catch (UnauthorizedAccessException) { /* logging failure must not mask the operation result */ }
    }
}

internal sealed class ErrorDetailsView : StackPanel
{
    public ErrorDetailsView(string message, string details)
    {
        Margin = new Thickness(16);
        Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 4, 4, 12) });
        var box = new TextBox { Text = details, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 280 };
        Children.Add(box);
        var button = new Button { Content = "Copy technical details", HorizontalAlignment = HorizontalAlignment.Right };
        button.Click += (_, _) => Clipboard.SetText(details);
        Children.Add(button);
    }
}

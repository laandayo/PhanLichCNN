using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PhanLich.Models;
using PhanLich.ViewModels;

namespace PhanLich.Views.Pages;

public partial class LegacyCourseCopyPage : UserControl
{
    private readonly AppShellController _shell;
    private LegacyCourseCopyViewModel Vm => _shell.LegacyCourseCopyWorkspace;
    private bool _syncingUi;

    public LegacyCourseCopyPage(AppShellController shell)
    {
        InitializeComponent();
        _shell = shell;
        _shell.StateChanged += RefreshView;
        Vm.PropertyChanged += (_, _) => RefreshView();

        LoadFieldsFromSettings();
        RefreshView();
    }

    private void LoadFieldsFromSettings()
    {
        _syncingUi = true;
        try
        {
            var s = _shell.Settings;
            Vm.SelectedSourceDatabase = !string.IsNullOrWhiteSpace(s.LegacyCopySourceDatabase)
                ? s.LegacyCopySourceDatabase
                : (_shell.LastSuccessfulSettings?.Database ?? string.Empty);
            Vm.SelectedTargetDatabase = string.IsNullOrWhiteSpace(s.LegacyCopyTargetDatabase)
                ? "gplx_csdt"
                : s.LegacyCopyTargetDatabase;
            Vm.SiblingDatabase = s.LegacyCopySiblingDatabase;
            Vm.TargetCsdt = string.IsNullOrWhiteSpace(s.LegacyCopyTargetCsdt)
                ? "44001"
                : s.LegacyCopyTargetCsdt;
            Vm.BackupTargetBeforeCopy = s.LegacyCopyBackupEnabled;
            Vm.BackupFolder = string.IsNullOrWhiteSpace(s.LegacyCopyBackupFolder)
                ? @"D:\GPLX_2026_back_2025CopyDoima"
                : s.LegacyCopyBackupFolder;
            Vm.TargetImageRootOverride = s.LegacyCopyTargetImageRoot;

            SourceDbBox.Text = Vm.SelectedSourceDatabase;
            TargetDbBox.Text = Vm.SelectedTargetDatabase;
            SiblingDbBox.Text = Vm.SiblingDatabase;
            TargetCsdtBox.Text = Vm.TargetCsdt;
            BackupBeforeCopyCheck.IsChecked = Vm.BackupTargetBeforeCopy;
            BackupFolderBox.Text = Vm.BackupFolder;
            TargetImageRootBox.Text = Vm.TargetImageRootOverride;
        }
        finally
        {
            _syncingUi = false;
        }
    }

    private void SyncFieldsToVm()
    {
        Vm.SelectedSourceDatabase = SourceDbBox.Text;
        Vm.SelectedTargetDatabase = TargetDbBox.Text;
        Vm.SiblingDatabase = SiblingDbBox.Text;
        Vm.TargetCsdt = TargetCsdtBox.Text;
        Vm.BackupTargetBeforeCopy = BackupBeforeCopyCheck.IsChecked == true;
        Vm.BackupFolder = BackupFolderBox.Text;
        Vm.TargetImageRootOverride = TargetImageRootBox.Text;
        Vm.HangGplxInput = HangGplxBox.Text;
    }

    public void RefreshView()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(RefreshView);
            return;
        }

        _syncingUi = true;
        try
        {
            var idle = _shell.IsIdle;
            var hasConn = _shell.LastSuccessfulSettings is not null;

            RefreshDbsBtn.IsEnabled = idle && hasConn;
            SaveConfigBtn.IsEnabled = idle;
            ReloadCoursesBtn.IsEnabled = idle && hasConn;
            CheckPreflightBtn.IsEnabled = idle && hasConn && Vm.SelectedCourse is not null;
            StartCopyBtn.IsEnabled = idle && !_shell.IsBrowseOnlyMode && hasConn && Vm.SelectedCourse is not null &&
                                     Vm.PreflightReport?.HasHardDifferentPersonConflicts != true;
            StartCopyBtn.ToolTip = _shell.IsBrowseOnlyMode
                ? "Đang ở Chế độ Dò (Chỉ xem). Nhấn giữ nút 'Chế độ Dò' 1 giây ở thanh bên trái để mở khóa copy sang DB cũ."
                : "Bắt đầu copy khóa học từ DB mới sang DB cũ.";

            SourceDbBox.ItemsSource = Vm.AvailableDatabases;
            TargetDbBox.ItemsSource = Vm.AvailableDatabases;
            SiblingDbBox.ItemsSource = Vm.AvailableDatabases;

            if (SourceCourseBox.ItemsSource != Vm.SourceCourses)
                SourceCourseBox.ItemsSource = Vm.SourceCourses;
            if (!ReferenceEquals(SourceCourseBox.SelectedItem, Vm.SelectedCourse))
                SourceCourseBox.SelectedItem = Vm.SelectedCourse;

            CopyProgressBar.Value = Vm.ProgressValue;
            CopyProgressText.Text = Vm.ProgressText;

            KpiStudentsText.Text = Vm.CopiedStudentCount.ToString();
            KpiPhotosText.Text = Vm.CopiedPhotoCount.ToString();
            KpiElapsedText.Text = Vm.ElapsedDisplay;

            Step0Text.Text = BackupBeforeCopyCheck.IsChecked == true
                ? (string.IsNullOrWhiteSpace(TargetDbBox.Text) ? "gplx_csdt" : TargetDbBox.Text.Trim())
                : "(Bỏ qua)";

            if (Vm.PreflightReport is LegacyCoursePreflightReport pf)
            {
                Step1Text.Text = pf.SourceCourse.MaKH;
                Step2Text.Text = $"{pf.Step2MaKH}\n(hạng {pf.SourceHangGplx}→{pf.ResolvedNewClassToken})";
                Step3Text.Text = pf.FinalMaKH;

                var lines = new List<string>
                {
                    $"• Khóa nguồn: {pf.SourceCourse.MaKH} ({pf.SourceCourse.StudentCount} HV, {pf.PhotoCountWithPath} ảnh .jp2) → Đích: {pf.FinalMaKH} (MaSoGTVT: {pf.TargetMaSoGtvt})",
                    $"• Thư mục ảnh đích: {pf.TargetImageRoot.TrimEnd('\\', '/')}\\{pf.FinalMaKH}"
                };

                if (pf.WasMaKhIncremented)
                    lines.Add($"• ℹ Mã '{pf.InitialStep3MaKH}' đã tồn tại ở DB đích → tự tăng thành '{pf.FinalMaKH}'.");

                if (pf.SourceCourse.HasAnySchedules)
                    lines.Add($"• ⏭ Khóa có {pf.SourceCourse.VehicleScheduleCount} lịch xe tập & {pf.SourceCourse.TeacherScheduleCount} lịch GV — sẽ tự động BỎ QUA khi copy về DB cũ.");

                if (pf.HasHardDifferentPersonConflicts)
                {
                    PreflightAlertBorder.SetResourceReference(Border.BackgroundProperty, "DangerSubtleBrush");
                    lines.Add($"• ⛔ CHẶN COPY: Phát hiện {pf.HardConflictCount} xung đột MaDK KHÁC NGƯỜI trong '{pf.TargetDatabase}':");
                    foreach (var c in pf.MaDkConflicts.Where(x => !x.IsSamePerson).Take(6))
                        lines.Add("  " + c.SummaryLine);
                }
                else
                {
                    if (pf.HasSamePersonDuplicates || pf.SameDaySiblingWarnings.Count > 0)
                        PreflightAlertBorder.SetResourceReference(Border.BackgroundProperty, "WarningSubtleBrush");
                    else
                        PreflightAlertBorder.SetResourceReference(Border.BackgroundProperty, "SuccessSubtleBrush");

                    if (pf.HasSamePersonDuplicates)
                        lines.Add($"• ⚠ Có {pf.SamePersonDuplicateCount} học viên ĐÃ TỒN TẠI (cùng người) ở DB đích — sẽ tự bỏ qua để không tạo trùng.");

                    foreach (var w in pf.SameDaySiblingWarnings)
                        lines.Add($"• ⚠ Cảnh báo trùng ngày MaDK: {w.SummaryLine}");

                    if (!pf.HasSamePersonDuplicates && pf.SameDaySiblingWarnings.Count == 0)
                        lines.Add("• ✔ Không phát hiện xung đột MaDK trên DB đích. Sẵn sàng copy an toàn!");
                }

                PreflightStatusText.Text = string.Join(Environment.NewLine, lines);
            }
            else if (Vm.SelectedCourse is LegacyCourseSourceInfo sc)
            {
                Step1Text.Text = sc.MaKH;
                Step2Text.Text = "—";
                Step3Text.Text = "—";
                PreflightAlertBorder.SetResourceReference(Border.BackgroundProperty, "SurfaceAltBrush");
                PreflightStatusText.Text = "Bấm '🔎 Kiểm tra mã & MaDK' để xem trước mã khóa đích và kiểm tra xung đột MaDK.";
            }
            else
            {
                Step1Text.Text = "—";
                Step2Text.Text = "—";
                Step3Text.Text = "—";
                PreflightAlertBorder.SetResourceReference(Border.BackgroundProperty, "SurfaceAltBrush");
                PreflightStatusText.Text = hasConn
                    ? "Bấm '🔄 Nạp DS Database' rồi '🔄 Tải lại' để chọn khóa học nguồn."
                    : "Hãy kết nối SQL Server ở mục 'Kết nối & Cài đặt' trước.";
            }
        }
        finally
        {
            _syncingUi = false;
        }
    }

    private void SaveConfig_Click(object sender, RoutedEventArgs e)
    {
        SyncFieldsToVm();
        var s = _shell.Settings;
        s.LegacyCopySourceDatabase = Vm.SelectedSourceDatabase;
        s.LegacyCopyTargetDatabase = Vm.SelectedTargetDatabase;
        s.LegacyCopySiblingDatabase = Vm.SiblingDatabase;
        s.LegacyCopyTargetCsdt = Vm.TargetCsdt;
        s.LegacyCopyBackupEnabled = Vm.BackupTargetBeforeCopy;
        s.LegacyCopyBackupFolder = Vm.BackupFolder;
        s.LegacyCopyTargetImageRoot = Vm.TargetImageRootOverride;
        _shell.SaveAndApplySettings();
        _shell.RequestMessage("Đã lưu cấu hình Copy Khóa Mới → Cũ vào settings.json.");
    }

    private async void RefreshDbs_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SyncFieldsToVm();
            var settings = _shell.RequireActiveConnection();
            _shell.SetBusy(true, "Đang lấy danh sách Database trên SQL Server…");
            await Vm.LoadDatabasesAsync(settings);

            _syncingUi = true;
            SourceDbBox.Text = Vm.SelectedSourceDatabase;
            TargetDbBox.Text = Vm.SelectedTargetDatabase;
            SiblingDbBox.Text = Vm.SiblingDatabase;
            _syncingUi = false;

            if (!string.IsNullOrWhiteSpace(Vm.SelectedSourceDatabase))
            {
                await Vm.LoadSourceCoursesAsync(settings);
                if (Vm.SelectedCourse is not null)
                {
                    HangGplxBox.Text = Vm.SelectedCourse.HangGPLX;
                    await Vm.RefreshPreflightAsync(settings);
                }
            }
            _shell.SetFooter($"Đã nạp {Vm.AvailableDatabases.Count} database và {Vm.SourceCourses.Count} khóa nguồn.");
        }
        catch (Exception ex)
        {
            _shell.ReportError("Không nạp được danh sách database / khóa nguồn", ex);
        }
        finally
        {
            _shell.SetBusy(false);
            RefreshView();
        }
    }

    private async void ReloadCourses_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SyncFieldsToVm();
            var settings = _shell.RequireActiveConnection();
            _shell.SetBusy(true, $"Đang tải danh sách khóa học từ '{Vm.SelectedSourceDatabase}'…");
            await Vm.LoadSourceCoursesAsync(settings);
            if (Vm.SelectedCourse is not null)
            {
                HangGplxBox.Text = Vm.SelectedCourse.HangGPLX;
                Vm.HangGplxInput = Vm.SelectedCourse.HangGPLX;
                await Vm.RefreshPreflightAsync(settings);
            }
            _shell.SetFooter($"Đã tải {Vm.SourceCourses.Count} khóa học từ '{Vm.SelectedSourceDatabase}'.");
        }
        catch (Exception ex)
        {
            _shell.ReportError("Không tải được danh sách khóa nguồn", ex);
        }
        finally
        {
            _shell.SetBusy(false);
            RefreshView();
        }
    }

    private async void SourceCourseBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        if (SourceCourseBox.SelectedItem is not LegacyCourseSourceInfo info) return;

        Vm.SelectedCourse = info;
        _syncingUi = true;
        HangGplxBox.Text = info.HangGPLX;
        _syncingUi = false;
        Vm.HangGplxInput = info.HangGPLX;

        if (_shell.LastSuccessfulSettings is null) return;

        try
        {
            SyncFieldsToVm();
            await Vm.RefreshPreflightAsync(_shell.LastSuccessfulSettings);
        }
        catch (Exception ex)
        {
            _shell.ReportError("Không kiểm tra trước được khóa học", ex);
        }
        finally
        {
            RefreshView();
        }
    }

    private async void HangGplxBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingUi || Vm.SelectedCourse is null || _shell.LastSuccessfulSettings is null) return;
        SyncFieldsToVm();
        try { await Vm.RefreshPreflightAsync(_shell.LastSuccessfulSettings); }
        catch { }
        RefreshView();
    }

    private async void CheckPreflight_Click(object sender, RoutedEventArgs e)
    {
        if (Vm.SelectedCourse is null) return;
        try
        {
            SyncFieldsToVm();
            var settings = _shell.RequireActiveConnection();
            _shell.SetBusy(true, "Đang kiểm tra mã khóa & xung đột MaDK trên DB đích…");
            await Vm.RefreshPreflightAsync(settings);
        }
        catch (Exception ex)
        {
            _shell.ReportError("Kiểm tra trước thất bại", ex);
        }
        finally
        {
            _shell.SetBusy(false);
            RefreshView();
        }
    }

    private void AppendLogLine(string line)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => AppendLogLine(line));
            return;
        }
        Vm.LogLines.Add(line);
        LogTextBox.Text = string.Join(Environment.NewLine, Vm.LogLines);
        LogTextBox.ScrollToEnd();
    }

    private async void StartCopy_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.IsBrowseOnlyMode)
        {
            _shell.RequestMessage("Phần mềm đang ở Chế độ Dò (Chỉ xem). Hãy nhấn giữ nút 'Chế độ Dò' 1 giây ở thanh bên trái để mở khóa chức năng Copy Khóa Mới → Cũ.");
            return;
        }
        if (Vm.SelectedCourse is null) return;

        SyncFieldsToVm();
        var pf = Vm.PreflightReport;
        if (pf?.HasHardDifferentPersonConflicts == true)
        {
            _shell.RequestMessage("Đang có xung đột MaDK KHÁC NGƯỜI trong database đích. Hãy kiểm tra và xử lý trước khi copy!");
            return;
        }

        var confirmMsg =
            $"Xác nhận Copy khóa học từ database mới sang database cũ?\n\n" +
            $"• Nguồn: {Vm.SelectedSourceDatabase} → Khóa: {Vm.SelectedCourse.MaKH} ({Vm.SelectedCourse.StudentCount} HV)\n" +
            $"• Đích: {Vm.SelectedTargetDatabase} → Mã mới dự kiến: {(pf?.FinalMaKH ?? "—")} (CSĐT: {Vm.TargetCsdt})\n" +
            $"• Sao lưu trước khi copy: {(Vm.BackupTargetBeforeCopy ? "CÓ (" + Vm.BackupFolder + ")" : "KHÔNG")}\n" +
            $"• Phân lịch xe tập / giáo viên: TỰ ĐỘNG BỎ QUA\n" +
            $"• Ảnh chân dung: tự đổi tên & copy file .jp2 theo mã MaDK đích (giữ nhất quán prefix 44012 → {Vm.TargetCsdt}).";

        if (MessageBox.Show(Window.GetWindow(this)!, confirmMsg, "Xác nhận Copy Khóa Mới → Cũ", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        try
        {
            var settings = _shell.RequireActiveConnection();
            _shell.SetBusy(true, $"Đang copy khóa {Vm.SelectedCourse.MaKH} sang '{Vm.SelectedTargetDatabase}'…");
            var result = await Vm.ExecuteCopyAsync(settings, AppendLogLine);
            _shell.SetFooter($"✔ Hoàn thành copy khóa {result.SourceMaKH} → {result.FinalMaKH} ({result.HoSoCount} HV, {result.PhotosCopied} ảnh .jp2).");
        }
        catch (Exception ex)
        {
            AppendLogLine($"- [LỖI] {ex.Message}");
            _shell.ReportError("Copy khóa học mới sang cũ thất bại", ex);
        }
        finally
        {
            _shell.SetBusy(false);
            RefreshView();
        }
    }

    private void CopyLog_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard(Vm.ExportLogsText());

    private void ClearLog_Click(object sender, RoutedEventArgs e)
    {
        Vm.ClearLogs();
        LogTextBox.Clear();
    }

    private void ExportLog_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Xuất nhật ký thực hiện Copy Khóa",
            Filter = "Text file (*.txt)|*.txt",
            FileName = $"nhat_ky_copy_{DateTime.Now:ddMMyyyy_HHmm}.txt"
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        File.WriteAllText(dlg.FileName, Vm.ExportLogsText());
        _shell.SetFooter($"Đã xuất log ra {Path.GetFileName(dlg.FileName)}.");
    }
}

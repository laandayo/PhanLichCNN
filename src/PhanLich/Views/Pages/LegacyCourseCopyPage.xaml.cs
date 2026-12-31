using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using PhanLich.Models;
using PhanLich.ViewModels;

namespace PhanLich.Views.Pages;

public partial class LegacyCourseCopyPage : UserControl
{
    private sealed record TargetCoursePickOption(string? MaKH, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly AppShellController _shell;
    private readonly DispatcherTimer _courseSearchDebounceTimer;
    private LegacyCourseCopyViewModel Vm => _shell.LegacyCourseCopyWorkspace;
    private bool _syncingUi;

    public LegacyCourseCopyPage(AppShellController shell)
    {
        InitializeComponent();
        _shell = shell;
        _shell.StateChanged += RefreshView;
        Vm.PropertyChanged += (_, _) => RefreshView();

        _courseSearchDebounceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(280)
        };
        _courseSearchDebounceTimer.Tick += async (_, _) =>
        {
            _courseSearchDebounceTimer.Stop();
            if (_shell.LastSuccessfulSettings is not null && Vm.SelectedCourse is not null && _shell.IsIdle)
            {
                try
                {
                    SyncFieldsToVm();
                    await Vm.RefreshPreflightAsync(_shell.LastSuccessfulSettings);
                }
                catch { }
                RefreshView();
            }
        };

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
            Vm.ChonInMode = LegacyCourseCodeTransformer.ParseChonInMode(s.LegacyCopyChonInMode);

            SourceDbBox.Text = Vm.SelectedSourceDatabase;
            TargetDbBox.Text = Vm.SelectedTargetDatabase;
            SiblingDbBox.Text = Vm.SiblingDatabase;
            TargetCsdtBox.Text = Vm.TargetCsdt;
            BackupBeforeCopyCheck.IsChecked = Vm.BackupTargetBeforeCopy;
            BackupFolderBox.Text = Vm.BackupFolder;
            TargetImageRootBox.Text = Vm.TargetImageRootOverride;
            SelectChonInCombo(Vm.ChonInMode);
        }
        finally
        {
            _syncingUi = false;
        }
    }

    private void SelectChonInCombo(LegacyChonInGplxMode mode)
    {
        var tag = LegacyCourseCodeTransformer.FormatChonInMode(mode);
        foreach (var item in ChonInModeBox.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            {
                ChonInModeBox.SelectedItem = item;
                return;
            }
        }
        ChonInModeBox.SelectedIndex = 0;
    }

    private LegacyChonInGplxMode ReadSelectedChonInMode()
    {
        var tag = (ChonInModeBox.SelectedItem as ComboBoxItem)?.Tag as string;
        return LegacyCourseCodeTransformer.ParseChonInMode(tag);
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
        Vm.ChonInMode = ReadSelectedChonInMode();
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
            QuickCompareBtn.IsEnabled = idle && hasConn && Vm.SelectedCourse is not null;
            RunCompareBtn.IsEnabled = idle && hasConn && Vm.SelectedCourse is not null;
            StartCopyBtn.IsEnabled = idle && !_shell.IsBrowseOnlyMode && hasConn && Vm.SelectedCourse is not null &&
                                     Vm.PreflightReport?.HasHardDifferentPersonConflicts != true;
            StartCopyBtn.ToolTip = _shell.IsBrowseOnlyMode
                ? "Đang ở Chế độ Dò (Chỉ xem). Nhấn giữ nút 'Chế độ Dò' 1 giây ở thanh bên trái để mở khóa copy sang DB cũ."
                : "Bắt đầu copy khóa học từ DB mới sang DB cũ.";

            SourceDbBox.ItemsSource = Vm.AvailableDatabases;
            TargetDbBox.ItemsSource = Vm.AvailableDatabases;
            SiblingDbBox.ItemsSource = Vm.AvailableDatabases;

            ApplySourceCourseFilter();
            ApplyTargetCourseFilter();

            CompareSourceLabel.Text = Vm.SelectedCourse is LegacyCourseSourceInfo srcInfo
                ? $"Khóa nguồn: {srcInfo.MaKH} — {srcInfo.TenKH} (Hạng {srcInfo.HangGPLX}, {srcInfo.StudentCount} HV)"
                : "Khóa nguồn: (chưa chọn)";

            RenderComparisonReport(idle);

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
                    $"• Thư mục ảnh đích: {pf.TargetImageRoot.TrimEnd('\\', '/')}\\{pf.FinalMaKH}",
                    $"• Cập nhật In CC (DB cũ): {(pf.PlannedChonInGplx is int pVal ? $"CHON_IN_GPLX = '{pVal}' ({(pVal == 3 ? "Xe máy" : "Ô tô")}) WHERE MaKhoaHoc = '{pf.FinalMaKH}'" : "Không thay đổi CHON_IN_GPLX")}"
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
                    {
                        var sibNote = string.IsNullOrWhiteSpace(Vm.SiblingDatabase)
                            ? " (chưa chọn DB song song để quét trùng ngày)"
                            : $" (đã kiểm tra DB song song '{Vm.SiblingDatabase}')";
                        lines.Add($"• ✔ Không phát hiện xung đột MaDK trên DB đích{sibNote}. Sẵn sàng copy an toàn!");
                    }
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

    private void ApplySourceCourseFilter()
    {
        var kw = SourceCourseSearchBox.Text?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrWhiteSpace(kw)
            ? Vm.SourceCourses.ToList()
            : Vm.SourceCourses.Where(c =>
                c.MaKH.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                c.TenKH.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                c.HangGPLX.Contains(kw, StringComparison.OrdinalIgnoreCase)).ToList();

        SourceCourseBox.ItemsSource = filtered;
        SourceCourseCountText.Text = string.IsNullOrWhiteSpace(kw)
            ? $"{Vm.SourceCourses.Count} khóa"
            : $"{filtered.Count}/{Vm.SourceCourses.Count} khóa";

        if (Vm.SelectedCourse is not null && filtered.Contains(Vm.SelectedCourse))
        {
            SourceCourseBox.SelectedItem = Vm.SelectedCourse;
        }
        else if (filtered.Count > 0)
        {
            SourceCourseBox.SelectedItem = filtered[0];
            Vm.SelectedCourse = filtered[0];
            HangGplxBox.Text = filtered[0].HangGPLX;
            Vm.HangGplxInput = filtered[0].HangGPLX;
        }
        else
        {
            SourceCourseBox.SelectedItem = null;
        }
    }

    private void ApplyTargetCourseFilter()
    {
        var prevMaKh = (CompareTargetCourseBox.SelectedItem as TargetCoursePickOption)?.MaKH;
        var kw = TargetCourseSearchBox.Text?.Trim() ?? string.Empty;

        var items = new List<TargetCoursePickOption>
        {
            new(null, "[Tự động dò khóa đối ứng]")
        };

        var filtered = string.IsNullOrWhiteSpace(kw)
            ? Vm.TargetCourses.ToList()
            : Vm.TargetCourses.Where(c =>
                c.MaKH.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                c.TenKH.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                c.HangGPLX.Contains(kw, StringComparison.OrdinalIgnoreCase)).ToList();

        foreach (var c in filtered)
            items.Add(new TargetCoursePickOption(c.MaKH, c.DisplayLabel));

        CompareTargetCourseBox.ItemsSource = items;
        var match = prevMaKh is not null
            ? items.FirstOrDefault(i => string.Equals(i.MaKH, prevMaKh, StringComparison.OrdinalIgnoreCase))
            : null;
        CompareTargetCourseBox.SelectedItem = match ?? items[0];
    }

    private void RenderComparisonReport(bool idle)
    {
        var report = Vm.ComparisonReport;
        if (report is null)
        {
            CompareVerdictBorder.SetResourceReference(Border.BackgroundProperty, "SurfaceAltBrush");
            CompareVerdictTitle.Text = "Chưa chạy đối soát";
            CompareVerdictDetails.Text = "Chọn khóa nguồn bên trái rồi bấm 'Dò đối soát ngay' để kiểm tra học viên, CCCD, GPLX, Giấy tờ, ảnh .jp2 và CHON_IN_GPLX giữa DB mới và DB cũ.";
            FixChonInBtn.Visibility = Visibility.Collapsed;
            CompareStudentsGrid.ItemsSource = null;
            return;
        }

        if (report.IsIdentical)
        {
            CompareVerdictBorder.SetResourceReference(Border.BackgroundProperty, "SuccessSubtleBrush");
            CompareVerdictTitle.Text = $"✔ ĐÃ KHỚP 100%: {report.SourceMaKH} ↔ {report.TargetMaKH}";
        }
        else if (!report.TargetCourseExists || report.MissingInTargetCount > 0)
        {
            CompareVerdictBorder.SetResourceReference(Border.BackgroundProperty, "DangerSubtleBrush");
            CompareVerdictTitle.Text = report.TargetCourseExists
                ? $"⚠ CÒN LỆCH / THIẾU: {report.SourceMaKH} ↔ {report.TargetMaKH}"
                : $"✖ CHƯA TÌM THẤY KHÓA ĐỐI ỨNG Ở '{report.TargetDatabase}'";
        }
        else
        {
            CompareVerdictBorder.SetResourceReference(Border.BackgroundProperty, "WarningSubtleBrush");
            CompareVerdictTitle.Text = $"⚠ CẦN KIỂM TRA: {report.SourceMaKH} ↔ {report.TargetMaKH}";
        }

        var detailLines = new List<string>
        {
            $"• Cách dò: {report.DetectionMethod} | Mới: '{report.SourceDatabase}' ({report.SourceMaKH}) ↔ Cũ: '{report.TargetDatabase}' ({report.TargetMaKH ?? "—"})",
            $"• Học viên: Mới={report.SourceStudentCount} | Cũ={report.TargetStudentCount} | Khớp={report.MatchedStudentCount} | Thiếu ở cũ={report.MissingInTargetCount} | Dư ở cũ={report.ExtraInTargetCount} | Lệch thông tin={report.FieldMismatchCount}",
            $"• Phụ lục: GPLX ({report.SourceGplxCount}/{report.TargetGplxCount}) | Giấy tờ ({report.SourceGiayToCount}/{report.TargetGiayToCount}) | Ảnh .jp2 ({report.SourcePhotoCount}/{report.TargetPhotoCount})",
            $"• CHON_IN_GPLX (kỳ vọng '{report.ExpectedChonInGplx}'): Đúng={report.TargetCorrectChonInCount} | Lệch={report.TargetWrongChonInCount}"
        };

        foreach (var hd in report.CourseHeaderDifferences)
            detailLines.Add($"• ⚠ KhoaHoc: {hd}");

        CompareVerdictDetails.Text = string.Join(Environment.NewLine, detailLines);

        if (report.TargetCourseExists && report.TargetWrongChonInCount > 0 && !string.IsNullOrWhiteSpace(report.TargetMaKH))
        {
            FixChonInBtn.Visibility = Visibility.Visible;
            FixChonInBtn.Content = _shell.IsBrowseOnlyMode
                ? "🔒 Chế độ Dò (Khóa sửa)"
                : $"⚡ Đặt CHON_IN_GPLX = '{report.ExpectedChonInGplx}'";
            FixChonInBtn.IsEnabled = idle && !_shell.IsBrowseOnlyMode;
            FixChonInBtn.ToolTip = _shell.IsBrowseOnlyMode
                ? "Đang ở Chế độ Dò (Chỉ xem). Nhấn giữ nút 'Chế độ Dò' 1 giây ở thanh bên trái để mở khóa sửa."
                : $"Chạy UPDATE NguoiLX_HoSo SET CHON_IN_GPLX = '{report.ExpectedChonInGplx}' WHERE MaKhoaHoc = '{report.TargetMaKH}'";
        }
        else
        {
            FixChonInBtn.Visibility = Visibility.Collapsed;
        }

        ApplyCompareGridFilter();
    }

    private void ApplyCompareGridFilter()
    {
        var report = Vm.ComparisonReport;
        if (report is null)
        {
            CompareStudentsGrid.ItemsSource = null;
            return;
        }

        var filterTag = (CompareFilterBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "ALL";
        var kw = CompareStudentSearchBox.Text?.Trim() ?? string.Empty;

        IEnumerable<LegacyStudentComparisonRow> q = report.StudentRows;
        q = filterTag switch
        {
            "ISSUES" => q.Where(r => r.HasAnyIssue),
            "CHON_IN" => q.Where(r => !r.HasExpectedChonIn && r.Status != LegacyStudentComparisonStatus.MissingInTarget),
            "PHOTO" => q.Where(r => r.IsMissingPhotoInTarget),
            _ => q
        };

        if (!string.IsNullOrWhiteSpace(kw))
        {
            q = q.Where(r =>
                r.HoVaTen.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                r.SoCCCD.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                r.SourceMaDK.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                r.TargetMaDK.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                r.SoHoSo.Contains(kw, StringComparison.OrdinalIgnoreCase));
        }

        CompareStudentsGrid.ItemsSource = q.ToList();
    }

    private void SourceCourseSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        _syncingUi = true;
        try { ApplySourceCourseFilter(); }
        finally { _syncingUi = false; }

        _courseSearchDebounceTimer.Stop();
        _courseSearchDebounceTimer.Start();
    }

    private void ClearSourceSearch_Click(object sender, RoutedEventArgs e) =>
        SourceCourseSearchBox.Clear();

    private void ClearSiblingDb_Click(object sender, RoutedEventArgs e)
    {
        SiblingDbBox.Text = string.Empty;
        Vm.SiblingDatabase = string.Empty;
    }

    private async void ChonInModeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        Vm.ChonInMode = ReadSelectedChonInMode();
        if (_shell.LastSuccessfulSettings is not null && Vm.SelectedCourse is not null && _shell.IsIdle)
        {
            SyncFieldsToVm();
            try { await Vm.RefreshPreflightAsync(_shell.LastSuccessfulSettings); }
            catch { }
            RefreshView();
        }
    }

    private void RightTab_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        var showCompare = TabCompareRadio.IsChecked == true;
        LogPanel.Visibility = showCompare ? Visibility.Collapsed : Visibility.Visible;
        ComparePanel.Visibility = showCompare ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TargetCourseSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        _syncingUi = true;
        try { ApplyTargetCourseFilter(); }
        finally { _syncingUi = false; }
    }

    private void CompareFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        ApplyCompareGridFilter();
    }

    private void CompareStudentSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        ApplyCompareGridFilter();
    }

    private async void QuickCompare_Click(object sender, RoutedEventArgs e)
    {
        TabCompareRadio.IsChecked = true;
        await RunCompareCoreAsync();
    }

    private async void RunCompare_Click(object sender, RoutedEventArgs e) =>
        await RunCompareCoreAsync();

    private async Task RunCompareCoreAsync()
    {
        if (Vm.SelectedCourse is null)
        {
            _shell.RequestMessage("Hãy chọn một khóa học nguồn ở mục 2 trước khi dò đối soát.");
            return;
        }

        try
        {
            SyncFieldsToVm();
            var settings = _shell.RequireActiveConnection();
            var explicitTarget = (CompareTargetCourseBox.SelectedItem as TargetCoursePickOption)?.MaKH;

            _shell.SetBusy(true, $"Đang đối soát khóa '{Vm.SelectedCourse.MaKH}' giữa '{Vm.SelectedSourceDatabase}' và '{Vm.SelectedTargetDatabase}'…");
            if (Vm.TargetCourses.Count == 0)
                await Vm.LoadTargetCoursesAsync(settings);

            await Vm.CompareSelectedCourseAsync(settings, explicitTarget);
            if (Vm.ComparisonReport is LegacyCourseComparisonReport rep)
            {
                _shell.SetFooter(rep.IsIdentical
                    ? $"✔ Đối soát hoàn tất: {rep.SourceMaKH} ↔ {rep.TargetMaKH} ĐÃ KHỚP 100%."
                    : $"⚠ Đối soát hoàn tất: phát hiện chênh lệch giữa {rep.SourceMaKH} và {rep.TargetMaKH ?? "(chưa tìm thấy)"}.");
            }
        }
        catch (Exception ex)
        {
            _shell.ReportError("Đối soát khóa học mới ↔ cũ thất bại", ex);
        }
        finally
        {
            _shell.SetBusy(false);
            RefreshView();
        }
    }

    private async void FixChonIn_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.IsBrowseOnlyMode)
        {
            _shell.RequestMessage("Phần mềm đang ở Chế độ Dò (Chỉ xem). Hãy nhấn giữ nút 'Chế độ Dò' 1 giây ở thanh bên trái để mở khóa sửa CHON_IN_GPLX.");
            return;
        }

        var rep = Vm.ComparisonReport;
        if (rep is null || !rep.TargetCourseExists || string.IsNullOrWhiteSpace(rep.TargetMaKH))
            return;

        var sqlPreview =
            $"UPDATE NguoiLX_HoSo\nSET CHON_IN_GPLX = '{rep.ExpectedChonInGplx}'\nWHERE MaKhoaHoc = '{rep.TargetMaKH}'";

        if (MessageBox.Show(
                Window.GetWindow(this)!,
                $"Xác nhận chạy lệnh cập nhật In CC trên database cũ '{rep.TargetDatabase}'?\n\n{sqlPreview}\n\n" +
                $"Số hồ sơ đang bị lệch: {rep.TargetWrongChonInCount}/{rep.TargetStudentCount}.",
                "Xác nhận cập nhật CHON_IN_GPLX",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        try
        {
            var settings = _shell.RequireActiveConnection();
            _shell.SetBusy(true, $"Đang cập nhật CHON_IN_GPLX = '{rep.ExpectedChonInGplx}' cho khóa {rep.TargetMaKH}…");
            var affected = await Vm.FixTargetChonInGplxAsync(settings, rep.TargetMaKH, rep.ExpectedChonInGplx);
            await Vm.CompareSelectedCourseAsync(settings, rep.TargetMaKH);
            _shell.SetFooter($"✔ Đã cập nhật CHON_IN_GPLX = '{rep.ExpectedChonInGplx}' cho {affected} hồ sơ thuộc khóa {rep.TargetMaKH}.");
        }
        catch (Exception ex)
        {
            _shell.ReportError("Cập nhật CHON_IN_GPLX thất bại", ex);
        }
        finally
        {
            _shell.SetBusy(false);
            RefreshView();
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
        s.LegacyCopyChonInMode = LegacyCourseCodeTransformer.FormatChonInMode(Vm.ChonInMode);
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
                await Vm.LoadTargetCoursesAsync(settings);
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
            await Vm.LoadTargetCoursesAsync(settings);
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

        var chonInLine = pf?.PlannedChonInGplx is int pChonIn
            ? $"\n• Cập nhật In CC (DB cũ): NguoiLX_HoSo.CHON_IN_GPLX = '{pChonIn}' ({(pChonIn == 3 ? "Xe máy" : "Ô tô")}) WHERE MaKhoaHoc = '{pf.FinalMaKH}'"
            : "\n• Cập nhật In CC (DB cũ): Giữ nguyên không đổi CHON_IN_GPLX";

        var confirmMsg =
            $"Xác nhận Copy khóa học từ database mới sang database cũ?\n\n" +
            $"• Nguồn: {Vm.SelectedSourceDatabase} → Khóa: {Vm.SelectedCourse.MaKH} ({Vm.SelectedCourse.StudentCount} HV)\n" +
            $"• Đích: {Vm.SelectedTargetDatabase} → Mã mới dự kiến: {(pf?.FinalMaKH ?? "—")} (CSĐT: {Vm.TargetCsdt})\n" +
            $"• Sao lưu trước khi copy: {(Vm.BackupTargetBeforeCopy ? "CÓ (" + Vm.BackupFolder + ")" : "KHÔNG")}\n" +
            $"• Phân lịch xe tập / giáo viên: TỰ ĐỘNG BỎ QUA\n" +
            $"• Ảnh chân dung: tự đổi tên & copy file .jp2 theo mã MaDK đích (giữ nhất quán prefix 44012 → {Vm.TargetCsdt})." +
            chonInLine;

        if (MessageBox.Show(Window.GetWindow(this)!, confirmMsg, "Xác nhận Copy Khóa Mới → Cũ", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        TabLogRadio.IsChecked = true;
        try
        {
            var settings = _shell.RequireActiveConnection();
            _shell.SetBusy(true, $"Đang copy khóa {Vm.SelectedCourse.MaKH} sang '{Vm.SelectedTargetDatabase}'…");
            var result = await Vm.ExecuteCopyAsync(settings, AppendLogLine);
            var chonInMsg = result.AppliedChonInGplx is int ap ? $", CHON_IN_GPLX='{ap}'" : string.Empty;
            _shell.SetFooter($"✔ Hoàn thành copy khóa {result.SourceMaKH} → {result.FinalMaKH} ({result.HoSoCount} HV, {result.PhotosCopied} ảnh .jp2{chonInMsg}).");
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

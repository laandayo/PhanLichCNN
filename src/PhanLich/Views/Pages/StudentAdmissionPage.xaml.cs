using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using PhanLich.Database;
using PhanLich.Models;
using PhanLich.ViewModels;
using PhanLich.Views.Dialogs;

namespace PhanLich.Views.Pages;

public partial class StudentAdmissionPage : UserControl
{
    private readonly AppShellController _shell;
    private StudentAdmissionWorkspaceViewModel Vm => _shell.StudentAdmissionWorkspace;
    private bool _syncingUi;

    public StudentAdmissionPage(AppShellController shell)
    {
        InitializeComponent();
        _shell = shell;
        DefaultNgayCapBox.Text = Vm.DefaultNgayCapText;

        _shell.StateChanged += RefreshView;
        Vm.PropertyChanged += (_, _) => RefreshView();
        Loaded += async (_, _) => await EnsurePageCourseReadyAsync();
        RefreshView();
    }

    private async Task EnsurePageCourseReadyAsync()
    {
        if (_shell.SelectedCourse is Course c &&
            _shell.Capabilities?.HasDmDvhc == true &&
            !string.Equals(Vm.CurrentCourse?.MaKH, c.MaKH, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var settings = _shell.RequireActiveConnection();
                await Vm.LoadCourseContextAsync(settings, c, _shell.StudentExamWorkspace.LoadedCourseStudents);
            }
            catch (Exception ex)
            {
                _shell.ReportError("Không tải được thông tin khóa học để thu nhận hồ sơ", ex);
            }
        }
        RefreshView();
    }

    private void RefreshView()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(RefreshView);
            return;
        }

        _syncingUi = true;
        try
        {
            var isIdle = _shell.IsIdle;
            var canUse = _shell.CanLoadCourseStudents;
            var canWrite = _shell.CanWriteStudentAdmissions;

            ApplyPageCourseFilter();

            if (_shell.SelectedCourse is Course selectedCourse)
            {
                ActiveCourseHint.Text = $"Khóa đang chọn: {selectedCourse.DisplayName}";
            }
            else
            {
                ActiveCourseHint.Text = "Khóa đang chọn: (Chưa chọn)";
            }

            // Populate LicenseClass & TrainingClass ComboBoxes
            HangGplxBox.ItemsSource = Vm.LicenseClasses.Select(x => x.Code).ToList();
            if (!string.Equals(HangGplxBox.Text, Vm.SelectedHangGPLX, StringComparison.Ordinal))
                HangGplxBox.Text = Vm.SelectedHangGPLX;

            HangDaoTaoBox.ItemsSource = Vm.TrainingClasses.Select(x => x.Code).ToList();
            if (!string.Equals(HangDaoTaoBox.Text, Vm.SelectedHangDaoTao, StringComparison.Ordinal))
                HangDaoTaoBox.Text = Vm.SelectedHangDaoTao;

            // Populate DefaultNoiCapBox
            DefaultNoiCapBox.ItemsSource = Vm.Provinces;
            if (Vm.Provinces.Count > 0)
            {
                var matchProv = Vm.Provinces.FirstOrDefault(p =>
                    string.Equals(p.MaDVQL, Vm.DefaultNoiCapCode, StringComparison.OrdinalIgnoreCase));
                if (matchProv is not null && !ReferenceEquals(DefaultNoiCapBox.SelectedItem, matchProv))
                    DefaultNoiCapBox.SelectedItem = matchProv;
            }

            if (!DefaultNgayCapBox.IsKeyboardFocusWithin &&
                !string.Equals(DefaultNgayCapBox.Text, Vm.DefaultNgayCapText, StringComparison.Ordinal))
            {
                DefaultNgayCapBox.Text = Vm.DefaultNgayCapText;
            }

            AutoNoiCapCheck.IsChecked = Vm.AutoNoiCapFromDvhcProvince;
            AutoGenderCccdCheck.IsChecked = Vm.AutoFixGenderFromCccd;
            UppercaseNameCheck.IsChecked = Vm.UppercaseFullNames;
            AutoReseqSoHoSoCheck.IsChecked = Vm.AutoResequenceSoHoSoOnSort;

            UpgradePlaceholderPanel.Visibility = Vm.IsUpgradeCourse ? Visibility.Visible : Visibility.Collapsed;
            if (!UpgradeHangDaCoBox.IsKeyboardFocusWithin)
                UpgradeHangDaCoBox.Text = Vm.UpgradeHangGplxDaCo;
            if (!UpgradeSoNamBox.IsKeyboardFocusWithin)
                UpgradeSoNamBox.Text = Vm.UpgradeSoNamLaiXe.ToString(CultureInfo.InvariantCulture);
            if (!UpgradeSoKmBox.IsKeyboardFocusWithin)
                UpgradeSoKmBox.Text = Vm.UpgradeSoKmLaiXe.ToString(CultureInfo.InvariantCulture);
            if (!UpgradeDvCapBox.IsKeyboardFocusWithin)
                UpgradeDvCapBox.Text = Vm.UpgradeDvCapGplx;

            if (Vm.CourseMetadata is AdmissionCourseMetadata meta)
            {
                var capText = meta.MaxStudents is int m ? $"{meta.ExistingStudentCount}/{m} HV" : $"{meta.ExistingStudentCount} HV";
                var ageText = meta.MinAge is int minA ? $"{minA} tuổi" : "18 tuổi";
                CourseMetaInfoText.Text =
                    $"Sĩ số hiện tại: {capText} · Tuổi tối thiểu: {ageText} · Số HS tiếp theo: {VietnameseCccdHelper.FormatSoHoSo(meta.NextSoHoSoInt)} · Danh mục: {Vm.DvhcCatalog.Count:N0} ĐVHC";
            }
            else if (!canUse)
            {
                CourseMetaInfoText.Text = "Chưa kết nối CSDL — mở mục 'Kết nối & Cài đặt' để kết nối SQL Server.";
            }
            else if (_shell.Capabilities?.HasDmDvhc != true)
            {
                CourseMetaInfoText.Text = "⚠ Không tìm thấy bảng dbo.DM_DVHC trên database này.";
            }

            FileBadgeText.Text = Vm.ImportFileBadge;
            SwitchSheetBtn.Visibility = Vm.CanSwitchSheet ? Visibility.Visible : Visibility.Collapsed;

            ReloadCourseBtn.IsEnabled = isIdle && canUse && _shell.SelectedCourse is not null;
            ImportExcelBtn.IsEnabled = isIdle && canUse && _shell.SelectedCourse is not null;
            SwitchSheetBtn.IsEnabled = isIdle && Vm.CanSwitchSheet;
            ClearFileBtn.IsEnabled = isIdle && (Vm.HasLoadedFile || Vm.PreviewRows.Count > 0);
            ApplyNgayCapAllBtn.IsEnabled = isIdle && Vm.PreviewRows.Count > 0;
            ReseqSoHoSoBtn.IsEnabled = isIdle && Vm.PreviewRows.Count > 0;

            var sum = Vm.Summary;
            var exAudit = Vm.ExistingAuditSummary;
            TabPreviewRadio.Content = $"📋 Xem trước Hồ sơ nháp ({sum.TotalRows})";
            TabExistingRadio.Content = exAudit.AnyIssueCount > 0
                ? $"👥 Đã có trong Khóa ({exAudit.TotalStudents} · ⚠ {exAudit.AnyIssueCount})"
                : $"👥 Đã có trong Khóa ({exAudit.TotalStudents})";

            WriteAdmissionsBtn.Content = _shell.IsBrowseOnlyMode
                ? "🔒 Đang ở Chế độ Dò (Giữ 1s để mở khóa nhập)"
                : (canWrite
                    ? $"💾 Xác nhận Nhập vào Khóa học ({sum.SelectedCount} HV)"
                    : "🔒 Chưa xác nhận SP Thu nhận Hồ sơ");
            WriteAdmissionsBtn.ToolTip = _shell.IsBrowseOnlyMode
                ? "Đang ở Chế độ Dò (Chỉ xem). Nhấn giữ nút 'Chế độ Dò' 1 giây ở thanh bên trái để mở khóa nhập hồ sơ."
                : "Nhập các hồ sơ đã chọn vào khóa học.";
            WriteAdmissionsBtn.IsEnabled = isIdle && canWrite && _shell.SelectedCourse is not null && sum.SelectedCount > 0;

            ApplyGridFilters();
        }
        finally
        {
            _syncingUi = false;
        }
    }

    private void ApplyPageCourseFilter()
    {
        var kw = PageCourseSearchBox.Text?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrWhiteSpace(kw)
            ? _shell.AllCourses
            : _shell.AllCourses.Where(c =>
                c.MaKH.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                c.TenKH.Contains(kw, StringComparison.OrdinalIgnoreCase)).ToList();

        PageCourseBox.ItemsSource = filtered;
        if (_shell.SelectedCourse is Course selected)
        {
            var match = filtered.FirstOrDefault(c => string.Equals(c.MaKH, selected.MaKH, StringComparison.OrdinalIgnoreCase));
            PageCourseBox.SelectedItem = match;
        }
    }

    private void ApplyGridFilters()
    {
        var showPreview = TabPreviewRadio.IsChecked == true;
        PreviewGrid.Visibility = showPreview ? Visibility.Visible : Visibility.Collapsed;
        ExistingStudentsGrid.Visibility = showPreview ? Visibility.Collapsed : Visibility.Visible;

        var previewToolVis = showPreview ? Visibility.Visible : Visibility.Collapsed;
        var existingToolVis = showPreview ? Visibility.Collapsed : Visibility.Visible;
        SortLabelText.Visibility = Visibility.Visible;
        SortModeBox.Visibility = previewToolVis;
        ExistingSortBox.Visibility = existingToolVis;
        ReseqSoHoSoBtn.Visibility = previewToolVis;
        FilterStatusBox.Visibility = previewToolVis;
        ExistingFilterBox.Visibility = existingToolVis;
        SelectValidBtn.Visibility = previewToolVis;
        SelectFilteredBtn.Visibility = previewToolVis;
        SelectAllIncludeErrorsBtn.Visibility = previewToolVis;
        UnselectAllBtn.Visibility = previewToolVis;

        var keyword = SearchBox.Text?.Trim() ?? string.Empty;
        var keywordNorm = DvhcMatcher.NormalizeSearchText(keyword);

        if (!showPreview)
        {
            var exAudit = Vm.ExistingAuditSummary;
            SummaryCountersText.Text =
                $"Tổng khóa: {exAudit.TotalStudents} · 🏍️ Bằng khác: {exAudit.HasOtherLicenseCount} · 📷 Thiếu ảnh: {exAudit.MissingPhotoCount} · 🪪 Sai Ngày cấp: {exAudit.BadNgayCapCount}";
            StatusBannerText.Text = exAudit.AnyIssueCount == 0
                ? $"✔ Đủ ảnh & Ngày cấp chuẩn ({exAudit.TotalStudents} HV) · Có {exAudit.HasOtherLicenseCount} hồ sơ đi kèm bằng lái xe khác."
                : $"⚠ Có {exAudit.AnyIssueCount}/{exAudit.TotalStudents} hồ sơ cần rà ({exAudit.MissingPhotoCount} thiếu ảnh, {exAudit.BadNgayCapCount} Ngày cấp = Ngày nhập) · 🏍️ Có {exAudit.HasOtherLicenseCount} hồ sơ kèm bằng lái xe khác.";

            var exTag = (ExistingFilterBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "ALL";
            IEnumerable<CourseStudentRecord> exQuery = Vm.ExistingCourseStudents;

            exQuery = exTag switch
            {
                "HAS_OTHER_GPLX" => exQuery.Where(s => s.HasOtherDrivingLicense),
                "ANY_ISSUE" => exQuery.Where(s => s.HasAdmissionProfileIssue),
                "NO_PHOTO" => exQuery.Where(s => !s.HasPortraitPhoto),
                "BAD_NGAYCAP" => exQuery.Where(s => s.IsCccdDateMissingOrSameAsImport),
                "COMPLETE" => exQuery.Where(s => !s.HasAdmissionProfileIssue),
                _ => exQuery
            };

            if (!string.IsNullOrWhiteSpace(keywordNorm))
            {
                exQuery = exQuery.Where(s =>
                    DvhcMatcher.NormalizeSearchText(s.HoVaTen).Contains(keywordNorm, StringComparison.Ordinal) ||
                    s.SoCCCD.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                    s.SoHoSo.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                    s.MaDK.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                    DvhcMatcher.NormalizeSearchText(s.GplxDaCoSummary).Contains(keywordNorm, StringComparison.Ordinal) ||
                    DvhcMatcher.NormalizeSearchText(s.DiaChiThuongTru).Contains(keywordNorm, StringComparison.Ordinal));
            }

            var exSortTag = (ExistingSortBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "DEFAULT";
            exQuery = exSortTag switch
            {
                "OTHER_GPLX_FIRST" => exQuery
                    .OrderByDescending(s => s.HasOtherDrivingLicense)
                    .ThenBy(s => s.GplxDaCoSummary, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(s => ParseSoHoSoOrMax(s.SoHoSo)),
                "ISSUES_FIRST" => exQuery
                    .OrderByDescending(s => s.HasAdmissionProfileIssue)
                    .ThenBy(s => !s.HasPortraitPhoto ? 0 : 1)
                    .ThenBy(s => ParseSoHoSoOrMax(s.SoHoSo)),
                "NAME_ASC" => exQuery
                    .OrderBy(s => s.HoVaTen, Comparer<string>.Create(VietnameseNameSorter.CompareVietnameseFullNames)),
                _ => exQuery
                    .OrderBy(s => ParseSoHoSoOrMax(s.SoHoSo))
                    .ThenBy(s => s.MaDK, StringComparer.OrdinalIgnoreCase)
            };

            ExistingStudentsGrid.ItemsSource = exQuery.ToList();
            return;
        }

        var sum = Vm.Summary;
        var forceHint = sum.ForceSelectedErrorCount > 0 ? $" (gộp {sum.ForceSelectedErrorCount} dòng đỏ)" : string.Empty;
        SummaryCountersText.Text =
            $"Tổng file: {sum.TotalRows} · Hợp lệ: {sum.ValidCount + sum.NoteCount} · Dòng đỏ: {sum.ErrorCount} · Chọn nhập: {sum.SelectedCount}{forceHint}";
        StatusBannerText.Text = Vm.StatusMessage;

        var tag = (FilterStatusBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "ALL";
        IEnumerable<StudentAdmissionPreviewRow> query = Vm.PreviewRows;

        query = tag switch
        {
            "READY_ALL" => query.Where(r => r.CanImport),
            "NOTE_ONLY" => query.Where(r => r.Status == StudentAdmissionRowStatus.ValidWithNote),
            "ERROR_ONLY" => query.Where(r => r.Status == StudentAdmissionRowStatus.InvalidError),
            "UNMATCHED_DVHC" => query.Where(r => r.MatchedDvhc is null),
            _ => query
        };

        if (!string.IsNullOrWhiteSpace(keywordNorm))
        {
            query = query.Where(r =>
                DvhcMatcher.NormalizeSearchText(r.HoVaTen).Contains(keywordNorm, StringComparison.Ordinal) ||
                r.SoCCCD.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                r.SoHoSo.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                DvhcMatcher.NormalizeSearchText(r.ExcelAddressRaw).Contains(keywordNorm, StringComparison.Ordinal) ||
                DvhcMatcher.NormalizeSearchText(r.DvhcDisplay).Contains(keywordNorm, StringComparison.Ordinal));
        }

        PreviewGrid.ItemsSource = query.ToList();
    }

    private void PageCourseSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        _syncingUi = true;
        try { ApplyPageCourseFilter(); }
        finally { _syncingUi = false; }
    }

    private async void PageCourseBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        if (PageCourseBox.SelectedItem is Course c &&
            !string.Equals(c.MaKH, _shell.SelectedCourse?.MaKH, StringComparison.OrdinalIgnoreCase))
        {
            await _shell.SelectCourseAsync(c);
        }
    }

    private async void ReloadCourse_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _shell.SetBusy(true, "Đang tải lại danh mục DM_DVHC và danh sách học viên của khóa học…");
            var settings = _shell.RequireActiveConnection();
            await Vm.EnsureCatalogLoadedAsync(settings, forceReload: true);
            await _shell.RefreshSelectedCourseStudentsEverywhereAsync();
            _shell.SetFooter($"Đã làm mới thông tin thu nhận hồ sơ khóa {_shell.SelectedCourse?.DisplayName}.");
        }
        catch (Exception ex)
        {
            _shell.ReportError("Không thể tải lại dữ liệu khóa học", ex);
        }
        finally
        {
            _shell.SetBusy(false);
        }
    }

    private void HangGplxBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        if (HangGplxBox.SelectedItem is string val && !string.IsNullOrWhiteSpace(val))
            Vm.SelectedHangGPLX = val;
    }

    private void HangDaoTaoBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        if (HangDaoTaoBox.SelectedItem is string val && !string.IsNullOrWhiteSpace(val))
            Vm.SelectedHangDaoTao = val;
    }

    private void ClassBoxes_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        Vm.SelectedHangGPLX = HangGplxBox.Text;
        Vm.SelectedHangDaoTao = HangDaoTaoBox.Text;
    }

    private void UpgradePlaceholderBoxes_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        SyncUpgradePlaceholdersFromUi();
    }

    private void SyncUpgradePlaceholdersFromUi()
    {
        Vm.UpgradeHangGplxDaCo = UpgradeHangDaCoBox.Text;
        if (int.TryParse(UpgradeSoNamBox.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var years) && years > 0)
            Vm.UpgradeSoNamLaiXe = years;
        if (int.TryParse(UpgradeSoKmBox.Text?.Trim().Replace(".", "").Replace(",", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out var km) && km >= 1000)
            Vm.UpgradeSoKmLaiXe = km;
        if (!string.IsNullOrWhiteSpace(UpgradeDvCapBox.Text))
            Vm.UpgradeDvCapGplx = UpgradeDvCapBox.Text.Trim();
    }

    private void DefaultNgayCapBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        Vm.DefaultNgayCapText = DefaultNgayCapBox.Text;
    }

    private void ApplyNgayCapAll_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        Vm.DefaultNgayCapText = DefaultNgayCapBox.Text;
        Vm.ApplyDefaultNgayCapToAllRows();
        RefreshView();
    }

    private void DefaultNoiCapBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        if (DefaultNoiCapBox.SelectedItem is ProvinceOption p)
            Vm.DefaultNoiCapCode = p.MaDVQL;
    }

    private void RuleCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        Vm.AutoNoiCapFromDvhcProvince = AutoNoiCapCheck.IsChecked == true;
        Vm.AutoFixGenderFromCccd = AutoGenderCccdCheck.IsChecked == true;
        Vm.UppercaseFullNames = UppercaseNameCheck.IsChecked == true;
        Vm.AutoResequenceSoHoSoOnSort = AutoReseqSoHoSoCheck.IsChecked == true;
        RefreshView();
    }

    private async void ImportExcel_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.SelectedCourse is null)
        {
            _shell.RequestMessage("Hãy chọn Khóa học ở Bước 1 trước khi nạp file hồ sơ.");
            return;
        }

        var dlg = new OpenFileDialog
        {
            Title = "Chọn File Excel / CSV Danh sách Hồ sơ Học viên",
            Filter = "Excel / CSV (*.xlsx;*.xlsm;*.csv)|*.xlsx;*.xlsm;*.csv|Tất cả file (*.*)|*.*"
        };

        if (dlg.ShowDialog(Window.GetWindow(this)) != true)
            return;

        await LoadFileWithOptionalSheetPickerAsync(dlg.FileName, forcePicker: false);
    }

    private async void SwitchSheet_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(Vm.ImportFilePath) || !File.Exists(Vm.ImportFilePath))
            return;

        await LoadFileWithOptionalSheetPickerAsync(Vm.ImportFilePath, forcePicker: true);
    }

    private async Task LoadFileWithOptionalSheetPickerAsync(string filePath, bool forcePicker)
    {
        try
        {
            if (_shell.SelectedCourse is Course c && Vm.DvhcCatalog.Count == 0 && _shell.Capabilities?.HasDmDvhc == true)
            {
                _shell.SetBusy(true, "Đang tải danh mục Đơn vị hành chính (DM_DVHC) từ SQL Server…");
                await Vm.LoadCourseContextAsync(_shell.RequireActiveConnection(), c, _shell.StudentExamWorkspace.LoadedCourseStudents);
            }

            var sheets = Vm.InspectFileSheets(filePath);
            IReadOnlyCollection<string>? chosenSheets = null;

            if (sheets.Count > 1 && (forcePicker || sheets.Count(s => s.IsVisible && s.IsMatchingFormat) != 1))
            {
                var picker = new SheetPickerWindow(
                    filePath,
                    sheets,
                    Vm.SelectedSheets,
                    "Các Sheet tô nền xanh là những Sheet có đúng cấu trúc Hồ sơ học viên (Họ tên, Ngày sinh, CMND/CCCD, Hộ khẩu thường trú).")
                {
                    Owner = Window.GetWindow(this)
                };
                if (picker.ShowDialog() != true)
                    return;

                chosenSheets = picker.SelectedSheetNames;
            }
            else if (sheets.Count > 1)
            {
                chosenSheets = sheets.Where(s => s.IsVisible && s.IsMatchingFormat).Select(s => s.SheetName).ToList();
            }

            Vm.LoadProfilesFile(filePath, chosenSheets);
            TabPreviewRadio.IsChecked = true;
            _shell.SetFooter($"Đã nạp {Vm.PreviewRows.Count} hồ sơ xem trước từ {Path.GetFileName(filePath)}.");
            RefreshView();
        }
        catch (Exception ex)
        {
            _shell.ReportError("Không đọc được file Excel / CSV hồ sơ học viên", ex);
        }
        finally
        {
            _shell.SetBusy(false);
        }
    }

    private void ClearFile_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        Vm.ClearImportedFile();
        RefreshView();
    }

    private void ViewTab_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        ApplyGridFilters();
    }

    private void SortModeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var tag = (SortModeBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "EXCEL";
        var mode = tag switch
        {
            "NAME_ASC" => AdmissionSortMode.VietnameseNameAsc,
            "NAME_DESC" => AdmissionSortMode.VietnameseNameDesc,
            "DOB_ASC" => AdmissionSortMode.BirthDateAsc,
            "ERR_FIRST" => AdmissionSortMode.StatusErrorsFirst,
            "PROVINCE" => AdmissionSortMode.ProvinceAndWard,
            _ => AdmissionSortMode.ExcelOriginal
        };
        Vm.ApplySort(mode);
        RefreshView();
    }

    private void ExistingSortBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        ApplyGridFilters();
    }

    private void AutoFitCols_Click(object sender, RoutedEventArgs e)
    {
        var activeGrid = TabPreviewRadio.IsChecked == true ? PreviewGrid : ExistingStudentsGrid;
        DataGridContextHelper.AutoFitColumns(activeGrid);
    }

    private void PreviewGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        if (PreviewGrid.SelectedItem is StudentAdmissionPreviewRow r)
        {
            var shsLabel = string.IsNullOrWhiteSpace(r.SoHoSo) ? "(Chưa cấp Số HS)" : $"Số HS: {r.SoHoSo}";
            StatusBannerText.Text =
                $"🔍 Đang chọn dòng #{r.Stt} [{shsLabel}] — {r.HoVaTen} ({r.NgaySinhInput}, CCCD: {r.SoCCCD}) · ĐVHC: {r.DvhcDisplay} · Chi tiết: {r.IssuesText}";
        }
    }

    private void ExistingStudentsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        if (ExistingStudentsGrid.SelectedItem is CourseStudentRecord s)
        {
            var otherLic = s.HasOtherDrivingLicense ? $" · Bằng khác: {s.GplxDaCoSummary}" : string.Empty;
            StatusBannerText.Text =
                $"🔍 Đang chọn [Số HS: {s.SoHoSo}] {s.HoVaTen} ({s.NgaySinhDisplay}, CCCD: {s.SoCCCD}){otherLic} · {s.AdmissionAuditSummary}";
        }
    }

    private static int ParseSoHoSoOrMax(string? soHoSo) =>
        int.TryParse(soHoSo, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : int.MaxValue;

    private static async Task<string?> ReadSqlServerDateTokenAsync(SqlConnectionSettings settings)
    {
        try
        {
            await using var conn = SqlConnectionFactory.Create(settings);
            await conn.OpenAsync();
            await using var cmd = new Microsoft.Data.SqlClient.SqlCommand(
                "SELECT CONVERT(varchar(8), GETDATE(), 112);",
                conn) { CommandTimeout = 10 };
            var val = await cmd.ExecuteScalarAsync();
            return val is null or DBNull ? null : Convert.ToString(val, CultureInfo.InvariantCulture)?.Trim();
        }
        catch
        {
            return null;
        }
    }

    private void ReseqSoHoSo_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        Vm.ResequenceSoHoSo(overwriteManual: true);
        Vm.ReevaluateAllRows(autoSelectValid: true);
        RefreshView();
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        ApplyGridFilters();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        ApplyGridFilters();
    }

    private void SelectValid_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        Vm.SelectAllValidRows();
        RefreshView();
    }

    private void SelectFiltered_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (PreviewGrid.ItemsSource is IEnumerable<StudentAdmissionPreviewRow> visibleRows)
        {
            foreach (var r in visibleRows)
            {
                r.SuppressCallbacks = false;
                r.IsSelectedToImport = true;
            }
        }
        RefreshView();
    }

    private void SelectAllIncludeErrors_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        Vm.SelectAllRowsIncludingErrors();
        RefreshView();
    }

    private void UnselectAll_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        Vm.ClearAllSelections();
        RefreshView();
    }

    private void PickDvhcRowBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: StudentAdmissionPreviewRow row })
            OpenDvhcPickerForRow(row);
    }

    private void OpenDvhcPickerForRow(StudentAdmissionPreviewRow row)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (Vm.DvhcCatalog.Count == 0)
        {
            _shell.RequestMessage("Chưa tải được danh mục DM_DVHC. Hãy kiểm tra kết nối SQL Server và bấm '🔄 Tải lại Khóa'.");
            return;
        }

        var dlg = new DvhcPickerWindow(row, Vm.DvhcCatalog, Vm.Provinces)
        {
            Owner = Window.GetWindow(this)
        };
        if (dlg.ShowDialog() == true && dlg.SelectedDvhc is not null)
        {
            var count = Vm.AssignManualDvhc(row, dlg.SelectedDvhc, dlg.ApplyToSameRawAddress);
            _shell.SetFooter($"Đã gán ĐVHC '{dlg.SelectedDvhc.DisplayLabel}' (Mã {dlg.SelectedDvhc.MaDvhc}) cho {count} dòng.");
            RefreshView();
        }
    }

    private async void WriteAdmissions_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (_shell.IsBrowseOnlyMode)
        {
            _shell.RequestMessage("Phần mềm đang ở Chế độ Dò (Chỉ xem). Hãy nhấn giữ nút 'Chế độ Dò' 1 giây ở thanh bên trái để mở khóa nhập hồ sơ.");
            return;
        }
        Vm.DefaultNgayCapText = DefaultNgayCapBox.Text;
        Vm.SelectedHangGPLX = HangGplxBox.Text;
        Vm.SelectedHangDaoTao = HangDaoTaoBox.Text;
        if (Vm.IsUpgradeCourse)
            SyncUpgradePlaceholdersFromUi();
        Vm.ReevaluateAllRows(autoSelectValid: false);

        var selected = Vm.PreviewRows.Where(r => r.IsSelectedToImport).ToList();
        if (selected.Count == 0 || _shell.SelectedCourse is not Course course)
        {
            _shell.RequestMessage("Chưa có dòng hồ sơ nào được tích chọn để nhập vào khóa học.");
            return;
        }

        SqlConnectionSettings settings;
        AdmissionPreWriteRefreshResult refreshInfo;
        try
        {
            settings = _shell.RequireActiveConnection();
            _shell.SetBusy(true, "Đang kiểm tra Số hồ sơ hiện tại của khóa trên SQL Server…");
            refreshInfo = await Vm.RefreshCourseMetadataBeforeWriteAsync(settings);
        }
        catch (Exception ex)
        {
            _shell.ReportError("Không thể kiểm tra Số hồ sơ hiện tại trên SQL Server", ex);
            return;
        }
        finally
        {
            _shell.SetBusy(false);
            RefreshView();
        }

        selected = Vm.PreviewRows.Where(r => r.IsSelectedToImport).ToList();
        if (selected.Count == 0)
        {
            _shell.RequestMessage(
                refreshInfo.NewlyDetectedAlreadyInCourseCount > 0
                    ? $"Tất cả {refreshInfo.NewlyDetectedAlreadyInCourseCount} học viên đã chọn đều đã tồn tại trong khóa học trên SQL Server. Không còn hồ sơ mới nào để nhập."
                    : "Chưa có dòng hồ sơ nào được tích chọn để nhập vào khóa học.");
            return;
        }

        var firstShs = selected.First().SoHoSo;
        var lastShs = selected.Last().SoHoSo;
        var refreshLines = new List<string>();
        if (refreshInfo.ReassignedSoHoSoCount > 0)
        {
            refreshLines.Add(
                $"• 🔄 Đã tự cập nhật Số hồ sơ cho {refreshInfo.ReassignedSoHoSoCount} học viên theo dữ liệu mới nhất trên SQL (tiếp theo: {VietnameseCccdHelper.FormatSoHoSo(refreshInfo.PreviousNextSoHoSo)} → {VietnameseCccdHelper.FormatSoHoSo(refreshInfo.LatestNextSoHoSo)}).");
        }
        if (refreshInfo.NewlyDetectedAlreadyInCourseCount > 0)
        {
            refreshLines.Add(
                $"• ⏭ Đã tự bỏ tích {refreshInfo.NewlyDetectedAlreadyInCourseCount} học viên vừa phát hiện đã có sẵn trong khóa.");
        }
        var refreshWarningBlock = refreshLines.Count > 0
            ? "\n" + string.Join("\n", refreshLines)
            : string.Empty;
        var forcedRedCount = selected.Count(r => !r.CanImport);
        var forcedWarningLine = forcedRedCount > 0
            ? $"\n• ⚠ LƯU Ý: Bạn đang chủ động tích gộp {forcedRedCount} hồ sơ báo đỏ (dưới tuổi / có sai sót) để nhập chung luôn!"
            : string.Empty;
        var upgradeLine = string.Empty;
        if (Vm.IsUpgradeCourse)
        {
            var placeholderRows = selected.Where(r => !r.HasExcelGplx).ToList();
            if (placeholderRows.Count > 0)
            {
                var sampleNames = string.Join(", ", placeholderRows.Take(8).Select(r => $"#{r.SoHoSo} {r.HoVaTen}"));
                if (placeholderRows.Count > 8)
                    sampleNames += $" và {placeholderRows.Count - 8} HV khác";
                upgradeLine =
                    $"\n• 🔼 Khóa Nâng hạng: {selected.Count - placeholderRows.Count} HV lấy GPLX từ Excel, {placeholderRows.Count} HV TRỐNG GPLX sẽ dùng placeholder (Hạng cũ={Vm.UpgradeHangGplxDaCo}, Số năm={Vm.UpgradeSoNamLaiXe}, Số km={Vm.UpgradeSoKmLaiXe:N0}, ĐV cấp theo CCCD, Ngày TT < Ngày cấp, Nơi cấp NN để trống):\n  → {sampleNames}";
            }
            else
            {
                upgradeLine =
                    $"\n• 🔼 Khóa Nâng hạng: Tất cả {selected.Count} HV đều đã có GPLX từ Excel (Số năm={Vm.UpgradeSoNamLaiXe}, Số km={Vm.UpgradeSoKmLaiXe:N0}, ĐV cấp theo CCCD, Ngày TT = Ngày cấp GPLX, Nơi cấp NN để trống).";
            }
        }
        var capacityLine = Vm.CourseMetadata?.MaxStudents is int max
            ? $"\n• Sĩ số sau khi nhập: {Vm.CourseMetadata.ExistingStudentCount + selected.Count}/{max} học viên"
            : $"\n• Sĩ số sau khi nhập: {(Vm.CourseMetadata?.ExistingStudentCount ?? 0) + selected.Count} học viên";

        var crossDbWarningBlock = string.Empty;
        var minDailyMaDkSequence = 0;
        try
        {
            var todayToken = await ReadSqlServerDateTokenAsync(settings)
                ?? DateTime.Today.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            var candidateDbs = new List<string>();
            if (!string.IsNullOrWhiteSpace(_shell.Settings.LegacyCopySiblingDatabase))
                candidateDbs.Add(_shell.Settings.LegacyCopySiblingDatabase);
            if (!string.IsNullOrWhiteSpace(_shell.Settings.LegacyCopyTargetDatabase))
                candidateDbs.Add(_shell.Settings.LegacyCopyTargetDatabase);

            var allServerDbs = await _shell.LegacyMigrationRepository.ListServerDatabasesAsync(settings);
            foreach (var db in allServerDbs)
            {
                if (db.Contains("OTO", StringComparison.OrdinalIgnoreCase) ||
                    db.Contains("MOTO", StringComparison.OrdinalIgnoreCase) ||
                    db.Contains("gplx_csdt", StringComparison.OrdinalIgnoreCase))
                {
                    if (!candidateDbs.Contains(db, StringComparer.OrdinalIgnoreCase))
                        candidateDbs.Add(db);
                }
            }

            var siblingHits = await _shell.LegacyMigrationRepository.CheckSameDayMaDkActivityAsync(
                settings,
                candidateDbs,
                settings.Database,
                [todayToken]);

            if (siblingHits.Count > 0)
            {
                var detailLines = string.Join("\n  ", siblingHits.Select(w => "• " + w.SummaryLine));
                var maxSiblingSeq = siblingHits.Max(h => h.MaxDailySequence);
                var nextSafeSeq = maxSiblingSeq + 1;

                var choice = MessageBox.Show(
                    Window.GetWindow(this)!,
                    $"PHÁT HIỆN DB SONG SONG ĐÃ NHẬP HỒ SƠ HÔM NAY ({todayToken})!\n\n" +
                    $"  {detailLines}\n\n" +
                    $"Vì KHÔNG thay đổi khung xương 3 database nhà nước, phần mềm hỗ trợ tự động nối số thứ tự MaDK ngay từ tầng ứng dụng (bắt đầu từ số {nextSafeSeq:D6}) để khi Copy về gplx_csdt không bao giờ bị trùng (44012-{todayToken}-{nextSafeSeq:D6} → 44001-{todayToken}-{nextSafeSeq:D6}).\n\n" +
                    $"• Bấm [Yes]: TỰ ĐỘNG nối số MaDK từ {nextSafeSeq:D6} trở đi (Khuyến nghị — an toàn tuyệt đối).\n" +
                    $"• Bấm [No]: Vẫn nhập bằng dải số mặc định của DB hiện tại (có rủi ro trùng khi Copy sang DB cũ).\n" +
                    $"• Bấm [Cancel]: Dừng lại để nhập sang ngày khác.",
                    "Cảnh báo trùng ngày MaDK giữa Ô tô & Xe máy",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Warning);

                if (choice == MessageBoxResult.Cancel)
                    return;

                if (choice == MessageBoxResult.Yes && nextSafeSeq > 1)
                {
                    minDailyMaDkSequence = nextSafeSeq;
                    crossDbWarningBlock =
                        $"\n• 🛡 Nối số MaDK tự động (không sửa schema DB): phát hiện DB khác đã đến số {maxSiblingSeq:D6} ngày {todayToken} → tự nối từ {nextSafeSeq:D6} trở đi!";
                }
                else
                {
                    crossDbWarningBlock =
                        $"\n• ⛔ CẢNH BÁO TRÙNG NGÀY MaDK VỚI DB SONG SONG:\n  {detailLines}\n  → Đã chọn giữ nguyên dải số mặc định; lưu ý kiểm tra kỹ khi Copy sang DB cũ (44001)!";
                }
            }
        }
        catch
        {
            // Non-blocking best-effort cross-DB warning check
        }

        var confirmMsg =
            $"Xác nhận thu nhận {selected.Count} hồ sơ học viên mới vào CSDL?\n\n" +
            $"• Khóa học: {course.DisplayName}\n" +
            $"• Hạng GPLX / Hệ đào tạo: {Vm.SelectedHangGPLX} / {Vm.SelectedHangDaoTao}\n" +
            $"• Dải Số hồ sơ: {firstShs} → {lastShs}" +
            refreshWarningBlock +
            crossDbWarningBlock +
            capacityLine +
            upgradeLine +
            forcedWarningLine + "\n" +
            $"• Dữ liệu được ghi trong 1 Transaction nguyên tử (nếu SQL Server từ chối bất kỳ dòng nào sẽ tự hoàn tác toàn bộ).";

        var answer = MessageBox.Show(
            Window.GetWindow(this)!,
            confirmMsg,
            "Xác nhận Thu nhận Hồ sơ Học viên",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes)
            return;

        try
        {
            _shell.SetBusy(true, $"Đang thu nhận 0/{selected.Count} hồ sơ học viên vào khóa {course.MaKH}…");
            _shell.ReportProgress(0, $"Đang thu nhận 0/{selected.Count} hồ sơ…");

            var progress = new Progress<(int Completed, int Total, string CurrentStudent)>(p =>
            {
                var pct = p.Total > 0 ? (p.Completed * 100.0) / p.Total : 100.0;
                _shell.ReportProgress(pct, $"Đang lưu hồ sơ {p.Completed}/{p.Total}: {p.CurrentStudent}…");
            });

            var inserted = await Vm.WriteSelectedToDatabaseAsync(settings, progress, minDailyMaDkSequence);

            var companionNote = string.Empty;
            if (_shell.ActiveCompanionSettings is not null)
            {
                var recruiterEntries = selected
                    .Where(r => !string.IsNullOrWhiteSpace(r.CanBoTuyenSinh))
                    .Select(r => new RecruiterCompanionEntry(
                        course.MaKH,
                        r.SoCCCD,
                        r.HoVaTen,
                        r.NgaySinh?.Year,
                        r.CanBoTuyenSinh,
                        "NhapHoSo"))
                    .ToList();
                if (recruiterEntries.Count > 0)
                {
                    try
                    {
                        var savedCbts = await _shell.SyncRecruitersToCompanionDbAsync(course.MaKH, recruiterEntries);
                        companionNote = $"\n• Đã đồng bộ {savedCbts} dòng Cán bộ tuyển sinh sang CSDL phụ ({_shell.ActiveCompanionSettings.Database}).";
                    }
                    catch (Exception ex)
                    {
                        companionNote = $"\n• Lưu ý: Không đồng bộ được CBTS sang CSDL phụ ({ex.Message}). Hồ sơ chính vẫn đã lưu thành công.";
                    }
                }
            }

            await _shell.RefreshSelectedCourseStudentsEverywhereAsync();

            _shell.SetFooter($"✔ Đã thu nhận thành công {inserted} hồ sơ học viên vào khóa {course.DisplayName}!");
            MessageBox.Show(
                Window.GetWindow(this)!,
                $"Đã thu nhận thành công {inserted} hồ sơ học viên vào khóa {course.DisplayName}!{companionNote}\n\nBạn có thể chuyển sang tab '👥 Đã có trong Khóa' để kiểm tra ngay danh sách học viên vừa thêm.",
                "Thu nhận Hồ sơ thành công",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            _shell.ReportError("Thu nhận hồ sơ học viên thất bại", ex);
        }
        finally
        {
            _shell.SetBusy(false);
            RefreshView();
        }
    }

    private void Grid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e) =>
        DataGridContextHelper.SelectRowUnderMouse(sender, e);

    private void CtxToggleForceSelect_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (PreviewGrid.SelectedItem is StudentAdmissionPreviewRow row)
        {
            row.SuppressCallbacks = false;
            row.IsSelectedToImport = !row.IsSelectedToImport;
            RefreshView();
        }
    }

    private void CtxPickDvhc_Click(object sender, RoutedEventArgs e)
    {
        if (PreviewGrid.SelectedItem is StudentAdmissionPreviewRow row)
            OpenDvhcPickerForRow(row);
    }

    private void CtxToggleGender_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (PreviewGrid.SelectedItem is StudentAdmissionPreviewRow row)
        {
            row.GioiTinhDisplay = string.Equals(row.GioiTinhDisplay, "Nữ", StringComparison.OrdinalIgnoreCase) ? "Nam" : "Nữ";
            RefreshView();
        }
    }

    private void CtxCopyCccd_Click(object sender, RoutedEventArgs e)
    {
        if (PreviewGrid.SelectedItem is StudentAdmissionPreviewRow row)
            DataGridContextHelper.CopyToClipboard(row.SoCCCD);
    }

    private void CtxCopyName_Click(object sender, RoutedEventArgs e)
    {
        if (PreviewGrid.SelectedItem is StudentAdmissionPreviewRow row)
            DataGridContextHelper.CopyToClipboard(row.HoVaTen);
    }

    private void CtxCopyIssue_Click(object sender, RoutedEventArgs e)
    {
        if (PreviewGrid.SelectedItem is StudentAdmissionPreviewRow row)
            DataGridContextHelper.CopyToClipboard(row.IssuesText);
    }

    private void CtxRemoveRow_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (PreviewGrid.SelectedItem is StudentAdmissionPreviewRow row)
        {
            Vm.RemoveRow(row);
            RefreshView();
        }
    }

    private void CtxCopyExistingSoHoSo_Click(object sender, RoutedEventArgs e)
    {
        if (ExistingStudentsGrid.SelectedItem is CourseStudentRecord s)
            DataGridContextHelper.CopyToClipboard(s.SoHoSo);
    }

    private void CtxCopyExistingMaDk_Click(object sender, RoutedEventArgs e)
    {
        if (ExistingStudentsGrid.SelectedItem is CourseStudentRecord s)
            DataGridContextHelper.CopyToClipboard(s.MaDK);
    }

    private void CtxCopyExistingCccd_Click(object sender, RoutedEventArgs e)
    {
        if (ExistingStudentsGrid.SelectedItem is CourseStudentRecord s)
            DataGridContextHelper.CopyToClipboard(s.SoCCCD);
    }

    private void CtxCopyExistingName_Click(object sender, RoutedEventArgs e)
    {
        if (ExistingStudentsGrid.SelectedItem is CourseStudentRecord s)
            DataGridContextHelper.CopyToClipboard(s.HoVaTen);
    }

    private void CtxCopyExistingOtherGplx_Click(object sender, RoutedEventArgs e)
    {
        if (ExistingStudentsGrid.SelectedItem is CourseStudentRecord s)
            DataGridContextHelper.CopyToClipboard(s.GplxDaCoSummary);
    }

    private void CtxCopyExistingPhotoPath_Click(object sender, RoutedEventArgs e)
    {
        if (ExistingStudentsGrid.SelectedItem is CourseStudentRecord s)
            DataGridContextHelper.CopyToClipboard(s.DuongDanAnh);
    }
}

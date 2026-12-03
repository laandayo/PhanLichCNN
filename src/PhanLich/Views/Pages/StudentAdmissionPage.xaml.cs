using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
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
            TabPreviewRadio.Content = $"📋 Xem trước Hồ sơ nháp ({sum.TotalRows})";
            TabExistingRadio.Content = $"👥 Đã có trong Khóa ({Vm.ExistingCourseStudents.Count})";

            SummaryCountersText.Text =
                $"Tổng file: {sum.TotalRows} · Hợp lệ: {sum.ValidCount + sum.NoteCount} · Lỗi: {sum.ErrorCount} · Chọn nhập: {sum.SelectedCount}";
            StatusBannerText.Text = Vm.StatusMessage;

            WriteAdmissionsBtn.Content = canWrite
                ? $"💾 Xác nhận Nhập vào Khóa học ({sum.SelectedCount} HV)"
                : "🔒 Chưa xác nhận SP Thu nhận Hồ sơ";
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

        var keyword = SearchBox.Text?.Trim() ?? string.Empty;
        var keywordNorm = DvhcMatcher.NormalizeSearchText(keyword);

        if (!showPreview)
        {
            IEnumerable<CourseStudentRecord> exQuery = Vm.ExistingCourseStudents;
            if (!string.IsNullOrWhiteSpace(keywordNorm))
            {
                exQuery = exQuery.Where(s =>
                    DvhcMatcher.NormalizeSearchText(s.HoVaTen).Contains(keywordNorm, StringComparison.Ordinal) ||
                    s.SoCCCD.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                    s.MaDK.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                    DvhcMatcher.NormalizeSearchText(s.DiaChiThuongTru).Contains(keywordNorm, StringComparison.Ordinal));
            }
            ExistingStudentsGrid.ItemsSource = exQuery.ToList();
            return;
        }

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
                r.IsSelectedToImport = r.CanImport;
        }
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
        Vm.DefaultNgayCapText = DefaultNgayCapBox.Text;
        Vm.SelectedHangGPLX = HangGplxBox.Text;
        Vm.SelectedHangDaoTao = HangDaoTaoBox.Text;
        Vm.ReevaluateAllRows(autoSelectValid: false);

        var selected = Vm.PreviewRows.Where(r => r.IsSelectedToImport && r.CanImport).ToList();
        if (selected.Count == 0 || _shell.SelectedCourse is not Course course)
        {
            _shell.RequestMessage("Chưa có dòng hồ sơ hợp lệ nào được tích chọn để nhập vào khóa học.");
            return;
        }

        var firstShs = selected.First().SoHoSo;
        var lastShs = selected.Last().SoHoSo;
        var capacityLine = Vm.CourseMetadata?.MaxStudents is int max
            ? $"\n• Sĩ số sau khi nhập: {Vm.CourseMetadata.ExistingStudentCount + selected.Count}/{max} học viên"
            : $"\n• Sĩ số sau khi nhập: {(Vm.CourseMetadata?.ExistingStudentCount ?? 0) + selected.Count} học viên";

        var confirmMsg =
            $"Xác nhận thu nhận {selected.Count} hồ sơ học viên mới vào CSDL?\n\n" +
            $"• Khóa học: {course.DisplayName}\n" +
            $"• Hạng GPLX / Hệ đào tạo: {Vm.SelectedHangGPLX} / {Vm.SelectedHangDaoTao}\n" +
            $"• Dải Số hồ sơ: {firstShs} → {lastShs}" +
            capacityLine + "\n" +
            $"• Dữ liệu được ghi trong 1 Transaction nguyên tử (nếu có bất kỳ lỗi nào sẽ tự hoàn tác toàn bộ).";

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
            var settings = _shell.RequireActiveConnection();
            _shell.SetBusy(true, $"Đang thu nhận 0/{selected.Count} hồ sơ học viên vào khóa {course.MaKH}…");
            _shell.ReportProgress(0, $"Đang thu nhận 0/{selected.Count} hồ sơ…");

            var progress = new Progress<(int Completed, int Total, string CurrentStudent)>(p =>
            {
                var pct = p.Total > 0 ? (p.Completed * 100.0) / p.Total : 100.0;
                _shell.ReportProgress(pct, $"Đang lưu hồ sơ {p.Completed}/{p.Total}: {p.CurrentStudent}…");
            });

            var inserted = await Vm.WriteSelectedToDatabaseAsync(settings, progress);
            await _shell.RefreshSelectedCourseStudentsEverywhereAsync();

            _shell.SetFooter($"✔ Đã thu nhận thành công {inserted} hồ sơ học viên vào khóa {course.DisplayName}!");
            MessageBox.Show(
                Window.GetWindow(this)!,
                $"Đã thu nhận thành công {inserted} hồ sơ học viên vào khóa {course.DisplayName}!\n\nBạn có thể chuyển sang tab '👥 Đã có trong Khóa' để kiểm tra ngay danh sách học viên vừa thêm.",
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

    private void CtxRemoveRow_Click(object sender, RoutedEventArgs e)
    {
        PreviewGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (PreviewGrid.SelectedItem is StudentAdmissionPreviewRow row)
        {
            Vm.RemoveRow(row);
            RefreshView();
        }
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
}

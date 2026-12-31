using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using PhanLich.Models;
using PhanLich.ViewModels;
using PhanLich.Views.Dialogs;

namespace PhanLich.Views.Pages;

public partial class PhotoAuditPage : UserControl
{
    private const string AllRecruitersLabel = "Tất cả CBTS";
    private readonly AppShellController _shell;
    private PhotoAuditViewModel Vm => _shell.PhotoAuditWorkspace;
    private bool _syncingUi;

    public PhotoAuditPage(AppShellController shell)
    {
        InitializeComponent();
        _shell = shell;
        _shell.StateChanged += RefreshView;
        Vm.PropertyChanged += (_, _) => RefreshView();
        RefreshView();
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
            var isIdle = _shell.IsIdle;
            var hasCourse = _shell.SelectedCourse is not null;
            var canLoad = _shell.CanLoadCourseStudents;

            if (_shell.SelectedCourse is Course c)
            {
                CourseBannerTitle.Text = $"Dò ảnh hồ sơ — {c.DisplayName}";
                CourseBannerSub.Text = "Đối chiếu theo Mã học viên (MaDK) để tìm hồ sơ còn thiếu đường dẫn ảnh và hiển thị Cán bộ tuyển sinh.";
            }
            else
            {
                CourseBannerTitle.Text = "Dò ảnh hồ sơ theo Mã học viên";
                CourseBannerSub.Text = "Hãy kết nối SQL Server và chọn khóa học trên thanh tiêu đề để bắt đầu dò ảnh.";
            }

            RecruiterFileBadgeText.Text = Vm.RecruiterFileBadge;
            ClearRecruiterBtn.Visibility = Vm.HasRecruiterFile ? Visibility.Visible : Visibility.Collapsed;

            ReloadCourseBtn.IsEnabled = isIdle && hasCourse && canLoad;
            ImportRecruiterBtn.IsEnabled = isIdle && hasCourse && !_shell.IsBrowseOnlyMode;
            ImportRecruiterBtn.ToolTip = _shell.IsBrowseOnlyMode
                ? "Đang ở Chế độ Dò (Chỉ xem). Nhấn giữ nút 'Chế độ Dò' 1 giây ở thanh bên trái để mở khóa import/lưu CBTS."
                : "Import cột Cán bộ tuyển sinh từ Excel / CSV.";
            ClearRecruiterBtn.IsEnabled = isIdle && Vm.HasRecruiterFile && !_shell.IsBrowseOnlyMode;
            VerifyDiskBtn.IsEnabled = isIdle && Vm.Rows.Any(r => !string.IsNullOrWhiteSpace(r.DuongDanAnh));
            ExportExcelBtn.IsEnabled = isIdle && Vm.Rows.Count > 0;

            RefreshRecruiterDropdown();
            ApplyFilters();
        }
        finally
        {
            _syncingUi = false;
        }
    }

    private void RefreshRecruiterDropdown()
    {
        var prev = RecruiterFilterBox.SelectedItem as string;
        var items = new List<string> { AllRecruitersLabel };
        items.AddRange(Vm.AvailableRecruiters);

        RecruiterFilterBox.ItemsSource = items;
        if (!string.IsNullOrWhiteSpace(prev) && items.Contains(prev))
            RecruiterFilterBox.SelectedItem = prev;
        else
            RecruiterFilterBox.SelectedIndex = 0;
    }

    private List<PhotoAuditRow> GetFilteredRows()
    {
        var statusTag = (FilterStatusBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "ALL";
        var recruiter = RecruiterFilterBox.SelectedItem as string;
        var kw = SearchBox.Text?.Trim() ?? string.Empty;
        var kwNorm = DvhcMatcher.NormalizeSearchText(kw);

        IEnumerable<PhotoAuditRow> query = Vm.Rows;

        query = statusTag switch
        {
            "MISSING" => query.Where(r => r.Status == PhotoAuditStatus.MissingPhotoPath),
            "ANY_ISSUE" => query.Where(r => r.Status != PhotoAuditStatus.HasValidPhoto),
            "OK" => query.Where(r => r.Status == PhotoAuditStatus.HasValidPhoto),
            _ => query
        };

        if (!string.IsNullOrWhiteSpace(recruiter) && recruiter != AllRecruitersLabel)
        {
            query = recruiter == PhotoAuditViewModel.EmptyRecruiterFilterToken
                ? query.Where(r => string.IsNullOrWhiteSpace(r.CanBoTuyenSinh))
                : query.Where(r => string.Equals(r.CanBoTuyenSinh, recruiter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(kwNorm))
        {
            query = query.Where(r =>
                r.MaDK.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                r.SoHoSo.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                r.SoCCCD.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                DvhcMatcher.NormalizeSearchText(r.HoVaTen).Contains(kwNorm, StringComparison.Ordinal) ||
                DvhcMatcher.NormalizeSearchText(r.CanBoTuyenSinh).Contains(kwNorm, StringComparison.Ordinal) ||
                r.DuongDanAnh.Contains(kw, StringComparison.OrdinalIgnoreCase));
        }

        return query.ToList();
    }

    private void ApplyFilters()
    {
        var filtered = GetFilteredRows();
        PhotoAuditGrid.ItemsSource = filtered;

        var s = Vm.Summary;
        var diskPart = s.DiskMissingCount > 0 ? $" · Mất file UNC: {s.DiskMissingCount}" : string.Empty;
        SummaryCountersText.Text =
            $"Tổng: {s.TotalStudents} · Hiển thị: {filtered.Count} · Đủ ảnh: {s.HasPhotoCount} · Thiếu ảnh: {s.MissingPhotoCount} · Lệch Mã HV: {s.MismatchCount}{diskPart}";
        StatusBannerText.Text = Vm.StatusMessage;
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        ApplyFilters();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        ApplyFilters();
    }

    private void AutoFitCols_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.AutoFitColumns(PhotoAuditGrid);

    private void PhotoAuditGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _syncingUi) return;
        if (PhotoAuditGrid.SelectedItem is PhotoAuditRow row)
        {
            StatusBannerText.Text =
                $"🔍 [{row.MaDK}] {row.HoVaTen} · CBTS: {row.CanBoTuyenSinhDisplay} · {row.DetailNote}";
        }
    }

    private async void ReloadCourse_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.SelectedCourse is not Course c) return;
        try
        {
            _shell.SetBusy(true, $"Đang tải lại danh sách và đường dẫn ảnh khóa {c.DisplayName}…");
            await _shell.RefreshSelectedCourseStudentsEverywhereAsync();
            _shell.SetFooter($"Đã dò lại đường dẫn ảnh cho khóa {c.DisplayName}.");
        }
        catch (Exception ex)
        {
            _shell.ReportError("Không tải lại được danh sách dò ảnh", ex);
        }
        finally
        {
            _shell.SetBusy(false);
        }
    }

    private async void ImportRecruiter_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.IsBrowseOnlyMode)
        {
            _shell.RequestMessage("Phần mềm đang ở Chế độ Dò (Chỉ xem). Hãy nhấn giữ nút 'Chế độ Dò' 1 giây ở thanh bên trái để mở khóa import & lưu CBTS.");
            return;
        }
        var dlg = new OpenFileDialog
        {
            Title = "Chọn File Excel / CSV có cột Cán bộ tuyển sinh",
            Filter = "Excel / CSV (*.xlsx;*.xlsm;*.csv)|*.xlsx;*.xlsm;*.csv|Tất cả file (*.*)|*.*"
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;

        try
        {
            var sheets = Vm.InspectRecruiterFileSheets(dlg.FileName);
            IReadOnlyCollection<string>? chosenSheets = null;
            if (sheets.Count > 1 && sheets.Count(s => s.IsVisible && s.IsMatchingFormat) != 1)
            {
                var picker = new SheetPickerWindow(
                    dlg.FileName,
                    sheets,
                    Vm.SelectedRecruiterSheets,
                    "Chọn Sheet có cột Họ tên / CCCD và cột Cán bộ tuyển sinh (CBTS).")
                {
                    Owner = Window.GetWindow(this)
                };
                if (picker.ShowDialog() != true) return;
                chosenSheets = picker.SelectedSheetNames;
            }

            _shell.SetBusy(true, "Đang đọc cột Cán bộ tuyển sinh từ file Excel…");
            await Vm.ImportRecruiterExcelAsync(dlg.FileName, sheets, chosenSheets);

            if (_shell.ActiveCompanionSettings is not null && _shell.SelectedCourse is Course c)
            {
                var entries = Vm.BuildCompanionEntriesFromLastImportedRecruiterFile(c.MaKH);
                if (entries.Count > 0)
                {
                    _shell.SetBusy(true, $"Đang lưu {entries.Count} dòng Cán bộ tuyển sinh vào CSDL phụ…");
                    var saved = await _shell.SyncRecruitersToCompanionDbAsync(c.MaKH, entries);
                    _shell.SetFooter($"✔ Đã nạp & lưu {saved} dòng CBTS vào CSDL phụ ({_shell.ActiveCompanionSettings.Database}) cho khóa {c.DisplayName}.");
                    MessageBox.Show(
                        Window.GetWindow(this)!,
                        $"Đã đọc cột 'Cán bộ tuyển sinh' từ {Path.GetFileName(dlg.FileName)} và lưu {saved} dòng vào CSDL phụ ({_shell.ActiveCompanionSettings.Database}) cho khóa {c.DisplayName}.",
                        "Import Cán bộ tuyển sinh thành công",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
                else
                {
                    _shell.SetFooter($"Đã đọc {Path.GetFileName(dlg.FileName)} nhưng không thấy dòng nào có dữ liệu ở cột 'Cán bộ tuyển sinh'.");
                }
            }
            else
            {
                _shell.SetFooter($"Đã ghép CBTS từ {Path.GetFileName(dlg.FileName)} (đã lưu bộ nhớ cục bộ; hãy bật CSDL phụ trong Settings để lưu dùng chung SQL Server).");
            }
        }
        catch (Exception ex)
        {
            _shell.ReportError("Không nạp được file Excel Cán bộ tuyển sinh", ex);
        }
        finally
        {
            _shell.SetBusy(false);
        }
    }

    private void ClearRecruiter_Click(object sender, RoutedEventArgs e)
    {
        if (_shell.IsBrowseOnlyMode)
        {
            _shell.RequestMessage("Phần mềm đang ở Chế độ Dò (Chỉ xem).");
            return;
        }
        Vm.ClearRecruiterExcel();
        RefreshView();
    }

    private async void VerifyDisk_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var progress = new Progress<(int Completed, int Total)>(p =>
            {
                var pct = p.Total > 0 ? (p.Completed * 100.0) / p.Total : 100.0;
                _shell.ReportProgress(pct, $"Đang kiểm tra file ảnh UNC {p.Completed}/{p.Total}…");
            });

            _shell.SetBusy(true, "Đang kiểm tra tồn tại file ảnh trên đường dẫn máy chủ…");
            await Vm.VerifyUncFilesOnDiskAsync(progress);
            _shell.SetFooter(Vm.StatusMessage);
        }
        catch (Exception ex)
        {
            _shell.ReportError("Không kiểm tra được file ảnh trên máy chủ", ex);
        }
        finally
        {
            _shell.SetBusy(false);
            RefreshView();
        }
    }

    private async void ExportExcel_Click(object sender, RoutedEventArgs e)
    {
        var exportRows = GetFilteredRows();
        if (exportRows.Count == 0)
        {
            _shell.RequestMessage("Không có dòng dữ liệu nào để xuất Excel.");
            return;
        }

        var dlg = new SaveFileDialog
        {
            Title = "Xuất báo cáo Dò ảnh hồ sơ",
            Filter = "Excel Workbook (*.xlsx)|*.xlsx",
            DefaultExt = ".xlsx",
            FileName = $"DoAnh_{_shell.SelectedCourse?.MaKH ?? "Khoa"}_{DateTime.Now:yyyyMMdd_HHmm}.xlsx"
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;

        try
        {
            _shell.SetBusy(true, "Đang xuất báo cáo Dò ảnh ra Excel…");
            await Vm.ExportAuditWorkbookAsync(dlg.FileName, exportRows);
            _shell.SetFooter($"Đã xuất báo cáo dò ảnh tại: {dlg.FileName}");
        }
        catch (Exception ex)
        {
            _shell.ReportError("Không xuất được báo cáo Excel", ex);
        }
        finally
        {
            _shell.SetBusy(false);
        }
    }

    private void Grid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e) =>
        DataGridContextHelper.SelectRowUnderMouse(sender, e);

    private void CtxCopyMaDk_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard((PhotoAuditGrid.SelectedItem as PhotoAuditRow)?.MaDK);

    private void CtxCopyName_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard((PhotoAuditGrid.SelectedItem as PhotoAuditRow)?.HoVaTen);

    private void CtxCopyRecruiter_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard((PhotoAuditGrid.SelectedItem as PhotoAuditRow)?.CanBoTuyenSinh);

    private void CtxCopyPhotoPath_Click(object sender, RoutedEventArgs e) =>
        DataGridContextHelper.CopyToClipboard((PhotoAuditGrid.SelectedItem as PhotoAuditRow)?.DuongDanAnh);
}

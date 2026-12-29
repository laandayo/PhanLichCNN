using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;

namespace PhanLich.Models;

public enum PhotoAuditStatus
{
    MissingPhotoPath,
    PathMaDkMismatch,
    FileMissingOnDisk,
    HasValidPhoto
}

public sealed record PhotoAuditSummary(
    int TotalStudents,
    int HasPhotoCount,
    int MissingPhotoCount,
    int MismatchCount,
    int DiskMissingCount);

public sealed record RecruiterCompanionEntry(
    string MaKH,
    string SoCCCD,
    string HoVaTen,
    int? NamSinh,
    string CanBoTuyenSinh,
    string NguonNhap = "Excel");

public static class PhotoAuditHelper
{
    public static string ExtractFileName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        var trimmed = path.Trim();
        var lastSep = Math.Max(trimmed.LastIndexOf('\\'), trimmed.LastIndexOf('/'));
        return lastSep >= 0 && lastSep < trimmed.Length - 1
            ? trimmed[(lastSep + 1)..]
            : trimmed;
    }

    public static bool PathMatchesMaDk(string? duongDanAnh, string? maDk)
    {
        if (string.IsNullOrWhiteSpace(duongDanAnh) || string.IsNullOrWhiteSpace(maDk))
            return false;

        var fileName = ExtractFileName(duongDanAnh);
        var withoutExt = Path.GetFileNameWithoutExtension(fileName);
        var cleanMaDk = maDk.Trim();

        return !string.IsNullOrWhiteSpace(withoutExt) &&
               (string.Equals(withoutExt, cleanMaDk, StringComparison.OrdinalIgnoreCase) ||
                withoutExt.Contains(cleanMaDk, StringComparison.OrdinalIgnoreCase));
    }
}

public sealed class PhotoAuditRow : INotifyPropertyChanged
{
    private bool? _diskExists;
    private PhotoAuditStatus _status;
    private string _detailNote = string.Empty;

    public int Stt { get; init; }
    public string SoHoSo { get; init; } = string.Empty;
    public string MaDK { get; init; } = string.Empty;
    public string HoVaTen { get; init; } = string.Empty;
    public string NgaySinhDisplay { get; init; } = string.Empty;
    public string SoCCCD { get; init; } = string.Empty;
    public string SoDienThoai { get; init; } = string.Empty;
    public string HangDaoTao { get; init; } = string.Empty;
    public string CanBoTuyenSinh { get; init; } = string.Empty;
    public string DuongDanAnh { get; init; } = string.Empty;
    public string ExtractedFileName { get; init; } = string.Empty;
    public bool MatchesMaDkInPath { get; init; }

    public string CanBoTuyenSinhDisplay =>
        string.IsNullOrWhiteSpace(CanBoTuyenSinh) ? "—" : CanBoTuyenSinh;

    public bool? DiskExists
    {
        get => _diskExists;
        private set
        {
            if (_diskExists == value) return;
            _diskExists = value;
            OnPropertyChanged();
        }
    }

    public PhotoAuditStatus Status
    {
        get => _status;
        private set
        {
            if (_status == value) return;
            _status = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusCode));
            OnPropertyChanged(nameof(StatusBadge));
        }
    }

    public string StatusCode => Status switch
    {
        PhotoAuditStatus.MissingPhotoPath => "MISSING",
        PhotoAuditStatus.PathMaDkMismatch => "MISMATCH",
        PhotoAuditStatus.FileMissingOnDisk => "DISK_MISSING",
        _ => "OK"
    };

    public string StatusBadge => Status switch
    {
        PhotoAuditStatus.MissingPhotoPath => "✖ Thiếu đường dẫn ảnh",
        PhotoAuditStatus.PathMaDkMismatch => "⚠ Lệch Mã HV trong tên ảnh",
        PhotoAuditStatus.FileMissingOnDisk => "✖ Không thấy file ảnh UNC",
        _ => "✔ Đã có đường dẫn ảnh"
    };

    public string DetailNote
    {
        get => _detailNote;
        private set
        {
            if (_detailNote == value) return;
            _detailNote = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public PhotoAuditRow(
        int stt,
        CourseStudentRecord student,
        string canBoTuyenSinh)
    {
        Stt = stt;
        SoHoSo = student.SoHoSo;
        MaDK = student.MaDK;
        HoVaTen = student.HoVaTen;
        NgaySinhDisplay = student.NgaySinhDisplay;
        SoCCCD = student.SoCCCD;
        SoDienThoai = student.SoDienThoai;
        HangDaoTao = student.HangDaoTao;
        CanBoTuyenSinh = canBoTuyenSinh.Trim();
        DuongDanAnh = student.DuongDanAnh.Trim();
        ExtractedFileName = PhotoAuditHelper.ExtractFileName(DuongDanAnh);
        MatchesMaDkInPath = PhotoAuditHelper.PathMatchesMaDk(DuongDanAnh, MaDK);

        if (string.IsNullOrWhiteSpace(DuongDanAnh))
        {
            _status = PhotoAuditStatus.MissingPhotoPath;
            _detailNote = $"Chưa có đường dẫn ảnh cho Mã HV {MaDK}.";
        }
        else if (!MatchesMaDkInPath)
        {
            _status = PhotoAuditStatus.PathMaDkMismatch;
            _detailNote = $"Tên file ảnh '{ExtractedFileName}' không khớp Mã HV '{MaDK}'.";
        }
        else
        {
            _status = PhotoAuditStatus.HasValidPhoto;
            _detailNote = $"Khớp Mã HV '{MaDK}' ({ExtractedFileName}).";
        }
    }

    public void SetDiskExists(bool exists)
    {
        DiskExists = exists;
        if (string.IsNullOrWhiteSpace(DuongDanAnh)) return;

        if (!exists)
        {
            Status = MatchesMaDkInPath
                ? PhotoAuditStatus.FileMissingOnDisk
                : PhotoAuditStatus.PathMaDkMismatch;
            DetailNote = MatchesMaDkInPath
                ? $"Có đường dẫn khớp Mã HV nhưng không tìm thấy file tại: {DuongDanAnh}"
                : $"Tên file '{ExtractedFileName}' lệch Mã HV '{MaDK}' và không thấy file trên máy chủ.";
        }
        else
        {
            Status = MatchesMaDkInPath
                ? PhotoAuditStatus.HasValidPhoto
                : PhotoAuditStatus.PathMaDkMismatch;
            DetailNote = MatchesMaDkInPath
                ? $"Khớp Mã HV '{MaDK}' · Đã xác nhận có file ảnh trên máy chủ."
                : $"Tìm thấy file nhưng tên '{ExtractedFileName}' không khớp Mã HV '{MaDK}'.";
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

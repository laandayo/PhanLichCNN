# PhanLich GPLX v1.0.0 — Quản lý Khóa học & Phân lịch Xe tập, Giáo viên

Ứng dụng desktop Windows (**WPF / .NET 8**, phiên bản **1.0.0**) kết nối trực tiếp tới SQL Server của phần mềm đào tạo GPLX, tích hợp giao diện hiện đại (**Light / Dark Mode**, thanh điều hướng thu gọn, thanh cuộn tùy biến, biểu đồ **Calendar trực quan** và bộ lọc đóng/mở gọn).

## 1. Chạy thử nhanh khi phát triển (Development)

Mở **PowerShell** tại thư mục chứa `PhanLich.sln`:

```powershell
dotnet restore PhanLich.sln
dotnet build PhanLich.sln -c Release
dotnet test PhanLich.sln -c Release
dotnet run --project src/PhanLich/PhanLich.csproj -c Release
```

## 2. Xuất ra file `.exe` độc lập & Bộ cài đặt Windows Installer (v1.0.0)

Chạy trực tiếp script đóng gói tự động bằng PowerShell tại thư mục gốc:

```powershell
powershell -ExecutionPolicy Bypass -File .\build-release.ps1
```

Script sẽ tự động chạy Unit Test và sinh ra thư mục `dist/` gồm:

1. **File `.exe` độc lập chạy ngay (Single-File Portable)**:
   - Đường dẫn: `dist\PhanLich-v1.0.0-Portable\PhanLich.exe`
   - Đã nhúng sẵn .NET 8 Runtime bên trong 1 file `.exe` duy nhất — copy sang bất kỳ máy tính Windows 10/11 (64-bit) nào là chạy ngay không cần cài đặt thêm.
2. **Bộ cài đặt 1-Click (không cần công cụ phụ)**:
   - Đường dẫn: `dist\PhanLich-v1.0.0-Installer.zip` (chứa `Install-PhanLich.cmd` + `PhanLich.exe`).
   - Khi chạy `Install-PhanLich.cmd`, phần mềm tự cài vào `%LocalAppData%\Programs\PhanLich`, tạo biểu tượng ngoài **Desktop**, **Start Menu**, và đăng ký phiên bản `1.0.0` trong **Installed Apps** của Windows kèm trình gỡ cài đặt.
3. **Bộ cài đặt chuẩn Setup Wizard (`dist\PhanLich-Setup-v1.0.0.exe`)**:
   - Nếu máy build có cài [Inno Setup 6](https://jrsoftware.org/isinfo.php) (hoặc chạy `winget install JRSoftware.InnoSetup` trên PowerShell rồi chạy lại `.\build-release.ps1`), script sẽ tự biên dịch thêm file `installer\PhanLichSetup.iss` thành 1 file cài đặt trình thuật sĩ **`dist\PhanLich-Setup-v1.0.0.exe`**.

## 3. Các phân hệ chính (v1.0.0)

- **Quản lý khóa học**: Chọn và gán Giáo viên, Xe tập vào khóa kèm kiểm tra cấn lịch trước.
- **Phân lịch Xe tập**: Tự động ghép cặp GV–Xe rảnh, nhập/xuất Excel và ghi nguyên tử vào SQL Server.
- **Phân lịch Giáo viên**: Tích môn học 1 lần, nạp toàn bộ Giáo viên rảnh của khóa và ghi hàng loạt.
- **Lịch Tổng quát · Lịch theo Giáo viên · Lịch theo Xe tập · Chi tiết khóa học**: Tra cứu xuyên khóa với **Biểu đồ Calendar trực quan** (thanh nhiệt 12 tháng + lịch tháng 7×6 + cảnh báo trùng lịch) và chế độ Bảng chi tiết.

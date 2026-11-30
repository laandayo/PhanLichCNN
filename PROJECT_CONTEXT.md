# Handoff Context — PhanLich

This file is the working handoff for the next agent. Read it before changing code. Continue the existing solution; do not replace it with a new project.

## Product goal

Build a modern Windows desktop tool (WPF / .NET 8) for managing the full **3-step driving course resource & schedule assignment workflow** plus **cross-course schedule lookup** on an existing FPT GPLX training-management SQL Server database (`Microsoft.Data.SqlClient`, direct SQL connection, no intermediate API).

### Operational 3-Step Workflow (Profiler-verified against original software)

1. **Step 1 — Gán Giáo viên & Xe tập vào Khóa học (`CourseAssignmentPage`)**:
   - Replaces original screen `Thông tin Giáo viên - Xe tập trong khóa học` (where the original app had zero conflict validation when picking resources).
   - Shows unassigned active teachers and vehicles in the center **alongside real-time cross-course conflict badges** (`RẢNH HOÀN TOÀN`, `CẤN LỊCH XE`, `CẤN LỊCH LV`) for the selected course's window before adding them.
   - Writes additive course memberships atomically via `dbo.usp_KhoaHoc_GiaoVien_Insert` (`IsKhoaHocGiaoVien = 1`) and `dbo.usp_KhoaHoc_XeTap_Insert` (`IsKhoaHocXeTap = 1`).
2. **Step 2 — Phân lịch Xe tập lái Bulk (`BatchSchedulePage`)**:
   - Replaces original screen `Thêm mới lịch sử dụng xe tập lái`.
   - 1-click auto-pair of free course teachers & vehicles, manual quick-add, `.xlsx` import/export, inline DataGrid editing, cross-course + intra-batch validation, and atomic batch write via `dbo.usp_CheckWarningLichLSDXeTap` + `dbo.LichSD_KhoaHoc_XeTap_Insert` (`IsKhoaHocXeTap = 0`).
3. **Step 3 — Phân lịch Làm việc Giáo viên Bulk (`TeacherWorkBatchPage`)**:
   - Replaces original screen `Thêm mới lịch làm việc giáo viên` (where the original app forced ticking every subject checkbox and setting start/end dates one teacher at a time).
   - Loads subjects via `dbo.usp_DM_MonHoc_SelectAll` (with 9-subject GPLX fallback), lets user tick subjects **once** (producing comma-separated codes like `1,2,3,4,5,6,7,8,9`), set start/end time **once**, 1-click populate all free course teachers, `.xlsx` import/export, inline DataGrid editing, validation, and atomic batch write via `dbo.usp_CheckWarningLichLVGiaoVien` + `dbo.usp_LichLV_KhoaHoc_GiaoVien_Insert` (`IsKhoaHocGiaoVien = 0`, `@MaMonHoc = NULL`, `@TenMonHoc = N'1,2,3,...'`).
   - **Important domain rule**: Teacher Work Schedules (`KhoaHoc_GiaoVien`, `IsKhoaHocGiaoVien = 0`) do **NOT** conflict with Vehicle Schedules (`KhoaHoc_XeTap`, `IsKhoaHocXeTap = 0`).

Do not expand into general student/license/CRUD functionality.

## Safety invariants

- Connection tests, discovery, list loading, validation, and preview must be read-only.
- Never create/alter/drop database objects or directly insert/update/delete business rows.
- Do not modify existing stored procedures.
- Course memberships use `IsKhoaHocGiaoVien = 1` (`usp_KhoaHoc_GiaoVien_Insert`) and `IsKhoaHocXeTap = 1` (`usp_KhoaHoc_XeTap_Insert`).
- Vehicle schedules use `IsKhoaHocXeTap = 0` (`LichSD_KhoaHoc_XeTap_Insert`). Teacher work schedules use `IsKhoaHocGiaoVien = 0` (`usp_LichLV_KhoaHoc_GiaoVien_Insert`).
- Every batch must be 100% valid (`ERROR = 0`) before its write button is enabled. Inline editing any cell immediately reverts that row to `PENDING` and disables writing until re-validated.
- Use typed parameters and async SQL I/O. Never log or persist SQL passwords or full connection strings.
- Do not automatically retry writes. A lost commit response or uncertain rollback must be reported as `OutcomeUnknown = true` so the user checks DB state before retrying.

## Verified SQL Server Profiler & Stored Procedure Semantics

1. **Warning SP convention (`usp_CheckWarningLichLSDXeTap` & `usp_CheckWarningLichLVGiaoVien`)**:
   - Both return single-column `ReturnCode`: **`N'1'`** means valid/no conflict (`GplxScheduleRepository.IsSuccessWarningCode` accepts `'1'`, `'OK'`, `'VALID'`). Any other string is a Vietnamese conflict/boundary error.
2. **Exact course date boundary**:
   - `KhoaHoc.NgayKG` and `KhoaHoc.NgayBG` are stored at `00:00:00.000`.
   - Both warning SPs enforce `@NgayBD > @NgayKhaiGiang` AND `@NgayKT < DATEADD(SECOND, -1, DATEADD(DAY, 1, @NgayBeGiang))` (strictly after `00:00:00` on `NgayKG`, up to `23:59:58` on `NgayBG`).
3. **Exact SP call signatures verified via SQL Profiler**:
   - **Step 1**:
     - `dbo.usp_KhoaHoc_GiaoVien_Insert`: 14 params (`@MaKH`, `@MaGV`, `@TenGV`, `@BienSoXe=NULL`, `@LoaiGV='  '`, `@SoHV=NULL`, `@NgayHL=NULL`, `@NgayHetHL=NULL`, `@GhiChu=N''`, `@TrangThai=1`, `@NguoiTao`, `@NguoiSua`, `@NgayTao`, `@NgaySua`).
     - `dbo.usp_KhoaHoc_XeTap_Insert`: 11 params (`@MaKH`, `@BienSoXe`, `@MaGV=NULL`, `@MaHV=NULL`, `@DiaDiem=NULL`, `@GhiChu=N''`, `@TrangThai=1`, `@NguoiTao`, `@NguoiSua`, `@NgayTao`, `@NgaySua`).
   - **Step 2**:
     - `dbo.usp_CheckWarningLichLSDXeTap(@MaKH, @BienSoXe, @NgayBD, @NgayKT, @MaLichSD=0)` -> `dbo.LichSD_KhoaHoc_XeTap_Insert` (16 params).
   - **Step 3**:
     - `dbo.usp_DM_MonHoc_SelectAll` loads training subjects.
     - `dbo.usp_CheckWarningLichLVGiaoVien(@MaKH, @MaGV, @NgayBD, @NgayKT, @MaLichLV=0)` -> `dbo.usp_LichLV_KhoaHoc_GiaoVien_Insert` (19 params, with `@MaMonHoc = NULL` and `@TenMonHoc = N'1,2,3,4,5,6,7,8,9'`).

## Current project structure (`PhanLich.sln`)

- `src/PhanLich/Settings/`: `AppSettings.cs`, `AppSettingsService.cs` — standalone `settings.json` (Light/Dark theme, font size, default hours/location, teacher conflict mode, non-secret connection fields).
- `src/PhanLich/Themes/`: `LightTheme.xaml`, `DarkTheme.xaml`, `ModernStyles.xaml`, `ThemeManager.cs` — live-switchable Light & Dark palettes and modern WPF control/DataGrid/ContextMenu templates.
- `src/PhanLich/Database/`: `SqlConnectionFactory.cs`, `DatabaseDiscoveryService.cs`, `GplxDatabaseAdapter.cs`, `IScheduleRepository.cs`, `GplxScheduleRepository.cs`.
- `src/PhanLich/Models/`: `DatabaseModels.cs`, `ScheduleImportRow.cs`, `TeacherWorkImportRow.cs`, `SqlConnectionSettings.cs`.
- `src/PhanLich/Validation/` & `Services/`: `CourseDateRules.cs`, `ScheduleConflictEngine.cs`, `ScheduleValidationService.cs`, `TeacherWorkValidationService.cs`.
- `src/PhanLich/Excel/`: `ExcelImportService.cs` — `.xlsx` import/export for both Step 2 (Vehicle Schedules) and Step 3 (Teacher Work Schedules).
- `src/PhanLich/ViewModels/`: `AppShellController.cs`, `ScheduleWorkspaceViewModel.cs`, `TeacherWorkWorkspaceViewModel.cs`.
- `src/PhanLich/Views/`: `MainWindow.xaml` (`.xaml.cs`), `DataGridContextHelper.cs`, and 8 dedicated pages under `Views/Pages/`:
  1. `CourseAssignmentPage` (Bước 1: Gán GV & Xe vào Khóa)
  2. `BatchSchedulePage` (Bước 2: Phân lịch Xe tập Bulk)
  3. `TeacherWorkBatchPage` (Bước 3: Phân lịch Giáo viên Bulk)
  4. `CourseResourcesPage` (Tài nguyên & Lịch đã lưu của Khóa học)
  5. `OverviewPage` (Lịch Tổng quát xuyên khóa)
  6. `TeacherSchedulePage` (Lịch theo Giáo viên)
  7. `VehicleSchedulePage` (Lịch theo Xe tập)
  8. `SettingsConnectionPage` (Kết nối SQL Server & Cài đặt)
- `tests/PhanLich.Tests/`: xUnit tests for overlap rules, boundaries, warning codes, SP transaction verification, Step 2 & Step 3 validation/ViewModels, and `AppSettings`.

## Build commands (Windows PowerShell)

```powershell
dotnet restore PhanLich.sln
dotnet build PhanLich.sln -c Release
dotnet test PhanLich.sln -c Release
dotnet run --project src/PhanLich/PhanLich.csproj -c Release
```

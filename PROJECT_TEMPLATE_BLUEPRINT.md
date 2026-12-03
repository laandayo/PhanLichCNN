# Khung Sườn & Bộ Quy Tắc Thiết Kế Phần Mềm Desktop Chuẩn (WPF / .NET 8+)

Tài liệu này đúc kết toàn bộ **kiến trúc khung sườn, quy tắc giao diện (UI/UX), cơ chế đóng gói và tự động cập nhật** từ dự án `PhanLichCNN`. Khi bắt đầu bất kỳ dự án phần mềm Desktop mới nào trên Windows, chỉ cần chép file `.md` này sang dự án mới (hoặc đưa trực tiếp cho AI Agent đọc đầu tiên) để dựng ngay bộ khung đồng bộ 100%.

---

## 1. Cấu Trúc Thư Mục Chuẩn

```text
<ProjectRoot>/
├── .github/workflows/release.yml    # GitHub Actions (windows-latest): tự Build, Test & đăng GitHub Release
├── .gitignore                       # Chặn bin/, obj/, dist/, settings.json, *.bak, .vs/ lên GitHub
├── app-metadata.props               # [DUY NHẤT] Nơi lưu Tên phần mềm, Version, Tagline, Tác giả, GitHub Repo
├── build-release.ps1                # Script tự đọc app-metadata.props để xuất Single-File EXE + ZIP + Installer
├── natie.gif                        # Ảnh động Intro khởi động (chạy đúng 1 loop đầu rồi tắt)
├── assets/
│   └── icon.ico                     # Biểu tượng chính thức (.exe, Taskbar, Cửa sổ, Sidebar, Setup Wizard)
├── installer/
│   └── AppSetup.iss                 # Kịch bản Inno Setup nhận tham số động từ build-release.ps1
├── src/<AppName>/
│   ├── <AppName>.csproj             # Import ../../app-metadata.props, nhúng icon.ico & natie.gif làm Resource
│   ├── AppMetadata.cs               # Đọc AssemblyMetadataAttribute — cấm hardcode version/tên ở file khác
│   ├── App.xaml / App.xaml.cs       # Điều phối IntroSplashWindow -> mở MainWindow khi hết loop 1
│   ├── Settings/
│   │   ├── AppSettings.cs           # Model cấu hình độc lập (Theme, Cỡ chữ, SidebarCollapsed...)
│   │   └── AppSettingsService.cs    # Đọc/ghi settings.json (không bao giờ lưu mật khẩu nhạy cảm)
│   ├── Services/
│   │   └── GitHubUpdateService.cs   # Kiểm tra GitHub Releases API & tự thay thế file .exe đang chạy
│   ├── Themes/
│   │   ├── LightTheme.xaml          # Bảng màu Tông Sáng (Clean Slate & Royal Blue)
│   │   ├── DarkTheme.xaml           # Bảng màu Tông Tối (Deep Slate & Luminous Blue)
│   │   ├── ModernStyles.xaml        # ControlTemplate riêng cho MỌI control + kho Vector Icon Geometry
│   │   └── ThemeManager.cs          # Chuyển đổi nóng Light / Dark lúc đang chạy
│   ├── ViewModels/
│   │   └── AppShellController.cs    # Quản lý trạng thái toàn cục, điều hướng trang & báo cáo ProgressBar
│   └── Views/
│       ├── IntroSplashWindow.xaml   # Cửa sổ Intro GIF nền trong suốt (Pbgra32 GIF89a compositor)
│       ├── MainWindow.xaml          # Khung chính: Sidebar thu/mở + Header + PageHost + Status/ProgressBar
│       ├── Pages/                   # Mỗi chức năng tách biệt thành 1 UserControl Page riêng
│       └── Dialogs/                 # Các hộp thoại con đồng bộ Icon & Theme Sáng/Tối
└── tests/<AppName>.Tests/           # Bộ kiểm thử xUnit cho nghiệp vụ cốt lõi & bộ tự cập nhật
```

---

## 2. Luật 1 — Nguồn Thông Tin Duy Nhất (`app-metadata.props`)

**Tuyệt đối không viết cứng (hardcode) Tên phần mềm hay Số phiên bản (`v1.x.x`) rải rác trong XAML, C#, hay script đóng gói.**

1. Tạo file `app-metadata.props` ở thư mục gốc:
   ```xml
   <Project>
     <PropertyGroup>
       <AppName>Tên Phần Mềm Mới</AppName>
       <AppShortCode>APP</AppShortCode>
       <AppAuthorLabel>Made by PT Khánh Lân</AppAuthorLabel>
       <AppWindowTagline>Mô tả ngắn trên thanh tiêu đề</AppWindowTagline>
       <AppDescription>Mô tả chi tiết chức năng phần mềm</AppDescription>
       <AppVersion>1.0.0</AppVersion>
       <AppCompany>GPLX Tools</AppCompany>
       <GitHubOwner>laandayo</GitHubOwner>
       <GitHubRepo>TenRepoMoi</GitHubRepo>
     </PropertyGroup>
   </Project>
   ```
2. Trong `.csproj`, dùng `<Import Project="..\..\app-metadata.props" />` và đẩy các thuộc tính vào `<AssemblyMetadata Include="..." Value="$(...)" />`.
3. Tạo lớp tĩnh `AppMetadata.cs` đọc `AssemblyMetadataAttribute` bằng Reflection để cấp dữ liệu cho `MainWindow.Title`, Sidebar Header, trang Settings/About, và `GitHubUpdateService`.
4. Trong `build-release.ps1`, dùng `[xml](Get-Content "app-metadata.props")` để lấy `$AppName` và `$Version` tự động khi publish `.exe` và gọi `ISCC.exe`.

---

## 3. Luật 2 — Biểu Tượng Phần Mềm (`assets/icon.ico`) & Hệ Biểu Tượng Vector Nội Bộ

### 3.1. Icon ứng dụng (`assets/icon.ico`)
- Khai báo đồng thời cả 2 dòng trong `.csproj`:
  ```xml
  <PropertyGroup>
    <ApplicationIcon>..\..\assets\icon.ico</ApplicationIcon>
  </PropertyGroup>
  <ItemGroup>
    <Resource Include="..\..\assets\icon.ico" Link="Assets\icon.ico" />
  </ItemGroup>
  ```
- Đặt `Icon="pack://application:,,,/Assets/icon.ico"` trên **mọi `<Window>`** (`MainWindow`, `IntroSplashWindow`, các cửa sổ Dialog) và hiển thị trong ô Logo góc trên bên trái Sidebar.
- Đặt `SetupIconFile=..\assets\icon.ico` trong kịch bản Inno Setup `.iss`.

### 3.2. Biểu tượng chức năng bên trong giao diện (Vector `StreamGeometry`)
- **Không dùng Emoji (`👥`, `🚗`, `⚙️`...)** làm icon cho thanh điều hướng Sidebar thu gọn vì font Emoji của Windows có độ rộng lệch nhau và dễ bị cắt mất góc phải khi thu hẹp cột.
- **Chuẩn bắt buộc**: Khai báo các `StreamGeometry` trên hệ tọa độ `24×24` trong `ModernStyles.xaml`, hiển thị bằng thẻ `<Path>` kích thước `18×18`, `Stretch="Uniform"`, `Stroke="{Binding Foreground, RelativeSource={RelativeSource AncestorType=RadioButton}}"`, `StrokeThickness="1.85"`, `StrokeStartLineCap="Round"`, `StrokeLineJoin="Round"`.
- Khi Sidebar ở chế độ thu gọn (`Compact Mode`, rộng `68px`), đổi `Style` của các nút điều hướng sang `NavRadioCompactStyle` (`Padding="0,9"`, vạch chỉ báo `3.5px` neo trái dạng overlay trong `Grid`, icon căn chính giữa `HorizontalAlignment="Center"`).

---

## 4. Luật 3 — Màn Hình Intro GIF Khởi Động (`IntroSplashWindow`)

Mỗi khi mở phần mềm, hiển thị ảnh động `natie.gif` (hoặc file `.gif` chỉ định) nổi giữa màn hình nền trong suốt và **tự động kết thúc ngay khi chạy hết vòng lặp (loop) đầu tiên**:

1. **Nhúng vào `.csproj`**: `<Resource Include="..\..\natie.gif" Link="Assets\natie.gif" />` (ưu tiên kiểm tra file `natie.gif` cạnh `.exe` trước nếu muốn thay nóng ngoài bản build, sau đó fallback về `pack://application:,,,/Assets/natie.gif`).
2. **Giải mã chuẩn GIF89a không cần thư viện ngoài**:
   - Cửa sổ `IntroSplashWindow`: `WindowStyle="None"`, `AllowsTransparency="True"`, `Background="Transparent"`, `WindowStartupLocation="CenterScreen"`, `Topmost="True"`.
   - Dùng `GifBitmapDecoder` đọc từng frame + metadata `/logscrdesc/Width`, `/logscrdesc/Height`, `/imgdesc/Left`, `/imgdesc/Top`, `/grctlext/Delay`, `/grctlext/Disposal`.
   - Ghép (composite) từng frame định dạng premultiplied alpha **`PixelFormats.Pbgra32`** lên bộ đệm `byte[] _canvas` và đẩy ra `WriteableBitmap` (bắt buộc xử lý `Disposal == 2` xóa vùng chữ nhật cũ về trong suốt và `Disposal == 3` khôi phục bản chụp trước đó để các GIF tối ưu delta sub-frame không bị nhòe/rách hình).
   - Dùng `Stopwatch` đối chiếu tổng thời lượng cộng dồn của các frame trong loop 1: ngay khi `elapsed >= _totalLoopDurationMs`, chạy hiệu ứng mờ dần (`DoubleAnimation` `Opacity` `1.0 -> 0.0` trong `150ms`) rồi đóng Intro và mở `MainWindow` (hỗ trợ phím `Esc` để bỏ qua nhanh).
3. **Vòng đời `App.xaml.cs`**:
   - Bỏ `StartupUri` trong `App.xaml`.
   - Trong `OnStartup`, đặt `ShutdownMode = ShutdownMode.OnExplicitShutdown` trong lúc chạy `IntroSplashWindow`; khi sự kiện `IntroCompleted` kích hoạt, khởi tạo `MainWindow`, gán `Application.Current.MainWindow`, chuyển `ShutdownMode = ShutdownMode.OnMainWindowClose`, gọi `mainWindow.Show()` rồi đóng `IntroSplashWindow`.

---

## 5. Luật 4 — Hệ Thống Theme Sáng / Tối & Nghiêm Cấm Control Mặc Định

### 5.1. Hai bảng màu đối xứng (`LightTheme.xaml` & `DarkTheme.xaml`)
Mọi file giao diện chỉ được tham chiếu màu qua `{DynamicResource ...}` (không viết mã màu cứng `#HEX` trong từng trang). Hai file Theme phải có **tập khóa `x:Key` giống hệt nhau 100%**:

| Nhóm khóa Brush | Vai trò sử dụng | Ví dụ Dark Mode | Ví dụ Light Mode |
| :--- | :--- | :--- | :--- |
| `AppBackgroundBrush` | Nền tổng thể cửa sổ | `#FF0B1120` | `#FFF1F5F9` |
| `SidebarBackgroundBrush` / `HeaderBackgroundBrush` | Nền thanh điều hướng & Header/Footer | `#FF111827` | `#FFFFFFFF` |
| `SurfaceBrush` / `SurfaceAltBrush` / `SurfaceHoverBrush` | Nền thẻ Card, vùng phụ, hiệu ứng rê chuột | `#FF1E293B` / `#FF162032` | `#FFFFFFFF` / `#FFF8FAFC` |
| `InputBackgroundBrush` | Nền ô nhập liệu, ComboBox, CheckBox chưa tích | `#FF0F172A` | `#FFFFFFFF` |
| `BorderSubtleBrush` / `BorderStrongBrush` | Viền mảnh chia khối & viền ô nhập liệu | `#FF293548` / `#FF475569` | `#FFE2E8F0` / `#FFCBD5E1` |
| `TextPrimaryBrush` / `TextSecondaryBrush` / `TextMutedBrush` | Chữ chính, chữ phụ, chữ chú thích mờ | `#FFF8FAFC` / `#FFCBD5E1` | `#FF0F172A` / `#FF475569` |
| `AccentBrush` / `AccentHoverBrush` / `AccentSubtleBrush` | Màu nhấn chủ đạo, nút chính, dòng đang chọn | `#FF3B82F6` / `#FF1E3A8A` | `#FF2563EB` / `#FFDBEAFE` |
| `Success*` / `Warning*` / `Danger*` | Trạng thái Hợp lệ (Xanh), Cảnh báo (Vàng), Lỗi (Đỏ) | `#FF10B981` / `#FFF59E0B` / `#FFEF4444` | `#FF059669` / `#FFD97706` / `#FFDC2626` |
| `ScrollTrackBrush` / `ScrollThumbBrush` | Rãnh và con trượt thanh cuộn | `#FF0F172A` / `#FF334155` | `#FFF1F5F9` / `#FFCBD5E1` |

### 5.2. Danh sách Control BẮT BUỘC viết `ControlTemplate` riêng theo Theme
Không bao giờ để WPF rơi về giao diện Aero/Win32 mặc định của Windows cho 6 loại control sau:
1. **`CheckBox`** (cả ngoài biểu mẫu lẫn bên trong `DataGrid`):
   - Viết `ControlTemplate` ô vuông `18×18` bo góc `4.5px`, nền `InputBackgroundBrush`, khi tích đổi nền sang `AccentBrush` và vẽ đường `<Path>` dấu tick trắng.
   - **Lưu ý quan trọng của WPF**: `<DataGridCheckBoxColumn>` tự ghi đè style riêng của WPF nên **không tự nhận** implicit `CheckBox` style! Với cột tích thao tác trong bảng, dùng `<DataGridTemplateColumn>` chứa `<CheckBox Style="{StaticResource GridCheckBoxStyle}"/>` (vừa nhận đúng Theme vừa tích nhạy 1-click); với cột chỉ đọc, gắn `ElementStyle="{StaticResource GridReadOnlyCheckBoxStyle}"`.
2. **`ProgressBar`**:
   - Viết `ControlTemplate` riêng (`OverridesDefaultStyle="True"`), chiều cao `8–9px` bo tròn, dùng `AccentBrush` trên nền `ScrollTrackBrush` (loại bỏ hoàn toàn thanh màu xanh lá mặc định của Windows).
   - Hỗ trợ cả chế độ phần trăm cụ thể (`0..100%`) và chế độ chạy vô định (`IsIndeterminate="True"` với thanh trượt `TranslateTransform` mượt mà). Đặt 1 thanh `ProgressBar` toàn cục ngay dưới thanh trạng thái (`MainWindow`) tự bật lên bất cứ khi nào ứng dụng đang bận xử lý.
3. **`ScrollBar`**: Thanh cuộn mảnh `10px` bo tròn, tự áp dụng cho cả `ScrollViewer` lẫn bên trong `DataGrid`.
4. **`ComboBox` & `ComboBoxItem`**: Nền tối/sáng đồng bộ cả hộp chọn lẫn menu thả xuống (`Popup`).
5. **`Expander` (`CardExpanderStyle`)**: Các vùng bộ lọc / tham số phụ làm dạng thẻ thu gọn/mở rộng có nút `Thu gọn ▲` / `Mở rộng ▼` để tiết kiệm diện tích màn hình.
6. **`ContextMenu` & `MenuItem`**: Menu chuột phải bo góc có đổ bóng nhẹ, tùy biến hành động nhanh theo đúng vùng dữ liệu người dùng đang nhấp chuột phải.

---

## 6. Luật 5 — Tự Động Kiểm Tra & Cập Nhật Từ GitHub Releases

1. **Quy ước phát hành tự động từ Linux / Windows qua GitHub Actions (`.github/workflows/release.yml`)**:
   - Sử dụng runner `windows-latest` kèm quyền `permissions: contents: write` (có sẵn `.NET 8 Windows Desktop SDK` và `Inno Setup 6`).
   - Mỗi lần muốn phát hành bản mới ngay từ máy Linux: **chỉ cần tăng `<AppVersion>` trong `app-metadata.props`** rồi `git commit && git push`.
   - Workflow tự đọc `<AppVersion>`, chạy `.\build-release.ps1` (chạy unit test + xuất `App.exe` Portable, `.zip` và bộ cài `Setup.exe`), kiểm tra nếu tag `v<AppVersion>` chưa có trên GitHub Releases thì tự chạy `gh release create` đính kèm toàn bộ gói cài đặt.
2. **Luồng hoạt động của `GitHubUpdateService` trong mục Cài đặt**:
   - Gọi `GET https://api.github.com/repos/{Owner}/{Repo}/releases/latest` (kèm header `User-Agent` và fallback sang `/releases?per_page=5` nếu chưa đánh dấu latest). Nếu repo chưa có Release nào (`HTTP 404`), báo rõ trạng thái thân thiện thay vì văng lỗi.
   - So sánh `tag_name` với `AppMetadata.Version` theo chuẩn Semantic Version.
   - Khi có bản mới hơn: hiển thị ghi chú phát hành (`body`), dung lượng gói tải và bật nút **`⬇️ Tải về & Cập nhật ngay`**.
   - Trong lúc tải: cập nhật trực tiếp phần trăm (`MB đã tải / Tổng MB`) lên `ProgressBar` theo Theme.
   - **Cơ chế tự nâng cấp không khóa file**:
     - Nếu gói tải là bộ cài `*Setup*.exe`: khởi chạy trình cài đặt và đóng ứng dụng hiện tại.
     - Nếu gói tải là Portable `.exe` hoặc `.zip`: tải vào `%TEMP%\<AppName>_AutoUpdate\`, sinh kịch bản PowerShell chạy ngầm (`Wait-Process -Id <PID_hiện_tại>` → chép đè file mới sang thư mục ứng dụng nhưng **giữ nguyên `settings.json`** → `Start-Process` mở lại bản mới) rồi gọi `Application.Current.Shutdown()`.

---

## 7. Luật 6 — Chuẩn File `.gitignore` Cho Dự Án .NET WPF + SQL

Mỗi khi chạy `dotnet restore` / `dotnet build` / `build-release.ps1`, trình biên dịch sẽ sinh ra hàng loạt file tạm trong `obj/`, `bin/`, `*_wpftmp.csproj` và `dist/`. Tuyệt đối **không đẩy** các file sinh tự động này, file `settings.json` cá nhân (chứa địa chỉ SQL Server nội bộ) hay file backup CSDL (`*.bak`, `*.mdf`) lên GitHub.

Sử dụng mẫu `.gitignore` chuẩn sau ngay từ commit đầu tiên:

```gitignore
# 1. Thư mục biên dịch .NET / C# / WPF tạm
[Bb]in/
[Oo]bj/
[Oo]ut/
*_wpftmp.csproj
*.user
*.suo
*.userosscache
*.sln.docstates
project.lock.json
project.assets.json
*.nuget.props
*.nuget.targets
*.Cache

# 2. Thư mục đóng gói Release / Installer & Kết quả Test
[Dd]ist/
[Pp]ublish/
release-assets/
[Tt]est[Rr]esults/
*.nupkg
*.snupkg

# 3. Cấu hình cá nhân trên từng máy, Môi trường & Logs
settings.json
.env
.env.*
*.log
[Ll]ogs/

# 4. File Backup CSDL SQL Server (tránh đẩy nhầm dữ liệu thật lên repo)
*.bak
*.mdf
*.ldf
*.ndf

# 5. Bộ nhớ đệm IDE & Hệ điều hành (Linux / Windows / macOS)
.vs/
.idea/
.history/
.vscode/*
!.vscode/extensions.json
Thumbs.db
Desktop.ini
.DS_Store
*~
```

> **Lưu ý:** Không được thêm `*.ico` hay `*.gif` vào `.gitignore` để đảm bảo `assets/icon.ico` và `natie.gif` luôn được đẩy lên Git cho GitHub Actions đóng gói vào `.exe`.

---

## 8. Prompt Mẫu Khởi Tạo Nhanh Cho Dự Án Mới

Khi mở một workspace mới hoàn toàn, chép kèm `PROJECT_TEMPLATE_BLUEPRINT.md`, `natie.gif`, `assets/icon.ico` vào thư mục dự án và gửi prompt sau:

> Hãy đọc kỹ file `@[PROJECT_TEMPLATE_BLUEPRINT.md]` và tuân thủ đầy đủ 100% kiến trúc cũng như các quy tắc giao diện trong đó cho phần mềm mới này:
> 1. Lưu tên phần mềm, phiên bản, tagline và thông tin GitHub repo duy nhất tại `app-metadata.props` + `AppMetadata.cs`.
> 2. Dùng `@[assets/icon.ico]` làm biểu tượng `.exe`, cửa sổ và bộ cài đặt; dùng hệ icon Vector `StreamGeometry` sắc nét cho thanh điều hướng trái thu/mở (không dùng emoji bị cắt góc).
> 3. Tạo màn hình Intro từ `@[natie.gif]` nền trong suốt chạy đúng hết vòng lặp đầu tiên rồi chuyển vào `MainWindow`.
> 4. Áp dụng đầy đủ 2 tông màu Sáng/Tối (`settings.json`), viết `ControlTemplate` theo Theme cho mọi `CheckBox` (kể cả trong `DataGrid`), `ProgressBar`, `ScrollBar`, `ComboBox`, `Expander` và `ContextMenu`.
> 5. Tích hợp sẵn mục Kiểm tra & Tự động cập nhật qua GitHub Releases trong trang Cài đặt kèm script đóng gói `build-release.ps1`.
> 6. Nghiệp vụ chính của phần mềm mới này gồm các trang sau: **[Mô tả các chức năng của dự án mới tại đây]**.

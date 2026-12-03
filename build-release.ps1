$ErrorActionPreference = "Stop"
$RootDir = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $RootDir

# Read single source of truth from app-metadata.props
$MetaPath = Join-Path $RootDir "app-metadata.props"
if (-not (Test-Path $MetaPath)) {
    throw "Khong tim thay file cau hinh trung tam: $MetaPath"
}
[xml]$MetaXml = Get-Content $MetaPath -Encoding UTF8
$Pg = $MetaXml.Project.PropertyGroup
$AppName = ([string]$Pg.AppName).Trim()
$Version = ([string]$Pg.AppVersion).Trim()
$Company = ([string]$Pg.AppCompany).Trim()

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host "  $AppName v$Version — Build EXE & Windows Installer" -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

$DistDir = Join-Path $RootDir "dist"
$PortableDir = Join-Path $DistDir "PhanLich-v$Version-Portable"
$InstallerStageDir = Join-Path $DistDir "PhanLich-v$Version-Installer"

if (Test-Path $DistDir) {
    Remove-Item -Recurse -Force $DistDir
}
New-Item -ItemType Directory -Path $PortableDir -Force | Out-Null
New-Item -ItemType Directory -Path $InstallerStageDir -Force | Out-Null

Write-Host "`n[1/4] Chay bo Unit Test kiem tra logic..." -ForegroundColor Yellow
dotnet test PhanLich.sln -c Release
if ($LASTEXITCODE -ne 0) {
    throw "Unit test that bai voi ma loi $LASTEXITCODE."
}

Write-Host "`n[2/4] Dong goi Single-File Portable EXE (khong can cai .NET tren may tram)..." -ForegroundColor Yellow
dotnet publish src/PhanLich/PhanLich.csproj `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $PortableDir
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish that bai voi ma loi $LASTEXITCODE."
}

$SingleExePath = Join-Path $PortableDir "PhanLich.exe"
if (-not (Test-Path $SingleExePath)) {
    throw "Khong tim thay file $SingleExePath sau khi publish."
}

Write-Host "`n[3/4] Tao bo cai dat Windows 1-Click (Desktop + Start Menu + Installed Apps)..." -ForegroundColor Yellow
Copy-Item $SingleExePath -Destination (Join-Path $InstallerStageDir "PhanLich.exe") -Force

$InstallPs1Template = @'
$ErrorActionPreference = "Stop"
$AppName = '__APP_NAME__'
$Version = '__APP_VERSION__'
$Company = '__APP_COMPANY__'
$SourceDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$InstallDir = Join-Path $env:LOCALAPPDATA "Programs\PhanLich"

Write-Host "Dang cai dat $AppName v$Version vao $InstallDir ..." -ForegroundColor Cyan
New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
Copy-Item (Join-Path $SourceDir "PhanLich.exe") -Destination (Join-Path $InstallDir "PhanLich.exe") -Force

$UninstallLines = @(
    "@echo off",
    "powershell -NoProfile -ExecutionPolicy Bypass -Command `"Remove-Item -Recurse -Force '$InstallDir' -ErrorAction SilentlyContinue; Remove-Item '$env:USERPROFILE\Desktop\$AppName.lnk' -Force -ErrorAction SilentlyContinue; Remove-Item '$env:APPDATA\Microsoft\Windows\Start Menu\Programs\$AppName.lnk' -Force -ErrorAction SilentlyContinue; Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\PhanLichGPLX' -Recurse -Force -ErrorAction SilentlyContinue`"",
    "echo Da go cai dat $AppName.",
    'pause'
)
Set-Content -Path (Join-Path $InstallDir "Uninstall-PhanLich.cmd") -Value ($UninstallLines -join "`r`n") -Encoding UTF8

$WshShell = New-Object -ComObject WScript.Shell
foreach ($ShortcutPath in @(
    (Join-Path ([Environment]::GetFolderPath("Desktop")) "$AppName.lnk"),
    (Join-Path ([Environment]::GetFolderPath("Programs")) "$AppName.lnk")
)) {
    $Shortcut = $WshShell.CreateShortcut($ShortcutPath)
    $Shortcut.TargetPath = Join-Path $InstallDir "PhanLich.exe"
    $Shortcut.WorkingDirectory = $InstallDir
    $Shortcut.Description = "$AppName v$Version"
    $Shortcut.Save()
}

$RegPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\PhanLichGPLX"
New-Item -Path $RegPath -Force | Out-Null
Set-ItemProperty -Path $RegPath -Name "DisplayName" -Value $AppName
Set-ItemProperty -Path $RegPath -Name "DisplayVersion" -Value $Version
Set-ItemProperty -Path $RegPath -Name "Publisher" -Value $Company
Set-ItemProperty -Path $RegPath -Name "DisplayIcon" -Value (Join-Path $InstallDir "PhanLich.exe")
Set-ItemProperty -Path $RegPath -Name "InstallLocation" -Value $InstallDir
$UninstallExeCmd = '"' + (Join-Path $InstallDir "Uninstall-PhanLich.cmd") + '"'
Set-ItemProperty -Path $RegPath -Name "UninstallString" -Value $UninstallExeCmd
Set-ItemProperty -Path $RegPath -Name "NoModify" -Value 1 -Type DWord
Set-ItemProperty -Path $RegPath -Name "NoRepair" -Value 1 -Type DWord

Write-Host "Cai dat thanh cong $AppName v$Version! Da tao shortcut tren Desktop va Start Menu." -ForegroundColor Green
Start-Process (Join-Path $InstallDir "PhanLich.exe")
'@

$SafeAppName = $AppName.Replace("'", "''")
$SafeVersion = $Version.Replace("'", "''")
$SafeCompany = $Company.Replace("'", "''")
$InstallPs1 = $InstallPs1Template.Replace('__APP_NAME__', $SafeAppName).Replace('__APP_VERSION__', $SafeVersion).Replace('__APP_COMPANY__', $SafeCompany)
Set-Content -Path (Join-Path $InstallerStageDir "Install-PhanLich.ps1") -Value $InstallPs1 -Encoding UTF8

$InstallBat = "@echo off`r`npowershell -NoProfile -ExecutionPolicy Bypass -File `"%~dp0Install-PhanLich.ps1`"`r`n"
Set-Content -Path (Join-Path $InstallerStageDir "Install-PhanLich.cmd") -Value $InstallBat -Encoding ASCII

$ZipPath = Join-Path $DistDir "PhanLich-v$Version-Installer.zip"
Compress-Archive -Path "$InstallerStageDir\*" -DestinationPath $ZipPath -Force

# Also create a clean Portable ZIP ready for GitHub Releases auto-updater
$PortableZipPath = Join-Path $DistDir "PhanLich-v$Version-Portable.zip"
Compress-Archive -Path "$PortableDir\*" -DestinationPath $PortableZipPath -Force

Write-Host "`n[4/4] Kiem tra Inno Setup (ISCC.exe) de tao file Setup Wizard .exe..." -ForegroundColor Yellow
$IsccCandidates = @(
    "iscc.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
)
$IsccExe = $null
foreach ($candidate in $IsccCandidates) {
    $cmd = Get-Command $candidate -ErrorAction SilentlyContinue
    if ($cmd) { $IsccExe = $cmd.Source; break }
    if (Test-Path $candidate) { $IsccExe = $candidate; break }
}

$IssScript = Join-Path $RootDir "installer\PhanLichSetup.iss"
if ($IsccExe -and (Test-Path $IssScript)) {
    & $IsccExe "/DMyAppVersion=$Version" "/DMyAppName=$AppName" "/DMyAppPublisher=$Company" $IssScript
    if ($LASTEXITCODE -ne 0) {
        throw "Inno Setup (ISCC.exe) that bai voi ma loi $LASTEXITCODE."
    }
    Write-Host "  -> Da tao bo cai Setup Wizard: dist\PhanLich-Setup-v$Version.exe" -ForegroundColor Green
} else {
    Write-Host "  -> May chua cai Inno Setup 6 (tuy chon). Neu muon xuat file Setup Wizard .exe, cai Inno Setup (winget install JRSoftware.InnoSetup) roi chay lai script nay." -ForegroundColor DarkYellow
}

Write-Host "`n==========================================================" -ForegroundColor Green
Write-Host "HOAN TAT DONG GOI PHIEN BAN v$Version (doc tu app-metadata.props)!" -ForegroundColor Green
Write-Host "1. File EXE chay ngay (Portable): $SingleExePath" -ForegroundColor White
Write-Host "2. Goi Portable ZIP (GitHub Rel): $PortableZipPath" -ForegroundColor White
Write-Host "3. Goi Cai dat 1-Click (ZIP):     $ZipPath" -ForegroundColor White
if (Test-Path (Join-Path $DistDir "PhanLich-Setup-v$Version.exe")) {
    Write-Host "4. File Setup Wizard (.exe):      $(Join-Path $DistDir "PhanLich-Setup-v$Version.exe")" -ForegroundColor White
}
Write-Host "==========================================================" -ForegroundColor Green

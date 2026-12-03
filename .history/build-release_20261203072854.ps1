$ErrorActionPreference = "Stop"
$Version = "1.0.0"
$RootDir = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $RootDir

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host "  PhanLich GPLX v$Version — Build EXE & Windows Installer" -ForegroundColor Cyan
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

Write-Host "`n[2/4] Dong goi Single-File Portable EXE (khong can cai .NET tren may tram)..." -ForegroundColor Yellow
dotnet publish src/PhanLich/PhanLich.csproj `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:Version=$Version `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $PortableDir

$SingleExePath = Join-Path $PortableDir "PhanLich.exe"
if (-not (Test-Path $SingleExePath)) {
    throw "Khong tim thay file $SingleExePath sau khi publish."
}

Write-Host "`n[3/4] Tao bo cai dat Windows 1-Click (Desktop + Start Menu + Installed Apps)..." -ForegroundColor Yellow
Copy-Item $SingleExePath -Destination (Join-Path $InstallerStageDir "PhanLich.exe") -Force

$InstallPs1 = @'
$ErrorActionPreference = "Stop"
$AppName = "GPLX Supporter"
$Version = "2.0.0"
$SourceDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$InstallDir = Join-Path $env:LOCALAPPDATA "Programs\PhanLich"

Write-Host "Dang cai dat $AppName v$Version vao $InstallDir ..." -ForegroundColor Cyan
New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
Copy-Item (Join-Path $SourceDir "PhanLich.exe") -Destination (Join-Path $InstallDir "PhanLich.exe") -Force

$UninstallCmd = @"
@echo off
powershell -NoProfile -ExecutionPolicy Bypass -Command "Remove-Item -Recurse -Force '$InstallDir' -ErrorAction SilentlyContinue; Remove-Item '$env:USERPROFILE\Desktop\PhanLich GPLX.lnk' -Force -ErrorAction SilentlyContinue; Remove-Item '$env:APPDATA\Microsoft\Windows\Start Menu\Programs\PhanLich GPLX.lnk' -Force -ErrorAction SilentlyContinue; Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\PhanLichGPLX' -Recurse -Force -ErrorAction SilentlyContinue"
echo Da go cai dat PhanLich GPLX.
pause
"@
Set-Content -Path (Join-Path $InstallDir "Uninstall-PhanLich.cmd") -Value $UninstallCmd -Encoding ASCII

$WshShell = New-Object -ComObject WScript.Shell
foreach ($ShortcutPath in @(
    (Join-Path ([Environment]::GetFolderPath("Desktop")) "PhanLich GPLX.lnk"),
    (Join-Path ([Environment]::GetFolderPath("Programs")) "PhanLich GPLX.lnk")
)) {
    $Shortcut = $WshShell.CreateShortcut($ShortcutPath)
    $Shortcut.TargetPath = Join-Path $InstallDir "PhanLich.exe"
    $Shortcut.WorkingDirectory = $InstallDir
    $Shortcut.Description = "PhanLich GPLX v1.3.0"
    $Shortcut.Save()
}

$RegPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\PhanLichGPLX"
New-Item -Path $RegPath -Force | Out-Null
Set-ItemProperty -Path $RegPath -Name "DisplayName" -Value "PhanLich GPLX"
Set-ItemProperty -Path $RegPath -Name "DisplayVersion" -Value $Version
Set-ItemProperty -Path $RegPath -Name "Publisher" -Value "GPLX Tools"
Set-ItemProperty -Path $RegPath -Name "DisplayIcon" -Value (Join-Path $InstallDir "PhanLich.exe")
Set-ItemProperty -Path $RegPath -Name "InstallLocation" -Value $InstallDir
Set-ItemProperty -Path $RegPath -Name "UninstallString" -Value "`"$(Join-Path $InstallDir 'Uninstall-PhanLich.cmd')`""
Set-ItemProperty -Path $RegPath -Name "NoModify" -Value 1 -Type DWord
Set-ItemProperty -Path $RegPath -Name "NoRepair" -Value 1 -Type DWord

Write-Host "Cai dat thanh cong PhanLich GPLX v$Version! Da tao shortcut tren Desktop va Start Menu." -ForegroundColor Green
Start-Process (Join-Path $InstallDir "PhanLich.exe")
'@
Set-Content -Path (Join-Path $InstallerStageDir "Install-PhanLich.ps1") -Value $InstallPs1 -Encoding UTF8

$InstallBat = "@echo off`r`npowershell -NoProfile -ExecutionPolicy Bypass -File `"%~dp0Install-PhanLich.ps1`"`r`n"
Set-Content -Path (Join-Path $InstallerStageDir "Install-PhanLich.cmd") -Value $InstallBat -Encoding ASCII

$ZipPath = Join-Path $DistDir "PhanLich-v$Version-Installer.zip"
Compress-Archive -Path "$InstallerStageDir\*" -DestinationPath $ZipPath -Force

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
    & $IsccExe $IssScript
    Write-Host "  -> Da tao bo cai Setup Wizard: dist\PhanLich-Setup-v$Version.exe" -ForegroundColor Green
} else {
    Write-Host "  -> May chua cai Inno Setup 6 (tuy chon). Neu muon xuat file Setup Wizard .exe duy nhat, cai Inno Setup (winget install JRSoftware.InnoSetup) roi chay lai script nay." -ForegroundColor DarkYellow
}

Write-Host "`n==========================================================" -ForegroundColor Green
Write-Host "HOAN TAT DONG GOI PHIEN BAN v$Version!" -ForegroundColor Green
Write-Host "1. File EXE chay ngay (Portable): $SingleExePath" -ForegroundColor White
Write-Host "2. Goi Cai dat 1-Click (ZIP):     $ZipPath" -ForegroundColor White
if (Test-Path (Join-Path $DistDir "PhanLich-Setup-v$Version.exe")) {
    Write-Host "3. File Setup Wizard (.exe):      $(Join-Path $DistDir "PhanLich-Setup-v$Version.exe")" -ForegroundColor White
}
Write-Host "==========================================================" -ForegroundColor Green

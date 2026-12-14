#requires -Version 5.1
<#
.SYNOPSIS
    在 Windows 上构建 SChat W10M（新 UWP 客户端，XAML+MVVM 版）的 appx 包。
.DESCRIPTION
    在 Win11 192.168.1.64 的 C:\Users\ASUS\w10m\ 下运行（由 Mac 侧 build.sh 上传）。
    找到 MSBuild → restore → Build ARM/Debug → 找 appx → signtool 签名 → 打印结果行。
#>
param(
    [string]$Project = 'C:\Users\ASUS\w10m\src\SChat.W10M\SChat.W10M.csproj',
    [string]$Configuration = 'Debug',
    [string]$Platform = 'ARM'
)

$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8

function L($m) { Write-Host ("[{0}] {1}" -f (Get-Date).ToString('HH:mm:ss'), $m) }

if (-not (Test-Path $Project)) { L ("PROJECT_NOT_FOUND " + $Project); exit 2 }

# ── 找 MSBuild ───────────────────────────────────────────────
$msb = $null
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (Test-Path $vswhere) {
    $msb = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
}
if (-not $msb) {
    $cands = @(
        "${env:ProgramFiles}\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\MSBuild.exe",
        "${env:ProgramFiles(x86)}\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\MSBuild.exe",
        "${env:ProgramFiles}\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe",
        "${env:ProgramFiles(x86)}\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe",
        "${env:ProgramFiles}\Microsoft Visual Studio\2022\Enterprise\MSBuild\Current\Bin\MSBuild.exe"
    )
    foreach ($c in $cands) { if (Test-Path $c) { $msb = $c; break } }
}
if (-not $msb) { L 'MSBUILD_NOT_FOUND'; exit 3 }
L ("MSBUILD=" + $msb)

# ── 构建 ─────────────────────────────────────────────────────
L ("BUILD_START " + $Configuration + "/" + $Platform)
& $msb $Project /restore /t:Build `
    /p:Configuration=$Configuration /p:Platform=$Platform `
    /p:AppxBundle=Never /p:UapAppxPackageBuildMode=SideloadOnly `
    /p:AppxPackageSigningEnabled=false /p:GenerateAppxPackageOnBuild=true `
    /v:minimal /nologo 2>&1 | ForEach-Object { Write-Host $_ }
$code = $LASTEXITCODE
L ("BUILD_EXIT=" + $code)
if ($code -ne 0) { exit 4 }

# ── 找产物 ───────────────────────────────────────────────────
$root = Split-Path -Parent (Split-Path -Parent $Project)   # ...\src\SChat.W10M -> ...\src -> ...\w10m
$appx = Get-ChildItem -Path (Split-Path -Parent $Project) -Recurse -Filter *.appx -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $appx) { L 'APPX_NOT_FOUND'; exit 5 }
L ("APPX=" + $appx.FullName + " SIZE=" + $appx.Length)

# ── 签名 ─────────────────────────────────────────────────────
$pfx = 'C:\Users\ASUS\SChatDev2.pfx'
$signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } | Select-Object -First 1
if ((Test-Path $pfx) -and $signtool) {
    & $signtool.FullName sign /fd SHA256 /a /f $pfx /p 'schat123' $appx.FullName 2>&1 | ForEach-Object { Write-Host $_ }
    L ("SIGN_EXIT=" + $LASTEXITCODE)
} else {
    L ("SIGN_SKIPPED pfx=" + (Test-Path $pfx) + " signtool=" + [bool]$signtool)
}

# 复制成固定名字，方便 Mac 侧 scp
$dest = 'C:\Users\ASUS\SChat-W10M.appx'
Copy-Item $appx.FullName $dest -Force
L ("OUT=" + $dest + " SIZE=" + (Get-Item $dest).Length)
L 'RESULT_OK'

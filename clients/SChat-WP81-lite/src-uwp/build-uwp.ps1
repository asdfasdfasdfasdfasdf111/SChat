<#
.SYNOPSIS
    在 Windows 上构建 SChat UWP 的 appx 包。
.DESCRIPTION
    找到 MSBuild（VS 或 Build Tools 都行），restore 后生成 ARM appx。
    默认 Debug（不跑 .NET Native，出包快）；-Release 走 .NET Native。
.EXAMPLE
    .\build-uwp.ps1
    .\build-uwp.ps1 -Release -Platform x64
#>
[CmdletBinding()]
param(
    [ValidateSet('ARM','x64','x86','ARM64')]
    [string]$Platform = 'ARM',
    [switch]$Release
)

[Console]::OutputEncoding = [Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Definition

# ── 1. 定位 MSBuild ─────────────────────────────────────────
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$msbuild = $null
if (Test-Path $vswhere) {
    $msbuild = & $vswhere -latest -products * `
        -requires Microsoft.Component.MSBuild `
        -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
}
if (-not $msbuild) {
    $cand = @(
        "${env:ProgramFiles}\Microsoft Visual Studio\2022\*\MSBuild\Current\Bin\MSBuild.exe",
        "${env:ProgramFiles(x86)}\Microsoft Visual Studio\2022\*\MSBuild\Current\Bin\MSBuild.exe"
    )
    foreach ($c in $cand) {
        $hit = Get-ChildItem $c -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($hit) { $msbuild = $hit.FullName; break }
    }
}
if (-not $msbuild) { throw "找不到 MSBuild。请先装 VS2022 或 Build Tools 的 UWP 工作负载。" }
Write-Host "MSBuild: $msbuild" -ForegroundColor Cyan

# ── 2. 检查 makeappx ────────────────────────────────────────
$sdk = "${env:ProgramFiles(x86)}\Windows Kits\10\bin"
$makeappx = Get-ChildItem $sdk -Recurse -Filter makeappx.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } | Select-Object -First 1
if ($makeappx) { Write-Host "makeappx: $($makeappx.FullName)" -ForegroundColor Cyan }
else { Write-Host "警告：没找到 makeappx.exe，打包那步可能失败" -ForegroundColor Yellow }

# ── 3. 生成 ─────────────────────────────────────────────────
$cfg = if ($Release) { 'Release' } else { 'Debug' }
$proj = Join-Path $here 'SChat.Uwp.csproj'
Write-Host "`n构建 $cfg | $Platform" -ForegroundColor Green

& $msbuild $proj /restore /t:Build `
    /p:Configuration=$cfg /p:Platform=$Platform `
    /p:AppxBundle=Never /p:UapAppxPackageBuildMode=SideloadOnly `
    /p:AppxPackageSigningEnabled=false `
    /v:minimal /nologo

if ($LASTEXITCODE -ne 0) { throw "构建失败，退出码 $LASTEXITCODE" }

# ── 4. 找产物并签名 ─────────────────────────────────────────
$out = Join-Path $here "AppPackages"
$appx = Get-ChildItem $out -Recurse -Filter *.appx -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Desc | Select-Object -First 1
if (-not $appx) { throw "构建成功但没找到 .appx（检查 AppPackages 目录）" }

Write-Host "`n产物: $($appx.FullName) ($('{0:N0}' -f $appx.Length) 字节)" -ForegroundColor Green

$pfx = 'C:\Users\ASUS\SChatDev2.pfx'
if (-not (Test-Path $pfx)) { $pfx = Join-Path $here 'SChatDev2.pfx' }
$signtool = Get-ChildItem $sdk -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } | Select-Object -First 1

if ((Test-Path $pfx) -and $signtool) {
    Write-Host "签名..."
    & $signtool.FullName sign /fd SHA256 /a /f $pfx /p 'schat123' $appx.FullName
    if ($LASTEXITCODE -eq 0) { Write-Host "签名成功" -ForegroundColor Green }
    else { Write-Host "签名失败（可稍后手动处理）" -ForegroundColor Yellow }
} else {
    Write-Host "跳过签名：缺 pfx 或 signtool" -ForegroundColor Yellow
}

Write-Host "`n完成。安装方式：" -ForegroundColor Cyan
Write-Host "  PC   : 双击 Install.ps1（或 Add-AppxPackage -Path '$($appx.FullName)'）"
Write-Host "  手机 : 把 .appx 拷到「下载」，直接点它"

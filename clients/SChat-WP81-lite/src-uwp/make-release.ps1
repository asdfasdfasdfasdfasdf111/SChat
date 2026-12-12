<#
.SYNOPSIS
    SChat UWP 一键出包：构建 → 签名 → 收集到 Out 目录 → 可选推送到手机。
.EXAMPLE
    .\make-release.ps1
    .\make-release.ps1 -Push
    .\make-release.ps1 -Release -Platform x64
#>
[CmdletBinding()]
param(
    [ValidateSet('ARM','x64','x86','ARM64')][string]$Platform = 'ARM',
    [switch]$Release,
    [switch]$Push
)

[Console]::OutputEncoding = [Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Definition
$out  = Join-Path $here 'Out'
New-Item -ItemType Directory -Force -Path $out | Out-Null

# 1) 构建
& (Join-Path $here 'build-uwp.ps1') -Platform $Platform -Release:$Release

# 2) 找产物
$appx = Get-ChildItem (Join-Path $here 'AppPackages') -Recurse -Filter *.appx -EA SilentlyContinue |
        Sort-Object LastWriteTime -Desc | Select-Object -First 1
if (-not $appx) { throw "没找到构建产物" }

# 3) 收集到 Out
Copy-Item $appx.FullName (Join-Path $out 'SChat.appx') -Force
$cer = 'C:\Users\ASUS\SChatDev2.cer'
if (Test-Path $cer) { Copy-Item $cer (Join-Path $out 'SChatDev2.cer') -Force }
Copy-Item (Join-Path $here 'Install.ps1')      (Join-Path $out 'Install.ps1')      -Force
Copy-Item (Join-Path $here 'deploy-phone.ps1') (Join-Path $out 'deploy-phone.ps1') -Force

Write-Host "`n=== 交付目录: $out ===" -ForegroundColor Green
Get-ChildItem $out | ForEach-Object { "  {0,-22} {1,12:N0} 字节" -f $_.Name, $_.Length }

# 4) 推送手机
if ($Push) {
    Write-Host "`n推送到手机..." -ForegroundColor Cyan
    & (Join-Path $here 'deploy-phone.ps1') -Appx (Join-Path $out 'SChat.appx')
}

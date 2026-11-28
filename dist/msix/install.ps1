# SChat 安装脚本（MSIX）
#
# 用法：把 SChat.msix（和 SChat.cer，如果一起给了）放在同一个文件夹，然后：
#     powershell -ExecutionPolicy Bypass -File install.ps1
#
# 两条安装路径，按顺序自动尝试：
#   1. 开发者模式已开启 → 免签名安装（不需要证书、不需要管理员）
#   2. 否则导入随包的测试证书到「受信任人」再装（这一步需要管理员）
#
# 卸载：设置 → 应用 → SChat → 卸载；或 Remove-AppxPackage

$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$msix = Get-ChildItem $here -Filter *.msix | Select-Object -First 1
$cer  = Get-ChildItem $here -Filter *.cer  | Select-Object -First 1

if (-not $msix) { Write-Host "同目录下没有 .msix" -ForegroundColor Red; Read-Host "回车退出"; exit 1 }

Write-Host ("安装包: " + $msix.Name) -ForegroundColor Cyan

# ---- 1) 先试无签名安装（要求开发者模式） ----
try {
    Add-AppxPackage -Path $msix.FullName -AllowUnsigned -ErrorAction Stop
    Write-Host "安装完成（开发者模式免签名）。开始菜单里找 SChat。" -ForegroundColor Green
    Read-Host "回车退出"; exit 0
} catch {
    Write-Host ("免签名安装失败：" + $_.Exception.Message) -ForegroundColor DarkYellow
    Write-Host "可能是没开开发者模式。接下来尝试导入证书再装。" -ForegroundColor DarkYellow
}

# ---- 2) 导入证书 + 正常安装 ----
if (-not $cer) {
    Write-Host "同目录下没有 .cer，也没开开发者模式，装不了。" -ForegroundColor Red
    Write-Host "办法：设置 → 系统 → 开发者选项 → 打开「开发人员模式」，然后重跑本脚本。" -ForegroundColor Yellow
    Read-Host "回车退出"; exit 1
}

$isAdmin = ([Security.Principal.WindowsPrincipal] [Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Write-Host "导入证书需要管理员，正在提权重跑…" -ForegroundColor Yellow
    Start-Process powershell -Verb runas -ArgumentList @('-NoProfile','-ExecutionPolicy','Bypass','-File', $MyInvocation.MyCommand.Path)
    exit 0
}

try {
    $cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 $cer.FullName
    Import-Certificate -FilePath $cer.FullName -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople' | Out-Null
    Write-Host ("证书已导入受信任人：" + $cert.Subject) -ForegroundColor Green
} catch {
    Write-Host ("导入证书失败：" + $_.Exception.Message) -ForegroundColor Red
}

try {
    Add-AppxPackage -Path $msix.FullName -ErrorAction Stop
    Write-Host "安装完成。开始菜单里找 SChat。" -ForegroundColor Green
} catch {
    Write-Host ("安装失败：" + $_.Exception.Message) -ForegroundColor Red
}

Read-Host "回车退出"

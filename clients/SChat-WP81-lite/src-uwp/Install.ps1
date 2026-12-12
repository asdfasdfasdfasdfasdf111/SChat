<#
.SYNOPSIS
    SChat (UWP) 一键安装脚本。
.DESCRIPTION
    和 Coolapk-Lite 的做法一致：把 appx 及其依赖装进本机。
    区别是需要先信任我们自己的自签名证书（自签名 appx 必须这一步）。
    右键本文件 ->「使用 PowerShell 运行」。
#>
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Definition

Write-Host "=== SChat 安装程序 ===" -ForegroundColor Cyan

# 1) 找包
$appx = Get-ChildItem -Path $here -Filter *.appx -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $appx) {
    $appx = Get-ChildItem -Path $here -Filter *.appxbundle -ErrorAction SilentlyContinue | Select-Object -First 1
}
if (-not $appx) {
    Write-Host "当前目录下没有找到 .appx / .appxbundle" -ForegroundColor Red
    Read-Host "按回车退出"; exit 1
}
Write-Host ("找到安装包: {0} ({1:N0} 字节)" -f $appx.Name, $appx.Length)

# 2) 信任证书（自签名 appx 必需）
$cer = Get-ChildItem -Path $here -Filter *.cer -ErrorAction SilentlyContinue | Select-Object -First 1
if ($cer) {
    $isAdmin = ([Security.Principal.WindowsPrincipal] `
        [Security.Principal.WindowsIdentity]::GetCurrent()
      ).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

    if ($isAdmin) {
        Write-Host ("导入证书到「受信任的根证书颁发机构」: " + $cer.Name)
        Import-Certificate -FilePath $cer.FullName `
            -CertStoreLocation Cert:\LocalMachine\Root | Out-Null
        Write-Host "证书已信任" -ForegroundColor Green
    } else {
        Write-Host "需要管理员权限才能信任证书。" -ForegroundColor Yellow
        Write-Host "正在尝试弹出 UAC..." -ForegroundColor Yellow
        $p = Start-Process powershell -Verb RunAs -Wait -PassThru -ArgumentList @(
            '-NoProfile','-Command',
            ("Import-Certificate -FilePath '{0}' -CertStoreLocation Cert:\LocalMachine\Root" -f $cer.FullName)
        )
        if ($p.ExitCode -ne 0) {
            Write-Host "证书导入被取消，安装可能失败。" -ForegroundColor Yellow
        }
    }
} else {
    Write-Host "没有找到 .cer；如果设备已开启开发者模式可以继续。" -ForegroundColor Yellow
}

# 3) 装依赖（如果有）
$deps = Get-ChildItem -Path $here -Filter *.appx -Recurse -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match 'VCLibs|NET\.Native|Runtime' }
foreach ($d in $deps) {
    Write-Host ("安装依赖: " + $d.Name)
    try { Add-AppxPackage -Path $d.FullName -ErrorAction Stop } catch {
        Write-Host ("  跳过（可能已安装）: " + $_.Exception.Message) -ForegroundColor DarkGray
    }
}

# 4) 装主包
Write-Host "正在安装应用..."
try {
    Add-AppxPackage -Path $appx.FullName -ForceApplicationShutdown -ErrorAction Stop
    Write-Host "安装成功！" -ForegroundColor Green
} catch {
    Write-Host "安装失败：" -ForegroundColor Red
    Write-Host $_.Exception.Message -ForegroundColor Red
    Write-Host ""
    Write-Host "常见原因：" -ForegroundColor Yellow
    Write-Host "  1) 证书没被信任 —— 用管理员权限重跑本脚本"
    Write-Host "  2) 系统不允许侧载 —— 设置 > 更新和安全 > 开发者选项 > 旁加载"
    Write-Host "  3) 已装更高版本 —— 先卸载旧版"
}

Write-Host ""
Read-Host "按回车退出"

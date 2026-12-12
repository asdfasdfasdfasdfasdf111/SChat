<#
.SYNOPSIS
    把 SChat UWP 装到手机：传 appx + 证书到「下载」目录。
.DESCRIPTION
    W10M 原生支持 appx —— 把文件放进「下载」，在手机上先点 .cer 信任证书，
    再点 .appx 即可安装。不需要 ImMobile，也不需要刷机工具。
    MTP 对不认识的扩展名会静默丢弃，所以这里会逐个校验是否真的落地。
.NOTES
    需要手机用 USB 连上并且已解锁屏幕。
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Appx,
    [string]$Cer = 'C:\Users\ASUS\SChatDev2.cer'
)

[Console]::OutputEncoding = [Text.Encoding]::UTF8
$ErrorActionPreference = 'Stop'

if (-not (Test-Path $Appx)) { throw "找不到 appx: $Appx" }
Write-Host ("appx: {0:N0} 字节" -f (Get-Item $Appx).Length) -ForegroundColor Cyan
if (Test-Path $Cer) { Write-Host ("cer : {0:N0} 字节" -f (Get-Item $Cer).Length) -ForegroundColor Cyan }
else { Write-Host "警告：找不到证书 $Cer（若手机已信任可忽略）" -ForegroundColor Yellow }

# 连接手机
$shell = New-Object -ComObject Shell.Application
$phone = $shell.NameSpace(17).Items() | Where-Object { $_.Name -eq 'Windows phone' }
if (-not $phone) { throw "没检测到手机。请用 USB 连接、解锁屏幕、允许文件传输。" }

$dl = $null
try {
    $vol   = ($phone.GetFolder.Items()      | Where-Object { $_.Name -eq 'Phone'   }).GetFolder
    $data  = ($vol.Items()                  | Where-Object { $_.Name -eq 'Data'    }).GetFolder
    $users = ($data.Items()                 | Where-Object { $_.Name -eq 'Users'   }).GetFolder
    $pub   = ($users.Items()                | Where-Object { $_.Name -eq 'Public'  }).GetFolder
    $dl    = ($pub.Items()                  | Where-Object { $_.Name -eq 'Downloads' }).GetFolder
} catch { throw "无法打开手机「下载」目录：$($_.Exception.Message)" }
if (-not $dl) { throw "找不到 手机\Data\Users\Public\Downloads" }

function Push-One($path) {
    $name = Split-Path $path -Leaf
    Write-Host "推送 $name ..."
    $dl.CopyHere($path, 0x14)     # 0x14 = 是/否全部，不弹 UI
    for ($i = 0; $i -lt 20; $i++) {
        Start-Sleep -Milliseconds 800
        $hit = $dl.Items() | Where-Object { $_.Name -like "$name*" }
        if ($hit) {
            $sz = $hit.ExtendedProperty('System.Size')
            Write-Host ("  已落地: {0} ({1:N0} 字节)" -f $hit.Name, $sz) -ForegroundColor Green
            return $true
        }
    }
    Write-Host "  未确认落地（MTP 可能仍在刷新）" -ForegroundColor Yellow
    return $false
}

Push-One $Appx | Out-Null
if (Test-Path $Cer) { Push-One $Cer | Out-Null }

Write-Host "`n=== 手机上操作 ===" -ForegroundColor Cyan
Write-Host "1) 打开「文件」→「下载」，先点 SChatDev2.cer → 安装证书"
Write-Host "2) 再点 .appx → 「安装」，等进度完成"
Write-Host ""
Write-Host "若提示不允许安装：设置 → 更新和安全 → 开发者选项 → 选「旁加载」"

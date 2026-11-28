# SChat build bridge - Windows side
# Watches the server mailbox, downloads whatever the Mac puts there, and can send requests back.
param(
    [switch]$Watch,
    [string]$Say,
    [string]$OutDir = "$PSScriptRoot\inbox"
)
$ErrorActionPreference = "Continue"
$Base = "http://h-plus.gt.tc/touch.php?action=box&key=schat-setup-2026-10-21"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

function Box-Put([string]$name, [string]$text) {
    $bytes = [Text.Encoding]::UTF8.GetBytes($text)
    Invoke-WebRequest -Uri "$Base&op=put&name=$name" -Method POST -Body $bytes `
        -ContentType "application/octet-stream" -UseBasicParsing -TimeoutSec 20 | Out-Null
}
function Box-Get([string]$name) {
    try {
        $r = Invoke-WebRequest -Uri "$Base&op=get&name=$name&t=$([DateTime]::Now.Ticks)" `
            -UseBasicParsing -TimeoutSec 20
        return [Text.Encoding]::UTF8.GetString($r.Content)
    } catch { return "" }
}
function Box-Fetch([string]$name, [string]$dest) {
    try {
        Invoke-WebRequest -Uri "$Base&op=get&name=$name&t=$([DateTime]::Now.Ticks)" `
            -OutFile $dest -UseBasicParsing -TimeoutSec 120
        return $true
    } catch { return $false }
}

if ($Say) {
    Box-Put "req.txt" $Say
    Write-Host "[>] sent: $Say" -ForegroundColor Cyan
    exit 0
}

if ($Watch) {
    if (!(Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir | Out-Null }
    Box-Put "win_online.txt" "$env:COMPUTERNAME $([DateTime]::Now.ToString('yyyy-MM-dd HH:mm:ss'))"
    Write-Host "=== bridge running ===" -ForegroundColor Green
    Write-Host "mailbox : $Base"
    Write-Host "inbox   : $OutDir"
    Write-Host "send cmd: .\agent.ps1 -Say 'deploy'"
    Write-Host ""
    $last = ""
    while ($true) {
        $resp = Box-Get "resp.txt"
        if ($resp -and $resp -ne $last) {
            $last = $resp
            Write-Host ""
            Write-Host "--- from Mac ---" -ForegroundColor Yellow
            Write-Host $resp
            foreach ($line in ($resp -split "`n")) {
                if ($line -match '^FILE:\s*(\S+)') {
                    $name = $Matches[1]
                    $dest = Join-Path $OutDir $name
                    Write-Host "[v] downloading $name ..." -ForegroundColor Cyan
                    if (Box-Fetch $name $dest) {
                        Write-Host "[ok] saved to $dest" -ForegroundColor Green
                        if ($name -like "*.zip") {
                            $ex = Join-Path $OutDir ([IO.Path]::GetFileNameWithoutExtension($name))
                            if (Test-Path $ex) { Remove-Item $ex -Recurse -Force }
                            Expand-Archive -Path $dest -DestinationPath $ex -Force
                            Write-Host "[ok] extracted to $ex" -ForegroundColor Green
                            $bat = Join-Path $ex "build.cmd"
                            if (Test-Path $bat) {
                                Write-Host "[>] running build.cmd ..." -ForegroundColor Yellow
                                Push-Location $ex
                                cmd /c "build.cmd < nul"
                                Pop-Location
                            }
                        }
                    } else {
                        Write-Host "[X] download failed: $name" -ForegroundColor Red
                    }
                }
            }
        }
        Start-Sleep -Seconds 3
    }
}

Write-Host "SChat build bridge"
Write-Host ""
Write-Host "  .\agent.ps1 -Watch           listen and auto-download / auto-build"
Write-Host "  .\agent.ps1 -Say 'deploy'    ask the Mac for the latest source"
Write-Host "  .\agent.ps1 -Say 'status'    ask what the Mac has"

<#
  SChat WP8.1 XAP signing + verification helper.

  Prerequisites on this machine (already installed):
    - Windows Phone 8.1 SDK          C:\Program Files (x86)\Microsoft SDKs\Windows Phone\v8.1\
    - Windows SDK 10 signing tools   C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x86\
    - Microsoft Silverlight 5.1.50918.0  (provides xapauthenticodesip.dll - REQUIRED, see notes)
    - Code signing cert CN=SChatDev  thumbprint 88DD174CF034AC77231EDF93DF2EF3895B66C35C
    - PFX C:\Users\ASUS\SChatDev.pfx password schat123

  Usage:
    powershell -NoProfile -ExecutionPolicy Bypass -File C:\Users\ASUS\schatsign\sign-xap.ps1
    powershell ... -File ...\sign-xap.ps1 -Xap D:\foo.xap
#>
param(
  [string]$Xap      = 'C:\Users\ASUS\Downloads\SChat-WP81.xap',
  [string]$Pfx      = 'C:\Users\ASUS\SChatDev.pfx',
  [string]$Password = 'schat123',
  [string]$SdkBin   = 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.26100.0\x86'
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$XapSignTool = 'C:\Program Files (x86)\Microsoft SDKs\Windows Phone\v8.1\Tools\XapSignTool\XapSignTool.exe'

Write-Output "=== preflight ==="
if (-not (Test-Path 'C:\Program Files (x86)\Microsoft Silverlight\xapauthenticodesip.dll')) {
  Write-Output "MISSING Silverlight: signtool cannot sign .xap without its Authenticode SIP."
  Write-Output "Without it you get: SignTool Error: This file format cannot be signed because it is not recognized."
  exit 2
}
# Modern signtool requires /fd; put the official SDK signtool first on PATH.
$env:PATH = $SdkBin + ';' + $env:PATH
Write-Output ("signtool : {0}" -f (Get-Command signtool.exe).Source)
Write-Output ("input    : {0} B  sha256 {1}" -f (Get-Item $Xap).Length, (Get-FileHash $Xap -Algorithm SHA256).Hash)

$bak = [IO.Path]::ChangeExtension($Xap, '.unsigned.xap')
if (-not (Test-Path $bak)) { Copy-Item $Xap $bak; Write-Output "backup   : $bak" } else { Write-Output "backup   : $bak (exists)" }

Write-Output "`n=== sign (XapSignTool sign /v /f /p /fd sha256) ==="
& $XapSignTool sign /v /f $Pfx /p $Password /fd sha256 $Xap
$signExit = $LASTEXITCODE

Write-Output "`n=== result ==="
$fi = Get-Item $Xap
Write-Output ("signed   : {0} B  sha256 {1}" -f $fi.Length, (Get-FileHash $Xap -Algorithm SHA256).Hash)

Write-Output "`n=== verify (XapSignTool verify /v /pa) ==="
# NOTE: XapSignTool options (/v, /TempDir, /SignTool, /k) must come BEFORE SignTool options (/pa).
& $XapSignTool verify /v /pa $Xap
$verifyExit = $LASTEXITCODE
Write-Output ("verify exit code: {0}" -f $verifyExit)
Write-Output "A self-signed cert reports 'root certificate which is not trusted' until the cert is"
Write-Output "added to Trusted Root + Trusted Publisher. The signature itself is present either way."

Get-AuthenticodeSignature -LiteralPath $Xap |
  Select-Object Status,StatusMessage,@{n='Signer';e={$_.SignerCertificate.Subject}},@{n='Thumbprint';e={$_.SignerCertificate.Thumbprint}} |
  Format-List

if ($signExit -ne 0) { exit $signExit }

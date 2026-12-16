#requires -Version 5.1
<#
  在 GitHub Actions 的 windows-2022 机器上编 SChat W10M（UWP）的 appx。
  就是本地 Win11 那套 build-win11.ps1 的「CI 版」：路径全相对，签名证书可注入。

  用法：  pwsh -File clients/SChat-W10M/build-github.ps1

  可选环境变量（GitHub Secrets）：
    UWP_PFX_B64        Base64 的 .pfx（和手机已信任的那张同一个证书 → 能覆盖升级）
    UWP_PFX_PASSWORD   pfx 的密码（默认 schat123）
  没给 UWP_PFX_B64 时会现生成一张自签证书（CN=SChatDev），并导出 out\SChatDev.cer，
  手机装包前要先「点 cer → 安装证书」（受信任的根）。

  产物：out\SChat-W10M.appx、out\release.json（code / name / size / sha256）
#>
param(
    [string]$Configuration = 'Debug',
    [string]$Platform = 'ARM'
)
$ErrorActionPreference = 'Continue'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
function L($m) { Write-Host ("[{0}] {1}" -f (Get-Date).ToString('HH:mm:ss'), $m) }

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$proj = Join-Path $root 'src\SChat.W10M\SChat.W10M.csproj'
$out  = Join-Path $root 'out'
if (-not (Test-Path $proj)) { L ("PROJECT_NOT_FOUND " + $proj); exit 2 }
New-Item -ItemType Directory -Path $out -Force | Out-Null

# ── 找 MSBuild ──────────────────────────────────────────────
$msb = $null
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (Test-Path $vswhere) {
    $msb = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
}
if (-not $msb) { L 'MSBUILD_NOT_FOUND'; exit 3 }
L ("MSBUILD=" + $msb)

# ── 构建 ────────────────────────────────────────────────────
L ("BUILD_START " + $Configuration + "/" + $Platform)
& $msb $proj /restore /t:Build `
    /p:Configuration=$Configuration /p:Platform=$Platform `
    /p:AppxBundle=Never /p:UapAppxPackageBuildMode=SideloadOnly `
    /p:AppxPackageSigningEnabled=false /p:GenerateAppxPackageOnBuild=true `
    /v:minimal /nologo 2>&1 | ForEach-Object { Write-Host $_ }
$code = $LASTEXITCODE
L ("BUILD_EXIT=" + $code)
if ($code -ne 0) { exit 4 }

# ── 找产物 ──────────────────────────────────────────────────
$appx = Get-ChildItem -Path (Split-Path -Parent $proj) -Recurse -Filter *.appx -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $appx) { L 'APPX_NOT_FOUND'; exit 5 }
L ("APPX=" + $appx.FullName + " SIZE=" + $appx.Length)

# ── 签名 ────────────────────────────────────────────────────
$signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } | Select-Object -First 1
$pfx = Join-Path $out 'SChatDev.pfx'
$pwd = $env:UWP_PFX_PASSWORD
if ($env:UWP_PFX_B64) {
    [IO.File]::WriteAllBytes($pfx, [Convert]::FromBase64String($env:UWP_PFX_B64))
    L 'SIGN: 用 Secrets 里的证书（UWP_PFX_B64）'
} else {
    L 'SIGN: 没给 UWP_PFX_B64 → 现生成自签证书 CN=SChatDev（手机装包前要装 out\SChatDev.cer）'
    $cert = New-SelfSignedCertificate -Type Custom -Subject 'CN=SChatDev' -KeyUsage DigitalSignature `
        -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3','2.5.29.19={text}') `
        -FriendlyName 'SChat Dev' -CertStoreLocation 'Cert:\CurrentUser\My' -NotAfter (Get-Date).AddYears(3)
    $pwd = 'schat123'
    Export-PfxCertificate -Cert $cert -FilePath $pfx -Password (ConvertTo-SecureString -String $pwd -Force -AsPlainText) | Out-Null
    Export-Certificate -Cert $cert -FilePath (Join-Path $out 'SChatDev.cer') | Out-Null
}
if (-not $pwd) { $pwd = 'schat123' }
if ($signtool) {
    & $signtool.FullName sign /fd SHA256 /f $pfx /p $pwd $appx.FullName 2>&1 | ForEach-Object { Write-Host $_ }
    L ("SIGN_EXIT=" + $LASTEXITCODE)
} else { L 'SIGNTOOL_NOT_FOUND' }

$dest = Join-Path $out 'SChat-W10M.appx'
Copy-Item $appx.FullName $dest -Force
$len = (Get-Item $dest).Length
$sha = (Get-FileHash $dest -Algorithm SHA256).Hash.ToLower()
L ("OUT=" + $dest + " SIZE=" + $len)
L ("SHA256=" + $sha)

# ── 版本 → 发布用的 code（major*10000 + minor*100 + build）──
try {
    [xml]$mf = Get-Content (Join-Path $root 'src\SChat.W10M\Package.appxmanifest')
    $v = @($mf.Package.Identity.Version.Split('.'))
    $code2 = ([int]$v[0] * 10000) + ([int]$v[1] * 100) + [int]$v[2]
    $name = "UWP " + $v[0] + "." + $v[1] + "." + $v[2]
    $json = @{ code = $code2; name = $name; size = $len; sha256 = $sha } | ConvertTo-Json -Compress
    Set-Content -Path (Join-Path $out 'release.json') -Value $json -Encoding UTF8
    L ("CODE=" + $code2 + " NAME=" + $name)
} catch { L ("VERSION_ERR " + $_.Exception.Message) }

L 'RESULT_OK'

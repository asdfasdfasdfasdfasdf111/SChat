<#
  SChat · Windows Phone 8.1 Silverlight 打包脚本（产出 SChat.xap）

  前置条件（缺一不可）：
    1. Windows 10/11 x64 机器
    2. Visual Studio 2015（或 2013 Update 4+），勾选 "Windows Phone 8.1 SDK"
       下载：https://go.microsoft.com/fwlink/?LinkId=517175 （Windows Phone SDK 8.1）
       注意：VS2019/VS2022 打不开这个工程，必须用 2013/2015
    3. 本仓库代码

  用法（在仓库根目录的 PowerShell 里）：
    .\build-xap.ps1                # 出 Release/ARM
    .\build-xap.ps1 -Platform x86  # 出模拟器用包

  产物：
    clients\SChat-WP81\SChat.WP81\bin\ARM\Release\SChat.xap
#>
param(
  [ValidateSet('ARM','x86')] [string]$Platform = 'ARM',
  [ValidateSet('Release','Debug')] [string]$Configuration = 'Release'
)
$ErrorActionPreference = 'Stop'
$proj = Join-Path $PSScriptRoot 'clients\SChat-WP81\SChat.WP81\SChat.WP81.csproj'
if (-not (Test-Path $proj)) { throw "找不到工程：$proj" }

# 找 MSBuild：优先 VS2015，其次 VS2013（路径写死比 vswhere 稳，这两代 IDE 不会被 vswhere 正确识别成 UWP 工具链）
$cands = @(
  "C:\Program Files (x86)\MSBuild\14.0\Bin\MSBuild.exe",
  "C:\Program Files (x86)\MSBuild\12.0\Bin\MSBuild.exe"
) | Where-Object { Test-Path $_ }
if (-not $cands) { throw "没找到 MSBuild 12.0/14.0 —— 请先装 Visual Studio 2013 Update 4 或 2015" }
$msbuild = $cands[0]
Write-Host "MSBuild: $msbuild"

# 校验 WP8.1 SDK 是否在
$targets = "C:\Program Files (x86)\MSBuild\Microsoft\Silverlight for Phone\v8.1\Microsoft.Silverlight.CSharp.targets"
if (-not (Test-Path $targets)) {
  throw "缺少 Windows Phone SDK 8.1（找不到 $targets）。装完 SDK 再跑本脚本。"
}

& $msbuild $proj /t:Rebuild /p:Configuration=$Configuration /p:Platform=$Platform /v:minimal
if ($LASTEXITCODE -ne 0) { throw "编译失败（退出码 $LASTEXITCODE），看上面的报错" }

$xap = Join-Path $PSScriptRoot "clients\SChat-WP81\SChat.WP81\bin\$Platform\$Configuration\SChat.xap"
if (-not (Test-Path $xap)) { throw "没生成 XAP：$xap" }
$len = (Get-Item $xap).Length
$sha = (Get-FileHash $xap -Algorithm SHA256).Hash.ToLower()
Copy-Item $xap (Join-Path $PSScriptRoot "SChat-xap-$Platform.zip") -Force
Write-Host ""
Write-Host "✅ 打包完成"
Write-Host "   $xap  ($([math]::Round($len/1KB,1)) KB)"
Write-Host "   sha256 = $sha"
Write-Host ""
Write-Host "装机（手机已开开发者模式）："
Write-Host "   1) 装 Windows Phone 8.1 Application Deployment（随 SDK 一起装好）"
Write-Host "   2) 数据线连手机，选「部署 XAP」，选上面这个文件"
Write-Host "   或走设备门户：http://<手机IP>/  → 应用部署 → 上传 XAP"

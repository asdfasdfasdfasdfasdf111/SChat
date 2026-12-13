<#
  UWP 出包脚本（在 Win11 编译机上跑）
  ---------------------------------------------------------------
  输入：C:\Users\ASUS\uwpsrc.tgz（Mac 侧 tar 出来的源码，含 Package.appxmanifest）
  输出：C:\Users\ASUS\SChat<code>.appx（已签名）

  code 从 Package.appxmanifest 的 Version 算：major*10000 + minor*100 + build
  例：9.6.2.0 -> 90602

  为什么放在仓库里：这套流程以前只存在于 /tmp 的临时脚本里，
  一次 /tmp 清理就全部丢失，只能凭记忆重写。脚本属于工程资产，不是临时文件。
#>
$ErrorActionPreference = 'Stop'
$Root   = 'C:\Users\ASUS'
# 每次用全新目录：macOS 的 ._* 文件在 NTFS 上非法、PowerShell 删不掉，
# 复用同名目录会残留旧文件（甚至导致重复定义编译错误）。
# 用时间戳目录，天然干净；旧目录以后再清。
$SrcDir = Join-Path $Root ("uwpsrc_" + (Get-Date -Format 'MMddHHmmss'))
$Tgz    = Join-Path $Root 'uwpsrc.tgz'
$Pfx    = Join-Path $Root 'SChatDev2.pfx'
$PfxPwd = 'schat123'

function Fail($m) { Write-Output ("FAIL " + $m); exit 1 }
function Log($m)  { Write-Output $m }

# ---- 1) 解包源码（每次全量覆盖，避免残留旧文件混进编译）----
if (-not (Test-Path $Tgz)) { Fail "缺少 $Tgz" }
# macOS 的 tar 会带 ._* AppleDouble 文件，PowerShell 的 Remove-Item 删不掉
# （文件名在 NTFS 上非法），改用 cmd 的 rd 才能真正清干净。
if (Test-Path $SrcDir) { & cmd /c ("rd /s /q " + [char]34 + $SrcDir + [char]34) 2>$null }
if (-not (Test-Path $SrcDir)) { New-Item -ItemType Directory -Force -Path $SrcDir | Out-Null }
New-Item -ItemType Directory -Force -Path $SrcDir | Out-Null
& tar -xzf $Tgz -C $SrcDir
if ($LASTEXITCODE -ne 0) { Fail "解包失败" }

$proj  = Join-Path $SrcDir 'SChat.Uwp.csproj'
$manif = Join-Path $SrcDir 'Package.appxmanifest'
if (-not (Test-Path $proj))  { Fail "缺少 SChat.Uwp.csproj" }
if (-not (Test-Path $manif)) { Fail "缺少 Package.appxmanifest" }

# ---- 2) 从 manifest 读版本，算 code ----
# 不用 [xml] 强转：appxmanifest 带命名空间，Get-Content 还返回 string[]，
# 强转会报"名称不能以 # 字符开头"这种与真实原因无关的错。
# 直接正则取 Identity 上的 Version，最稳。
$raw = Get-Content $manif -Raw -Encoding UTF8
$m = [regex]::Match($raw, '<Identity[^>]*Version="([0-9]+\.[0-9]+\.[0-9]+\.[0-9]+)"')
if (-not $m.Success) { Fail "Package.appxmanifest 里没找到 Identity Version" }
$ver = $m.Groups[1].Value
$p = $ver.Split('.')
$code = [int]$p[0] * 10000 + [int]$p[1] * 100 + [int]$p[2]
Log ("VERSION $ver CODE $code")

# ---- 3) 找 MSBuild ----
$msb = @(
  'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\MSBuild.exe',
  'C:\Program Files\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\MSBuild.exe',
  'C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe'
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $msb) { Fail "找不到 MSBuild.exe" }
Log ("MSBUILD " + $msb)

# ---- 4) restore + build（ARM / Release / 不自动签名，稍后自己签）----
# UseDotNetNativeToolchain=false 是**必须**的：
# .NET Native 的 ILTransform 在这个工程上稳定崩
#   "Internal compiler error: 值对于 UInt32 太大或太小"
# 关掉之后 appx 约 7.68MB，带散装 System.*.dll —— 这是有意的形态，不是问题。
# Configuration 必须用 Debug：历史产物目录一直是
# SChat.Uwp_<ver>_ARM_Debug_Test，且 Release 产物比它少一个
# Microsoft.UI.Xaml.Markup.winmd（全局样式走 XamlReader.Load，缺了会让
# Button/TextBox 退回 UWP 默认观感 —— 观感是这个项目的最高优先级）。
# 不是"Debug 更保险"，而是"要和一直发出去的那个包保持同一套构建参数"。
& $msb $proj /restore /p:Configuration=Debug /p:Platform=ARM `
  /p:AppxBundle=Never /p:AppxPackageSigningEnabled=false `
  /p:UseDotNetNativeToolchain=false `
  /p:GenerateAppxPackageOnBuild=true /p:UapAppxPackageBuildMode=SideloadOnly /v:minimal
if ($LASTEXITCODE -ne 0) { Fail "BUILD=$LASTEXITCODE" }
Log "BUILD=0"

# ---- 5) 找产物（AppPackages 下最新的 appx）----
$appx = Get-ChildItem (Join-Path $SrcDir 'AppPackages') -Recurse -Filter *.appx -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $appx) { Fail "没找到 appx 产物" }
Log ("RAW " + $appx.FullName + " " + $appx.Length)

# ---- 6) 签名（/fd 必须给，否则现代 signtool 直接报错）----
$signtool = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } | Select-Object -First 1
if (-not $signtool) { Fail "找不到 signtool.exe" }
$msix = Join-Path $Root ("SChat{0}.appx" -f $code)
Copy-Item $appx.FullName $msix -Force
& $signtool.FullName sign /fd SHA256 /a /f $Pfx /p $PfxPwd $msix
if ($LASTEXITCODE -ne 0) { Fail "SIGN=$LASTEXITCODE" }
Log "SIGNED"

$f = Get-Item $msix
Log ("APPX " + $f.FullName + " " + $f.Length)
Write-Output ("RESULT_OK code=" + $code + " size=" + $f.Length)

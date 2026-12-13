# AOT 打包：绕过 MSBuild 的 MakeAppx 步骤
# 起因：ILC 产物目录 bin\ARM\Release\ilc 自带的 AppxManifest.xml 是**中间件清单**
# （含 xmlns:build），MakeAppx 直接拒收 0x80080204。
# 做法：把 ilc 产物复制到干净 staging，用**源 Package.appxmanifest** 当 AppxManifest.xml，
# 清掉调试/recipe 之类不该进包的中间文件，再 makeappx + signtool。
param([string]$Src, [string]$Out, [string]$Pfx='C:\Users\ASUS\SChatDev2.pfx', [string]$PfxPwd='schat123')
# 不传 -Src 时自动取最新的 aot_* 构建目录
if (-not $Src) {
  $Src = (Get-ChildItem 'C:\Users\ASUS' -Directory -Filter 'aot_*' | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
}
if (-not $Out) { $Out = Join-Path $Src 'SChat-AOT.appx' }
Write-Output ('SRC=' + $Src)
$ErrorActionPreference='Stop'
$ilc = Join-Path $Src 'bin\ARM\Release\ilc'
if (-not (Test-Path $ilc)) { Write-Output ('FAIL 没有 ilc 输出: ' + $ilc); exit 1 }
$stage = Join-Path $Src 'stage'
if (Test-Path $stage) { & cmd /c ('rd /s /q "' + $stage + '"') 2>$null }
Copy-Item $ilc $stage -Recurse -Force
# 用「生成后」的清单（bin\ARM\Release\AppxManifest.xml，命名空间已规范化）；
# 源 Package.appxmanifest 直接拿去打包会被 schema 拒绝：
#   Dependencies 里 TargetDeviceFamily 不被接受（那是未规范化状态）。
$genMf = Join-Path $Src 'bin\ARM\Release\AppxManifest.xml'
if (Test-Path $genMf) {
  Copy-Item $genMf (Join-Path $stage 'AppxManifest.xml') -Force
  Write-Output 'MANIFEST=generated'
} else {
  Copy-Item (Join-Path $Src 'Package.appxmanifest') (Join-Path $stage 'AppxManifest.xml') -Force
  Write-Output 'MANIFEST=source'
}
Get-ChildItem $stage -Filter '*.appxrecipe' -Recurse | Remove-Item -Force -ErrorAction SilentlyContinue
Get-ChildItem $stage -Filter 'DotNetNative.debugger-services-def.json' -Recurse | Remove-Item -Force -ErrorAction SilentlyContinue
$mk = 'C:\Program Files (x86)\Windows Kits\10\bin\10.0.22621.0\x64\makeappx.exe'
& $mk pack /d $stage /p $Out /o
if ($LASTEXITCODE -ne 0) { Write-Output ('FAIL makeappx=' + $LASTEXITCODE); exit 1 }
$st = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Recurse -Filter signtool.exe |
       Where-Object { $_.FullName -match '\\x64\\' } | Select-Object -First 1
& $st.FullName sign /fd SHA256 /a /f $Pfx /p $PfxPwd $Out
if ($LASTEXITCODE -ne 0) { Write-Output ('FAIL sign=' + $LASTEXITCODE); exit 1 }
$f = Get-Item $Out
Write-Output ('OK ' + $f.FullName + ' ' + $f.Length)

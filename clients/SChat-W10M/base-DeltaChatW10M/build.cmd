@echo off
rem Builds the appx package. Default is what a phone needs: Release ARM, .NET Native.
rem
rem   build.cmd                -> Release ARM   (Windows 10 Mobile)
rem   build.cmd Debug x86      -> Debug x86     (desktop, for a quick look)
rem
setlocal
set CONFIG=%1
set PLATFORM=%2
if "%CONFIG%"=="" set CONFIG=Release
if "%PLATFORM%"=="" set PLATFORM=ARM

set MSBUILD=
for %%E in (Enterprise Professional Community BuildTools) do (
  if exist "%ProgramFiles%\Microsoft Visual Studio\2022\%%E\MSBuild\Current\Bin\MSBuild.exe" (
    set "MSBUILD=%ProgramFiles%\Microsoft Visual Studio\2022\%%E\MSBuild\Current\Bin\MSBuild.exe"
  )
)
if not defined MSBUILD (
  echo Could not find MSBuild. Visual Studio 2022 with the
  echo "Universal Windows Platform development" workload is needed.
  exit /b 1
)

rem The app's mark, drawn once into the PNGs the manifest wants.
if not exist "%~dp0src\DeltaChat.W10M\Assets\StoreLogo.png" (
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\make-assets.ps1" || exit /b 1
)

rem A self-signed certificate to sign the package with, if there is not one already.
if not exist "%~dp0src\DeltaChat.W10M\DeltaChat.W10M_TemporaryKey.pfx" (
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\make-cert.ps1" || exit /b 1
)

rem Bump the patch (third) version digit so every build has a fresh version. Set
rem NOBUMP=1 to build without changing the version.
if not "%NOBUMP%"=="1" (
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\bump-version.ps1" || exit /b 1
)

"%MSBUILD%" "%~dp0DeltaChat.W10M.sln" -t:Restore -p:Configuration=%CONFIG% -p:Platform=%PLATFORM% -v:m -nologo || exit /b 1
"%MSBUILD%" "%~dp0DeltaChat.W10M.sln" -t:Build   -p:Configuration=%CONFIG% -p:Platform=%PLATFORM% -p:AppxBundle=Never -p:UapAppxPackageBuildMode=SideloadOnly -v:m -nologo || exit /b 1

echo.
echo Package is under %~dp0src\DeltaChat.W10M\AppPackages\
exit /b 0

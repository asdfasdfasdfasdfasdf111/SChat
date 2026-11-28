@echo off
setlocal
cd /d "%~dp0"
set LOG=%~dp0build.log
echo === SChat Windows 7 build (net48 / WPF) === > "%LOG%"

where dotnet >> "%LOG%" 2>&1
if errorlevel 1 (
  echo [X] 找不到 dotnet，请装 .NET SDK（8.x 即可，能编 net48）
  pause & exit /b 1
)

echo [1/2] 还原...
dotnet restore SChat.Win7.csproj >> "%LOG%" 2>&1
if errorlevel 1 ( echo [X] restore 失败，看 build.log & pause & exit /b 1 )

echo [2/2] 编译...
dotnet build SChat.Win7.csproj -c Release >> "%LOG%" 2>&1
if errorlevel 1 ( echo [X] build 失败，看 build.log & pause & exit /b 1 )

echo.
echo 产物：%~dp0bin\Release\net48\SChat7.exe
start "" "%~dp0bin\Release\net48"
pause

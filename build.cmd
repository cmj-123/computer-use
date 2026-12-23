@echo off
setlocal
pushd "%~dp0"
if /I "%~1"=="test" (
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" -Test
) else (
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1"
)
set "RESULT=%errorlevel%"
popd
exit /b %RESULT%

@echo off
setlocal
pushd "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0create-shortcut.ps1"
set "RESULT=%errorlevel%"
popd
exit /b %RESULT%

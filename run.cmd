@echo off
setlocal
pushd "%~dp0"
call build.cmd
if errorlevel 1 (
  popd
  exit /b 1
)
start "" "%~dp0.build\ComputerUse.exe"
popd

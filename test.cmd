@echo off
setlocal
pushd "%~dp0"
call build.cmd test
if errorlevel 1 (
  popd
  exit /b 1
)
".build\Tests.exe" %*
set "RESULT=%errorlevel%"
popd
exit /b %RESULT%

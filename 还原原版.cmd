@echo off
setlocal
cd /d "%~dp0"
if not exist "NRFTW-ZH.exe" call build.cmd
if not exist "NRFTW-ZH.exe" (
  echo Build failed. Please download the release ZIP.
  pause
  exit /b 1
)
"NRFTW-ZH.exe" restore %*
set "rc=%errorlevel%"
pause
exit /b %rc%

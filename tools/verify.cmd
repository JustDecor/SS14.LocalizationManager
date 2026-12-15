@echo off
rem Restore, build and test the solution. Report: VERIFY-REPORT.txt
setlocal
cd /d "%~dp0.."
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0verify.ps1"
set "CODE=%ERRORLEVEL%"
echo.
if "%CODE%"=="0" (
  echo VERIFY: SUCCESS - report saved to VERIFY-REPORT.txt
) else (
  echo VERIFY: FAILED - see VERIFY-REPORT.txt
)
pause >nul
exit /b %CODE%

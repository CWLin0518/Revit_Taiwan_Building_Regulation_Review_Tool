@echo off
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install-revit.ps1" -RevitVersion 2027 -WaitForRevit
echo.
echo Exit code: %ERRORLEVEL%
pause

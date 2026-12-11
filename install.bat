@echo off
rem Cai dat: install.bat          Go cai dat: install.bat -Uninstall
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" %*

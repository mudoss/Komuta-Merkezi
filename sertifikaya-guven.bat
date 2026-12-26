@echo off
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "installer\sign.ps1" -Trust
if errorlevel 1 (echo Sertifika eklenemedi.) else (echo Sertifika eklendi.)
pause

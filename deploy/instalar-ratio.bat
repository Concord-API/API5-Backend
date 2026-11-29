@echo off
setlocal
net session >nul 2>&1
if errorlevel 1 (
    echo Pedindo permissao de administrador...
    if "%~1"=="" (
        powershell.exe -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    ) else (
        powershell.exe -NoProfile -Command "Start-Process -FilePath '%~f0' -ArgumentList '%*' -Verb RunAs"
    )
    exit /b
)
title Ratio - instalacao
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0instalar-ratio.ps1" %*
set RC=%errorlevel%
echo.
pause
exit /b %RC%

@echo off
setlocal
if "%~1"=="" (
    echo Uso: enviar-ratio.bat ^<destino^> [versao]
    echo.
    echo   destino  pasta na maquina de producao que vai receber os arquivos
    echo            outra maquina:      \\^<servidor^>\ratio-entrada
    echo            a propria maquina:  D:\ratio-entrada
    echo   versao   opcional, ex.: v1.1.0 ^(padrao: a mais nova desta pasta^)
    exit /b 1
)
if "%~2"=="" (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0enviar-ratio.ps1" -Destino "%~1"
) else (
    powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0enviar-ratio.ps1" -Destino "%~1" -Versao "%~2"
)
exit /b %errorlevel%

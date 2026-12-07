@echo off
title Reiniciando Lector F9 Antigravity
echo ====================================================
echo  Cerrando instancia actual de AntigravityF9...
echo ====================================================
taskkill /F /IM AntigravityF9.exe >nul 2>&1
ping -n 2 127.0.0.1 >nul

echo Iniciando nueva instancia de AntigravityF9 fuera de Job Objects...
powershell -NoProfile -Command "Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{ CommandLine = 'D:\PROYECTOS IA\TEXTOaVoz\AntigravityF9.exe' } | Out-Null"

echo.
echo [OK] Lector F9 reiniciado correctamente.
echo Ya puedes presionar F9 para escuchar la ultima respuesta.
ping -n 3 127.0.0.1 >nul

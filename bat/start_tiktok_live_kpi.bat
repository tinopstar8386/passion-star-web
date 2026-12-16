@echo off
title Passion Star - TikTok LIVE KPI - Backstage Sync
cd /d "%~dp0.."

where node >nul 2>&1
if errorlevel 1 (
    echo [LOI] Khong tim thay Node.js tren may! Vui long cai Node.js truoc.
    pause
    exit /b 1
)

echo [INFO] Kiem tra Passion Star Local Server tren cong 3000...
curl.exe -sf --noproxy "*" --connect-timeout 1 --max-time 2 "http://127.0.0.1:3000/api/backstage/status" >nul 2>&1
if not errorlevel 1 (
    echo [OK] Local Server Backstage Sync da dang chay san!
    goto OPEN_PAGE
)

echo [INFO] Dang khoi dong Local Server (server\server.mjs)...
start "Passion Star Local Server" /D "%~dp0.." /MIN cmd /k node server\server.mjs

set WAIT_TRY=0
:WAIT_LOOP
set /a WAIT_TRY+=1
timeout /t 1 /nobreak >nul
curl.exe -sf --noproxy "*" --connect-timeout 1 --max-time 2 "http://127.0.0.1:3000/api/backstage/status" >nul 2>&1
if not errorlevel 1 (
    echo [OK] Local Server da san sang!
    goto OPEN_PAGE
)
if %WAIT_TRY% LSS 8 goto WAIT_LOOP

echo [CANH BAO] Server khoi dong cham hoac cong 3000 dang ban. Hay kiem tra cua so "Passion Star Local Server".
pause
exit /b 1

:OPEN_PAGE
echo [OK] Dang mo TikTok LIVE KPI...
start "" "http://127.0.0.1:3000/tiktok-live-kpi.html"
exit /b 0

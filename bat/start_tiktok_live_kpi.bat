@echo off
title Passion Star - TikTok LIVE KPI & Backstage Sync
cd /d "%~dp0.."

echo [INFO] Kiem tra Passion Star Local Server tren cong 3000...
powershell -NoProfile -Command "try { $r = Invoke-WebRequest -UseBasicParsing -Uri 'http://127.0.0.1:3000/api/backstage/status' -TimeoutSec 2; if ($r.StatusCode -eq 200) { exit 0 } else { exit 1 } } catch { exit 1 }"
if %errorlevel%==0 (
    echo [OK] Local Server da dang chay san!
) else (
    echo [INFO] Dang khoi dong Local Server (server/server.mjs)...
    start "Passion Star Local Server" /MIN cmd /c "node server\server.mjs"
    timeout /t 2 /nobreak >nul
)

echo [OK] Dang mo TikTok LIVE KPI...
start "" "http://127.0.0.1:3000/tiktok-live-kpi.html"

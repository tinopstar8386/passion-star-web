@echo off
title GiftFX Local Server (OBS / TikTok LIVE Studio)
color 0B
cd /d "%~dp0.."
cls
echo ==============================================================================
echo                 GIFTFX - LOCAL OVERLAY SERVER (OBS / TTU)
echo ==============================================================================
echo.
echo  - Bang dieu khien (Chrome) : http://localhost:3456/GiftFX.html
echo  - Link Overlay (OBS / TTU) : http://localhost:3456/GiftFX.html?mode=overlay
echo.
echo Dang khoi dong may chu noi bo...
echo.

start "" "http://localhost:3456/GiftFX.html"

if exist "%APPDATA%\Antigravity\bin\agy-node.cmd" (
    call "%APPDATA%\Antigravity\bin\agy-node.cmd" server\giftfx_server.mjs
    goto :done
)
where node >nul 2>&1
if %errorlevel%==0 (
    node server\giftfx_server.mjs
    goto :done
)
if exist "%LOCALAPPDATA%\Programs\antigravity\Antigravity.exe" (
    set "ELECTRON_RUN_AS_NODE=1"
    "%LOCALAPPDATA%\Programs\antigravity\Antigravity.exe" server\giftfx_server.mjs
    goto :done
)
if exist "%ProgramFiles%\nodejs\node.exe" (
    "%ProgramFiles%\nodejs\node.exe" server\giftfx_server.mjs
    goto :done
)
if exist "%ProgramFiles%\Adobe\Adobe Creative Cloud Experience\libs\node.exe" (
    "%ProgramFiles%\Adobe\Adobe Creative Cloud Experience\libs\node.exe" server\giftfx_server.mjs
    goto :done
)
if exist "%CommonProgramFiles%\Adobe\Creative Cloud Libraries\libs\node.exe" (
    "%CommonProgramFiles%\Adobe\Creative Cloud Libraries\libs\node.exe" server\giftfx_server.mjs
    goto :done
)
echo [LOI] Khong tim thay Node.js hoac Antigravity tren may nay!

:done
pause

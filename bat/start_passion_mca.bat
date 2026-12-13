@echo off
title PassionStar MCA v2.1 - TikTok LIVE & Backstage
cd /d "%~dp0.."

if not exist "PassionStarMCA\PassionStarMCA.exe" (
    if exist "PassionStarMCA.zip" (
        echo [INFO] Dang giai nen PassionStarMCA.zip vao thu muc PassionStarMCA...
        powershell -NoProfile -Command "Expand-Archive -Path 'PassionStarMCA.zip' -DestinationPath 'PassionStarMCA' -Force"
    ) else (
        echo [LOI] Khong tim thay PassionStarMCA\PassionStarMCA.exe hoac PassionStarMCA.zip!
        pause
        exit /b 1
    )
)

if not exist "PassionStarMCA\PassionStarMCA.exe" (
    echo [LOI] Giai nen that bai, khong tim thay PassionStarMCA\PassionStarMCA.exe!
    pause
    exit /b 1
)

echo [OK] Dang khoi dong PassionStar MCA v2.1 (Server: http://127.0.0.1:5888)...
start "" /D "%~dp0..\PassionStarMCA" "PassionStarMCA.exe"

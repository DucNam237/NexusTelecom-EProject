@echo off
chcp 65001 >nul
echo =========================================================
echo   KHOI DONG HE THONG NEXUS TELECOM (http://localhost:5188)
echo =========================================================
set "DOTNET_ROOT=D:\dotnet"
set "PATH=D:\dotnet;%PATH%"
cd /d "D:\EProject"
start "" "http://localhost:5188"
"D:\dotnet\dotnet.exe" run --urls http://localhost:5188
pause

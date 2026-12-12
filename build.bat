@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0"

where dotnet >nul 2>nul
if errorlevel 1 (
    echo [!] Chua co .NET 8 SDK. Tai tai: https://dotnet.microsoft.com/download/dotnet/8.0
    exit /b 1
)

echo.
echo === 1/3  Chay unit tests ===
dotnet run --project tests\GameOptimizer.Tests -c Release
if errorlevel 1 (
    echo [X] Unit test that bai - dung build.
    exit /b 1
)

echo.
echo === 2/3  Build toan bo solution ===
dotnet build GameOptimizer.sln -c Release -m:1 -nr:false
if errorlevel 1 exit /b 1

echo.
echo === 3/3  Dong goi single-file .exe ===
if /i "%~1"=="lite" (
    rem Ban nhe (~2 MB): may can co .NET 8 Desktop Runtime.
    dotnet publish src\GameOptimizer.App -c Release -r win-x64 --self-contained false -o dist\lite
    if errorlevel 1 exit /b 1
    echo.
    echo Xong: dist\lite\GameOptimizer.exe
) else (
    rem Ban day du: chay duoc tren moi may Windows 10/11 x64, khong can cai .NET.
    dotnet publish src\GameOptimizer.App -c Release -r win-x64 --self-contained true -o dist
    if errorlevel 1 exit /b 1
    echo.
    echo Xong: dist\GameOptimizer.exe
    echo Chay install.bat de cai vao Program Files va tao shortcut tren Desktop / Start Menu.
)
endlocal

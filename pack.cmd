@echo off
setlocal
cd /d "%~dp0"

if not exist "publish\iCmd.exe" (
    call publish-fd.cmd
    if errorlevel 1 exit /b 1
)

if exist "publish\package" rmdir /s /q "publish\package"
mkdir "publish\package"

copy /Y "publish\iCmd.exe" "publish\package\iCmd.exe" >nul
copy /Y "README.md" "publish\package\README.md" >nul

if exist "iCmd-win-x64-fd.zip" del /q "iCmd-win-x64-fd.zip"

tar -a -c -f "iCmd-win-x64-fd.zip" -C "publish\package" iCmd.exe README.md
if errorlevel 1 (
    echo.
    echo Failed to create zip.
    exit /b 1
)

rmdir /s /q "publish\package"

echo.
echo Packaged: %cd%\iCmd-win-x64-fd.zip
echo Requires: .NET 10 Desktop Runtime (x64)

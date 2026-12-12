@echo off
setlocal
cd /d "%~dp0"

dotnet publish iCmd.csproj -c Release -r win-x64 --self-contained false ^
  -p:PublishSingleFile=true ^
  -p:IncludeNativeLibrariesForSelfExtract=true ^
  -o publish

if errorlevel 1 (
    echo.
    echo Publish failed.
    exit /b 1
)

set "ZIP_NAME=iCmd-win-x64.zip"

if exist "publish\package" rmdir /s /q "publish\package"
mkdir "publish\package"

copy /Y "publish\iCmd.exe" "publish\package\iCmd.exe" >nul
copy /Y "README.md" "publish\package\README.md" >nul

if exist "%ZIP_NAME%" del /q "%ZIP_NAME%"

tar -a -c -f "%ZIP_NAME%" -C "publish\package" iCmd.exe README.md
if errorlevel 1 (
    echo.
    echo Failed to create zip.
    exit /b 1
)

rmdir /s /q "publish\package"

echo.
echo Published: %cd%\publish\iCmd.exe
echo Packaged:  %cd%\%ZIP_NAME%
echo Requires: .NET 10 Desktop Runtime (x64)

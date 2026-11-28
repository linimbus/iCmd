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

echo.
echo Published: %cd%\publish\iCmd.exe
echo Requires: .NET 10 Desktop Runtime (x64)

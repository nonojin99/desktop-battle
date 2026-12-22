@echo off
chcp 65001 >nul
echo [WarcraftBattle] Building single-file Windows GUI executable...
dotnet publish WarcraftBattle\WarcraftBattle.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o release
if errorlevel 1 (
    echo [ERROR] Build failed.
    pause
    exit /b 1
)
echo [OK] Build complete: release\WarcraftBattle.exe
pause

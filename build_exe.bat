@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0"

where dotnet >nul 2>&1
if errorlevel 1 (
  echo [오류] .NET 8 SDK가 설치되어 있지 않거나 PATH에 없습니다.
  echo https://dotnet.microsoft.com/download/dotnet/8.0 에서 .NET 8 SDK를 설치하거나,
  echo release\TitanDesktopBattle.exe 를 바로 실행해 주세요.
  pause
  exit /b 1
)

echo [TitanDesktopBattle] 단일 실행 파일(.exe, 프롬프트 창 없음) 빌드 중...
dotnet publish "TitanDesktopBattle\TitanDesktopBattle.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o release
if errorlevel 1 (
  echo.
  echo [오류] 빌드에 실패했습니다. 위 메시지를 확인해 주세요.
  pause
  exit /b 1
)

echo.
echo 완료: %~dp0release\TitanDesktopBattle.exe
pause

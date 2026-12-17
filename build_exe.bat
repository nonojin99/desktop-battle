@echo off
chcp 65001 >nul
echo [TitanDesktopBattle] 단일 실행 파일(.exe, 콘솔 창 없음) 빌드 중...
dotnet publish TitanDesktopBattle\TitanDesktopBattle.csproj ^
  -c Release ^
  -r win-x64 ^
  --self-contained true ^
  -p:PublishSingleFile=true ^
  -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true ^
  -p:DebugType=none ^
  -p:DebugSymbols=false ^
  -o release
if %errorlevel% neq 0 (
  echo 빌드 실패!
  pause
  exit /b %errorlevel%
)
echo 완료: release\TitanDesktopBattle.exe
pause

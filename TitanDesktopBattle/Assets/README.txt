이 폴더의 스프라이트시트(.png / .json)와 app.ico 는 빌드 시 TitanDesktopBattle.exe 내부에 자동 내장(EmbeddedResource)됩니다.

커스텀 스프라이트로 교체하고 싶다면:
- TitanDesktopBattle.exe 와 같은 폴더에 Assets/ 폴더를 만들고
- titan.png / scout_eren.png / scout_mikasa.png / scout_levi.png / steam.png / slash.png / spark.png
  (및 선택적 .json)를 넣어 두면 내장 리소스보다 우선해서 불러옵니다.

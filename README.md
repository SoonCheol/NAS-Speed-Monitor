# NAS Speed Monitor

개인용 Windows 11 NAS 속도 측정 유틸리티. 기존 iPerf3 Docker 서버에 연결하여 업로드·다운로드 및 양방향 속도를 측정합니다.

## 실행
1. [Releases](https://github.com/SoonCheol/NAS-Speed-Monitor/releases)에서 Windows x64 EXE를 받습니다.
2. Windows용 iPerf3 3.17 이상을 별도로 준비합니다. [외부 빌드 배포처](https://github.com/ar51an/iperf3-win-builds/releases)에서 ZIP을 풀고, DLL과 함께 유지한 채 GUI에서 iperf3.exe를 선택합니다. 이미 PATH에 있으면 생략 가능합니다.
3. NAS 서버 주소와 포트(기본 5201)를 입력하고 측정합니다. NAS 설정 변경은 필요하지 않습니다(호환 서버가 실행 중인 경우).

실시간 구간 속도와 시간 가중 평균을 표시합니다. 업데이트는 시작 시 확인하고 새 버전 다운로드 페이지를 안내합니다. 자동 교체 설치는 아직 지원하지 않습니다.

[개발 명세](docs/DEVELOPMENT.md) · 초기 버전: 0.1.0. NAS 실기 시험 전.

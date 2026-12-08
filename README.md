# NAS Speed Monitor

개인용 Windows 11 x64 네트워크 전송 속도 측정 유틸리티.

## 설치와 측정
1. [Releases](https://github.com/SoonCheol/NAS-Speed-Monitor/releases)의 NAS-Speed-Monitor-Setup.exe를 실행합니다. 사용자별 설치, 시작 메뉴 및 바탕화면 바로가기를 지원합니다.
2. 설치 중 iPerf3 3.21 Windows 빌드를 원본 배포처에서 자동 다운로드하고 SHA-256 및 버전을 확인합니다. 최초 다운로드에는 인터넷 연결이 필요합니다. 실패하면 앱에서 자동 재시도할 수 있습니다. 별도 경로 지정은 필요 없습니다.
3. NAS 또는 상대 컴퓨터의 IP, 포트를 선택하여 측정합니다. NAS의 기존 iPerf3 Docker 서버는 그대로 사용합니다.

## 상대 PC
같은 설치 파일을 상대 PC에도 설치하고 '상대 PC 대기' → '대기 시작'을 누릅니다. 기본 포트 TCP 5201. 측정하는 PC에서 상대 PC의 이름, IP, 포트를 등록합니다. 대기 창을 닫거나 중지하면 서버를 종료합니다. 서버는 인증 없는 LAN 테스트 용도이며 신뢰하는 내부망에서만 사용하세요. 방화벽 허용이 필요한 경우 개인 네트워크만 허용하고 공용 네트워크 또는 인터넷에 포트를 개방하지 마세요.

## 기타
- 장치 목록은 프로그램상 개수 제한 없이 저장하며 IP, 이름, 포트 및 마지막 선택을 유지합니다.
- Mbps/Gbps 단위 선택, MB/s, 원형 속도계, 그래프, 내 IP 확인.
- GitHub 자동 업데이트 기능은 기존과 같이 EXE를 SHA-256 검증 후 교체하고 재실행합니다. 기존 포터블 사용자는 Setup.exe를 한 번 설치하는 것을 권장합니다. 설정은 같은 사용자 폴더에서 공유됩니다.
- iPerf3 바이너리는 앱과 함께 재배포하지 않고 [원본 Windows 배포처](https://github.com/ar51an/iperf3-win-builds/releases/tag/3.21)에서 직접 받습니다. [iPerf3 원본 소스 및 라이선스](https://github.com/esnet/iperf), [Cygwin](https://cygwin.com/).

## 버전 관리
프로젝트 파일의 Version을 단일 기준으로 사용합니다. 타이틀바, 화면 상단, 업데이트 비교, 설치 파일 버전, GitHub 릴리스 태그는 이 값을 따릅니다.

버전 0.1.7 · 실기 시험 전.

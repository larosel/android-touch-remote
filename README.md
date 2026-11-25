# 안드로이드 터치 리모트

Windows 전역 단축키로 Android 기기의 지정된 앱에서 탭과 스와이프를 실행합니다. 두 앱은 블루투스로 연결하며, Android에서 선택한 페어링 PC의 입력만 받습니다.

## 설치 및 업데이트

[최신 GitHub 릴리스](https://github.com/SungwookJi/android-touch-remote/releases/latest)의 **Assets**에서 두 파일을 받으세요. 이 저장소는 비공개입니다. GitHub에 로그인한 뒤 저장소에 접근할 수 있는 계정으로 다운로드하세요.

| 기기 | 파일 | 요구 사항 |
| --- | --- | --- |
| Windows | `AndroidTouchRemote.exe` | Windows 10 버전 2004 이상 또는 Windows 11 x64, 블루투스, [.NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) |
| Android | `AndroidTouchRemote.apk` | Android 12 이상, 블루투스, 근처 기기 권한과 접근성 서비스 |

- **Windows**에서 업데이트하려면 트레이의 기존 앱을 종료하고 새 EXE를 실행하세요. 저장한 단축키는 그대로 사용할 수 있습니다.
- **Android**에서 업데이트하려면 새 APK를 열어 기존 앱 위에 설치하세요. 설치를 요청한 앱에 대한 권한이 필요하면 Android의 안내를 따르세요.
- 0.34부터 앱의 **업데이트 다운로드**는 GitHub Releases를, **사용 설명서**는 이 README를 엽니다. 두 링크는 기본 브라우저에서 열립니다.

## 처음 연결하기

Android 앱에서 근처 기기 권한을 허용하고 **접근성 설정 열기**에서 **안드로이드 터치 리모트** 서비스를 켜세요. 두 앱에서 같은 연결 방식을 선택하세요.

### BLE 기본 연결

1. Android의 **수신 방식**을 **BLE**로 두고 **새 PC 페어링**을 누르세요.
2. Windows의 **연결 방식**을 **BLE**로 두고 검색 목록에서 Android 기기를 선택한 뒤 **연결**을 누르세요. 처음 페어링할 때는 두 기기의 블루투스 요청을 확인하세요.
3. Android에서 **신뢰할 페어링된 PC**와 제어할 앱을 선택한 후 **수신 시작 (PC 지정 터치 허용)**을 누르세요. PC가 목록에 없으면 **페어링 목록 새로고침**을 누르세요.
4. 처음 페어링한 경우 Windows에서 **연결**을 한 번 더 누르세요.

### Bluetooth Classic (RFCOMM)

1. 두 기기를 Windows와 Android의 블루투스 설정에서 페어링하세요.
2. Android의 **수신 방식**을 **Bluetooth Classic (RFCOMM)**으로 선택하세요. 신뢰할 PC와 제어할 앱을 선택하고 **수신 시작**을 누르세요.
3. Windows의 **연결 방식**을 **Bluetooth Classic (RFCOMM)**으로 바꾸고, 검색 목록에서 Android 기기를 골라 **연결**을 누르세요.
4. 두 앱이 0.33 이상이면 RFCOMM 세션 연결 후 단축키를 누를 때마다 별도의 인증 요청을 보내는 단계를 건너뜁니다.

Android의 잠금을 풀고 제어할 앱을 앞에 둔 상태에서 사용하세요. 기기를 다시 시작한 뒤에는 Android 앱에서 수신을 시작해야 합니다. Android 13 이상에서 알림 권한을 허용하면 다른 앱을 쓰는 중에도 PC 연결 알림을 볼 수 있습니다.

## 단축키와 재연결

- Windows의 **단축키 설정 → 추가**에서 키와 동작을 고르고 저장하세요. F23·F24 같은 단독 키나 Ctrl·Alt·Shift 조합을 등록할 수 있습니다.
- 탭 위치와 스와이프 방향은 Windows에서 설정합니다. 탭의 X는 왼쪽부터, Y는 위쪽부터의 화면 비율입니다. 위·아래·왼쪽·오른쪽 기본 위치도 선택할 수 있습니다.
- Windows 창을 닫으면 트레이에서 계속 실행됩니다. 트레이 메뉴에서 다시 열거나 종료할 수 있습니다.
- 연결이 끊기면 다음 단축키로 마지막에 연결한 기기에 재연결합니다. **재연결을 시작한 입력과 재연결 도중에 누른 입력은 건너뜁니다.** 다시 연결됐다는 표시가 나온 뒤 단축키를 새로 누르세요. **연결 해제**를 직접 누른 뒤에는 먼저 **연결**로 다시 연결하세요.

## 진단 로그

문제가 생긴 직후 두 앱에서 **진단 로그 복사**를 누르세요. Windows 로그에는 단축키 수신, 대기 중 만료, 재연결, 전송 결과가 남습니다. RFCOMM의 경우 Windows의 `idleMs`와 `roundTripMs`, Android의 `RfcommReplySent elapsedMs`를 비교하면 유휴 시간과 명령 처리 시간을 구분할 수 있습니다. 로그에는 단축키 값, 좌표, 기기 주소, 일회용 인증값을 기록하지 않습니다.

## 소스 빌드

Windows와 Android는 [Release.props](Release.props)의 버전을 함께 사용합니다. Android 빌드 환경과 서명 안내는 [Android 개발 문서](android/README.md)를 참고하세요.

```powershell
dotnet publish windows/GalaxyTouch.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
```

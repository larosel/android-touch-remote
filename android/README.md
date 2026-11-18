# 안드로이드 터치 리모트

Android와 Windows는 [Release.props](../Release.props)의 앱 이름, 버전, 버전 코드를 함께 사용합니다.

Android 패키지 `kr.bttouch.receiver`는 갤럭시에 배포했던 APK 0.19의 DEX, 매니페스트, 리소스를 검토 자료의 Java 코드와 대조해 복원했습니다. 복원 기준이 된 0.19 APK의 SHA-256은 `56675e22e1ea02a0f03509612b2e8a1bc273305a701cf0336ce8a91b8f706da9`입니다.

JDK 17, Android SDK Platform 35, Build Tools 35.0.0을 설치한 뒤 이 디렉터리에서 빌드합니다.

```powershell
.\gradlew.bat :app:assembleDebug
```

디버그 APK는 `app/build/outputs/apk/debug/app-debug.apk`에 생성됩니다. 기존 배포본 위에 업데이트로 설치하려면 원래 배포용 서명 키로 서명해야 합니다.

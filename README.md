# SlideShow

Windows 10/11(64비트)용 사진·동영상 슬라이드쇼. 설치 없이 ZIP을 풀고 `SlideShow.exe`를 실행합니다.
사용법과 지원 형식은 [사용설명서](packaging/사용설명서.txt)에 있습니다.

## 빌드 (Linux 또는 Windows, .NET SDK 10.0.1xx)

```
dotnet test tests/SlideShow.Core.Tests
dotnet publish src/SlideShow -c Release -o dist/SlideShow
python3 packaging/package.py        # dist/SlideShow-1.0.0-win-x64.zip (라이선스 파일 경로 때문에 Debian/Ubuntu)
```

## 구성

| 경로 | 내용 |
|---|---|
| `src/SlideShow.Core` | 재생 순서, 파일 검색, 저장, 이미지 디코딩 (UI 없음) |
| `src/SlideShow` | WPF 화면, LibVLC 동영상·음악 재생 |
| `tests/SlideShow.Core.Tests` | 단위 테스트 |
| `tests/e2e.ps1` | 배포 ZIP을 실제 Windows에서 조작하는 테스트 (GitHub Actions) |

동영상은 LibVLC가 네이티브 창에 직접 그리므로 WPF 요소를 그 위에 겹칠 수 없습니다.
그래서 조작 버튼은 별도 창이고, 동영상 앞뒤 전환은 검은 화면을 거칩니다.

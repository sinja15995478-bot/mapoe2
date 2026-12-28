# ExilePulse — 초경량 올인원 PoE2 오버레이 & 웹 플랫폼

* **라이브 웹 주소 (무설치 바로 사용):** https://sinja15995478-bot.github.io/mapoe2/
* **공용 실시간 수다방:** Cloudflare Workers Durable Objects (WebSocket + 영구 스토리지) 연동 완료
* **자동 시세 갱신:** GitHub Actions 6시간 주기 `poe.ninja` PoE2 시세 자동 동기화 (`.github/workflows/update-prices.yml`)

무거운 별도 오버레이 플랫폼·DLL 인젝션 없이, **무설치 웹 `📌 항상 위(PiP)` 게임 오버레이** + **초경량 단일 Windows 앱(`ExilePulse.exe`)** + **제로 재설치 핫-업데이트 JSON 데이터(`data/`)**로 구성된 Path of Exile 2 비공식 팬 툴입니다.

---

## 주요 기능

| 기능 | 사용 방법 | 설명 |
| :--- | :---: | :--- |
| **무설치 '항상 위' 미니 오버레이** | 웹 하단 `📌 항상 위` | Chrome/Edge 공식 Document PiP로 `.exe` 설치 없이 PoE2(창 모드 전체화면) 위에 시세·지도·액트·수다방·치트시트 고정 (`소/중/대` 크기 프리셋 · 1클릭 클립보드 붙여넣기) |
| **실시간 시세 & 티어·빈 슬롯** | `Ctrl + D` (PoE2 전용) / 웹 | 한/영 아이템 파싱, 옵션 티어(`T1~T6`), 접두/접미 빈 슬롯, 슬라이더 실시간 가격 변동, `~b/o` 1클릭 복사, 한/영 공식 Trade API 조회 |
| **창고 자산 & 파밍 세션 측정** | `web/farm-session.js` · OAuth/JSON | 시작/기록/일시정지/종료 타이머, 리그·계정·탭별 스냅샷 격리, 미등록·이전 가격 표시, GGG 공식 OAuth 2.1(PKCE) & JSON 임포트 지원 |
| **경로석(지도) 위험 옵션 체커** | `Ctrl + D` 자동 판별 / 웹 | 치명·주의 옵션 자동 경고, 빌드별 금지 옵션(`CI 프리셋` 등) 웹 ↔ 오버레이 양방향 동기화 |
| **거래 귓속말 도우미** | `Ctrl + Shift + T` | `Client.txt` 구매 귓속말 실시간 감지, 보관함 탭/좌표 표시, 1클릭 초대·거래·감사 명령어 (선택형 자동 전송) |
| **액트 1~6 전체 가이드 & 치트시트** | `Ctrl + Shift + G` / `H` | 액트 1~6(31스텝 · 패시브 24P · 영구 정신력 100) `Client.txt` 자동 추적 + 세케마/카오스 시험·룬 치트시트 |
| **유배자 실시간 수다방** | 상단 바 / `Ctrl + Shift + C` | 크기조절 가능 채팅창, 아이템 공유, 사칭·피싱 URL 차단, 유저 차단(뮤트), 버스/거래 사기 면책 고지 & 자동 경고 배지 |

---

## 빠른 시작 (Windows)

별도 Node.js / Rust / .NET SDK 설치 없이 Windows 내장 `.NET 4.x` 컴파일러로 즉시 빌드·실행됩니다.

```powershell
# 1. 빌드
powershell -ExecutionPolicy Bypass -File .\companion\build.ps1

# 2. 자체 검증 테스트
.\companion\bin\ExilePulse.exe --self-test

# 3. 수동 시세 갱신 (원자적 백업/롤백 보호 지원)
.\Update-Prices.bat

# 4. 원클릭 실행 (오버레이 + 로컬 웹 대시보드)
.\Start-ExilePulse.bat
```

> **필수 게임 설정:** PoE2 그래픽 옵션에서 **창 모드 전체화면 (Windowed Fullscreen)** 을 선택해야 오버레이가 게임 화면 위에 표시됩니다.

---

## 웹 & 공용 수다방 배포

1. **웹 정적 호스팅:** `web/`과 `data/`를 Cloudflare Pages, Vercel, GitHub Pages 등에 그대로 배포할 수 있습니다. (`ExilePulse.exe`가 없는 웹 단독 방문자에게도 시세·지도·액트·창고 데모가 정상 작동합니다.)
2. **공용 실시간 수다방 서버:** [chat-server/README.md](chat-server/README.md)를 참고해 Cloudflare Workers(Durable Objects + WebSocket + 영구 스토리지)를 배포하고 `data/manifest.json`의 `"chatServerUrl"`에 URL을 입력하세요.
3. **GGG 공식 OAuth 창고 연동:** [Path of Exile Developer Portal](https://www.pathofexile.com/developer/docs)에서 Public Client(PKCE) `client_id` 승인 후 `data/manifest.json`의 `"oauthClientId"`에 입력하세요.

---

## 규정 및 면책 고지 (Legal & Compliance)

자세한 규정·법률 준수 체크리스트는 [LEGAL_AND_COMPLIANCE.md](LEGAL_AND_COMPLIANCE.md)를 참고하세요.

* 본 프로젝트는 **Grinding Gear Games(GGG)와 무관한 비공식 팬 제작 도구**이며, *Path of Exile 2*는 Grinding Gear Games의 상표입니다.
* 게임 메모리 읽기, DLL 인젝션, 다중 입력 자동 매크로를 일절 사용하지 않습니다.
* 수다방 내 버스·대리·거래 구인으로 발생하는 사기 피해에 대해 제작자 및 운영자는 일절 보장·책임지지 않습니다.
* 본 저장소는 [MIT License](LICENSE)를 따릅니다.

# ExilePulse — 초경량 하이브리드 PoE2 오버레이 & 웹 플랫폼 설계서

Overwolf의 무거움(400~800MB RAM, DLL 인젝션)을 제거하면서도, 인게임 핵심 편의성(`Ctrl+D` 마우스 커서 시세 검색 + 수치 변동 실시간 가격 시뮬레이션 + `Client.txt` 기반 액트 가이드 자동 진행)과 **웹 중심 업데이트·광고 수익화**를 동시에 달성하는 아키텍처입니다.

---

## 1. 핵심 아키텍처 (Hybrid Web-First + Ultra-Light Native Shell)

```text
┌─────────────────────────────────────────────────────────────────────────┐
│                    원격 웹 & 데이터 레이어 (CDN / 정적 호스팅)              │
│  • web/   : 웹 시세 분석기, 액트 가이드, 화폐 대시보드, 웹 광고 슬롯        │
│  • data/  : manifest.json, acts_poe2.json, mod_weights.json,            │
│             currencies.json (패치/리그 변경 시 JSON만 수정 → 즉시 반영)    │
└───────────────────────────────┬─────────────────────────────────────────┘
                                │ HTTPS Hot-Update (앱 재설치 불필요)
                                ▼
┌─────────────────────────────────────────────────────────────────────────┐
│             초경량 Windows 동반 앱 — ExilePulse.exe (WPF / .NET)         │
│  • 메모리 점유율: ~25-40MB (Overwolf 대비 약 1/15)                        │
│  • DLL 인젝션 / 메모리 읽기 없음 (GGG ToS 완벽 준수)                      │
│                                                                         │
│  1. Global Hotkey Hook (Win32 RegisterHotKey)                           │
│     - Ctrl + D       : Ctrl+C 전송 → 클립보드 파싱 → 커서 옆 오버레이 표시  │
│     - Ctrl + Shift+G : 미니 액트 가이드 HUD 토글                          │
│     - ESC            : 오버레이 즉시 닫기                                 │
│  2. Client.txt Tail Watcher                                             │
│     - 지역 입장 로그 감지 → 액트 가이드 현재 스텝 자동 전환                │
│  3. Local Bridge HTTP Server (http://127.0.0.1:48290)                   │
│     - 로컬 웹 UI 서빙 + CORS 없는 공식 Trade API 프록시 + 실시간 지역 동기화 │
└─────────────────────────────────────────────────────────────────────────┘
```

---

## 2. 편의성 핵심 설계 (`Ctrl+D` 수치 변화 실시간 시세 검색)

1. **원클릭 커서 위치 팝업**
   - 마우스 커서 위치를 감지해 화면 가장자리를 벗어나지 않도록 자동 클램핑(clamping)하여 팝업.
   - `ESC` 또는 오버레이 바깥 클릭 시 0.05초 내 즉시 닫혀 게임 흐름을 방해하지 않음.
2. **자동 핵심 옵션 선별 (Smart Auto-Select)**
   - 생명력, 원소/카오스 저항, 이동 속도, 스킬 레벨(+1~+4), 치명타, 높은 물리/원소 DPS 등 가치 높은 옵션을 자동으로 체크하고, 저가치 잡옵션은 체크 해제한 상태로 즉시 예상 시세를 계산.
3. **수치 변화에 따른 실시간 시세 반영 (Interactive Roll Sensitivity)**
   - 각 옵션마다 **체크박스 + 최소 수치 입력 + 실시간 슬라이더 + 빠른 프리셋(`-15%`, `현재 수치`, `+10%`)** 제공.
   - 슬라이더를 움직이거나 옵션을 체크/해제하는 즉시:
     - **예상 시세 범위(Exalted / Divine 환산)** 가 실시간 재계산됨.
     - **조건 일치 매물 리스트**(가격, 경과 시간, 해당 옵션 수치 비교)가 실시간 필터링/갱신됨.
     - "이 옵션이 조금 더 높았으면 얼마인지", "옵션 하나를 빼고 느슨하게 검색하면 최저가가 얼마인지"를 1초 만에 확인 가능.
4. **공식 거래소(Trade API) & 스마트 로컬 시세 엔진 이중화**
   - **공식 Trade API 모드**: `pathofexile.com/api/trade2/search` 로 실제 시세 검색 (로컬 브릿지 서버가 CORS 우회 및 Rate Limit 관리).
   - **스마트 가중치 시세 엔진 (즉시 응답 / 오프라인·API 제한 폴백)**: `data/mod_weights.json`과 `data/currencies.json` 기반의 즉시 추정 + 유사 매물 시뮬레이션 제공.

---

## 3. 게임 패치 / 신규 리그 대응 (Zero-Reinstall Hot Update)

게임이 패치되거나 새 리그가 열릴 때 유저가 `.exe`를 다시 설치할 필요가 없도록 **실행 파일과 게임 데이터를 완전히 분리**했습니다.

- `data/manifest.json`: 현재 리그명, 데이터 버전, 각 JSON 파일의 버전 관리.
- `data/currencies.json`: Divine / Exalted / Chaos 등 환율 및 시세 추이 (크론/서버에서 주기적 갱신 가능).
- `data/mod_weights.json`: PoE2 한/영 옵션 패턴(정규식), 티어 기준, 옵션별 가치 가중치 및 시너지 배수.
- `data/acts_poe2.json`: 액트별 지역 매칭 키(한/영 로그 문자열), 퀘스트 동선, **영구 스탯 보너스(정신력, 저항, 패시브 포인트, 최대 생명력)** 정보.
- 앱 시작 시 또는 수동 버튼으로 원격 `manifest.json` 버전만 비교해 최신 JSON을 자동 반영합니다.

---

## 4. 광고 수익화(BM) & 정책 준수 전략

| 채널 | 수익화 방식 | 비고 |
| :--- | :--- | :--- |
| **웹 서비스 (`web/`)** | Google AdSense / NitroPay / Venatus 배너 | 데스크톱 앱이 아닌 일반 웹 브라우저 트래픽이므로 정책 위반 없음 |
| **오버레이 (`ExilePulse.exe`)** | **"웹에서 상세 시세·공략 보기" 유입 버튼** + 자체 제휴/후원 링크 | Google AdSense 정책상 WebView 내 광고 금지 준수. 깔끔한 UX로 유저 확보 → 웹으로 자연 전환 |
| **프리미엄 (선택 확장)** | 클라우드 빌드 동기화, 실시간 저가 매물 알림, 맞춤 필터 프리셋 | Patreon / 월 구독 모델로 확장 가능 |

---

## 5. 디렉터리 구조

```text
peo2/
├── ARCHITECTURE.md           # 본 설계 문서
├── Start-ExilePulse.bat      # 원클릭 실행기 (빌드 확인 후 오버레이 + 웹 실행)
├── data/                     # 핫-업데이트 가능한 PoE2 게임 데이터 (JSON)
│   ├── manifest.json
│   ├── currencies.json
│   ├── mod_weights.json
│   ├── acts_poe2.json
│   └── sample_items.json
├── web/                      # 배포 가능한 순수 웹앱 (로컬 브릿지 & 정적 호스팅 겸용)
│   ├── index.html
│   ├── styles.css
│   ├── parser.js             # 한/영 PoE2 아이템 클립보드 파서
│   ├── pricing.js            # 수치 변동 실시간 시세 엔진 & 공식 Trade 쿼리 생성기
│   └── app.js                # UI 컨트롤러, 액트 가이드, 로컬 오버레이 브릿지 연동
└── companion/                # 초경량 Windows 네이티브 오버레이 앱 (C# WPF)
    ├── build.ps1             # 내장 .NET 컴파일러(csc.exe) 빌드 스크립트
    ├── src/
    │   ├── Program.cs        # 진입점, 싱글 인스턴스, 트레이 아이콘, 글로벌 단축키
    │   ├── NativeMethods.cs  # Win32 API (RegisterHotKey, SendInput, GetCursorPos 등)
    │   ├── ItemModels.cs     # 아이템/옵션/시세/액트 데이터 모델
    │   ├── ItemParser.cs     # 한/영 PoE2 아이템 클립보드 파서
    │   ├── PriceEngine.cs    # 수치 변화 실시간 시세 엔진 + 공식 Trade API 연동
    │   ├── ClientLogWatcher.cs # PoE2 Client.txt 실시간 지역 감지
    │   ├── LocalBridgeServer.cs # 로컬 HTTP 서버 (web/ 서빙 + API 브릿지)
    │   ├── OverlayWindow.cs  # Ctrl+D 커서 옆 실시간 시세 오버레이 (WPF)
    │   └── ActHudWindow.cs   # Ctrl+Shift+G 미니 액트 가이드 HUD (WPF)
    └── bin/
        └── ExilePulse.exe    # 빌드 결과물 (~100KB 초경량 실행 파일)
```

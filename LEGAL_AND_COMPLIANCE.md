# ExilePulse 규정·법률 준수 체크리스트 (Legal & Compliance Guide)

Git 공개 저장소 업로드 및 실서비스(웹 광고 + 경량 오버레이 + OAuth 창고 연동 + 수다방) 운영 시 **게임사 규정·광고 정책·개인정보보호법·저작권법**을 위반하지 않도록 설계된 기준 및 배포 전 필수 점검표입니다.

---

## 1. Grinding Gear Games (GGG) 이용약관(ToS) & API 규정 준수

* **메모리 접근·변조 금지 준수:**
  * `ExilePulse.exe`는 게임 프로세스 메모리 읽기(`ReadProcessMemory`), DLL 인젝션, 패킷 가로채기를 **전혀 사용하지 않습니다.**
  * 허용된 공식 경로인 **클립보드 복사(`Ctrl+C`)**, **클라이언트 로그 파일(`Client.txt`) 읽기 전용 감시**, **공식 Trade API**, **공식 OAuth 2.1(`account:stashes`)**만 사용합니다.
* **1클릭 = 1서버 액션 원칙 준수:**
  * 자동 사냥, 물약 자동 사용, 연속 키 매크로 기능이 없습니다.
  * 거래 귓속말 1클릭 전송 옵션도 버튼 1회 클릭 시 **단일 채팅 메시지 1건**만 전송합니다.
* **API Rate Limit & User-Agent 준수:**
  * 모든 공식 API 요청에 명시적 `User-Agent` (`ExilePulse/0.6.0 (PoE2 Unofficial Fan Tool)`)를 전송합니다.
  * 대량 백그라운드 크롤링을 하지 않고, 유저가 명시적으로 요청한 항목만 조회합니다.
* **비공식 팬 툴 고지 (상표권 준수):**
  * 웹 푸터 및 README에 `"Not affiliated with or endorsed by Grinding Gear Games. Path of Exile 2 is a trademark of Grinding Gear Games."`를 명시합니다.

---

## 2. 저작권 & 오픈소스 라이선스 준수

* **게임 공식 에셋 무단 복제 금지:**
  * 본 프로젝트에는 GGG의 공식 아이템 아이콘·이미지·폰트·음원 파일이 **일절 포함되어 있지 않습니다.** 모든 차트·배지·아이콘은 순수 SVG/CSS로 자체 구현했습니다.
* **제3자 라이브러리 라이선스:**
  * 외부 유료/GPL 라이브러리 의존성 없이 Windows 기본 `.NET Framework` API와 순수 Vanilla HTML/CSS/JS로 구성되어 있어 [MIT License](LICENSE)로 안전하게 공개 가능합니다.

---

## 3. 광고 플랫폼 정책 (Google AdSense / NitroPay 등)

* **데스크톱 앱(WebView/오버레이) 내 AdSense 금지 준수:**
  * `ExilePulse.exe` 내부 WPF 오버레이에는 어떠한 AdSense 광고 코드도 삽입하지 않습니다.
  * 광고 슬롯은 오직 일반 웹 브라우저 페이지(`web/index.html`)의 사이드바(`300×250`) 및 하단(`728×90`)에만 비침해형으로 배치했습니다.
* **실서비스 광고 삽입 전 필수 작업:**
  * 실제 AdSense / 게임 광고망 코드 적용 시 웹 사이트에 **개인정보처리방침(Privacy Policy)**, **이용약관(Terms)**, **쿠키/맞춤형 광고 동의 배너**를 반드시 추가하세요.

---

## 4. 개인정보보호법(한국 PIPA) · OAuth 보안 · 수다방 운영 면책

* **비밀번호·개인정보 미수집 원칙:**
  * 자체 회원가입·이메일·비밀번호 DB를 운영하지 않습니다.
  * 창고 연동은 GGG 공식 **OAuth 2.1 + PKCE**로 위임하며, `.gitignore`를 통해 `user_prefs.json`, 토큰, `.env`, `.dev.vars`가 절대 Git 저장소에 올라가지 않도록 차단했습니다.
* **로컬 브릿지 보안:**
  * `LocalBridgeServer`는 `127.0.0.1` 루프백에만 바인딩되며, 허용된 Origin(`allowedOrigins`) 외 외부 사이트 요청을 `403 Forbidden`으로 거부합니다.
  * 실서비스 도메인 배포 시 `data/manifest.json`의 `allowedOrigins`와 `chat-server/worker.js`의 `ALLOWED_ORIGINS` 환경 변수를 **본인 도메인으로 제한**하세요.
* **유배자 수다방 운영 리스크 관리:**
  * 채팅방 상단 고정 면책 고지: *"단순 수다방입니다. 버스·대리·거래 구인 시 사기 피해에 대해 일절 보장하지 않습니다."*
  * **사칭 방지:** `시스템/관리자/운영자/GM/Admin` 등 예약 닉네임 서버 측 차단.
  * **피싱·현금거래(RMT) 방지:** 외부 URL(`http://`, `discord.gg`, `open.kakao.com` 등) 차단 + `버스/선불/계좌/현금` 키워드 자동 경고 배지 + 1클릭 유저 차단(뮤트) 제공.

---

## 5. Git 새 프로젝트 업로드 전 최종 체크

```bash
# 저장소 초기화 및 추적 대상 확인 (바이너리·개인설정 제외 확인)
git init
git status

# companion/bin/*.exe, data/user_prefs.json, *.log 가 목록에 없어야 정상입니다!
```

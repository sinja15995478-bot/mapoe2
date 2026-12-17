# ExilePulse 공용 실시간 수다방 서버 (Cloudflare Workers)

전 세계 접속 유저들이 같은 유배자 수다방에서 실시간 대화할 수 있도록 설계된 초경량 서버입니다. (Cloudflare 무료 티어로 운영 가능)

## 배포 방법 (1분)

1. Cloudflare 계정 로그인 및 배포:
   ```bash
   cd chat-server
   npx wrangler login
   npx wrangler deploy
   ```
2. 배포 후 출력된 Worker URL(예: `https://exilepulse-lounge-chat.<계정>.workers.dev`)을 복사합니다.
3. 프로젝트 루트의 `data/manifest.json`에서 `"chatServerUrl"`에 해당 URL을 입력합니다:
   ```json
   "chatServerUrl": "https://exilepulse-lounge-chat.<계정>.workers.dev"
   ```
4. 별도 코드 수정 없이 웹 대시보드 모든 접속 유저가 즉시 같은 수다방에 연결됩니다.

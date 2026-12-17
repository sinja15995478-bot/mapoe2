/**
 * ExilePulse Public Real-Time Lounge Chat Server (Cloudflare Workers + Durable Objects)
 * - Persistent chat history via Durable Object storage (survives eviction/restarts)
 * - Hibernatable WebSocket broadcast (/ws) for near-zero idle cost + REST fallback (/api/chat/*)
 * - Anti-impersonation, phishing URL block, rate limiting, scam keyword warning, strict CORS env support
 */
const RISK_RX = /(?:버스|선불|대리|계좌|현금|카톡|오픈채팅|carry|bus|rmt|선입금)/i;
const RESERVED_NICK_RX = /(?:시스템|관리자|운영자|개발자|어드민|공지|system|admin|moderator|\bgm\b|staff|official)/i;
const BLOCKED_URL_RX = /(?:https?:\/\/|www\.|discord\.gg|open\.kakao\.com|bit\.ly|tinyurl\.com|t\.me\/)/i;
const MESSAGE_TTL_MS = 60 * 60 * 1000; // 1시간 지난 수다 메시지 자동 정리

const DEFAULT_MESSAGES = [
  { id: 1, channel: 'general', nickname: '시스템', classTag: '안내', text: '유배자 자유 수다방입니다! 버스·대리·거래 사기는 보장하지 않습니다. (채팅은 1시간 후 자동 정리)', sentAt: '00:00', isSystem: true },
  { id: 2, channel: 'price', nickname: '시스템', classTag: '안내', text: '시세 질문 채널입니다. 하단의 [⚔ 아이템 공유] 버튼으로 장비를 공유해 물어보세요. (1시간 후 자동 정리)', sentAt: '00:00', isSystem: true },
  { id: 3, channel: 'build', nickname: '시스템', classTag: '안내', text: '액트 동선·전직 시험·빌드 팁을 나누는 채널입니다. (1시간 후 자동 정리)', sentAt: '00:00', isSystem: true }
];

function buildCorsHeaders(origin, allowedEnv) {
  let allowOrigin = '';
  if (!allowedEnv || allowedEnv === '*') {
    allowOrigin = origin || '*';
  } else {
    const list = allowedEnv.split(',').map((s) => s.trim()).filter(Boolean);
    if (origin && list.includes(origin)) allowOrigin = origin;
  }
  const h = {
    'Access-Control-Allow-Methods': 'GET, POST, OPTIONS',
    'Access-Control-Allow-Headers': 'Content-Type',
    'Content-Type': 'application/json; charset=utf-8',
    'Vary': 'Origin'
  };
  if (allowOrigin) h['Access-Control-Allow-Origin'] = allowOrigin;
  return { headers: h, allowed: !origin || Boolean(allowOrigin) };
}

export class LoungeRoom {
  constructor(state, env) {
    this.state = state;
    this.env = env || {};
    this.messages = null;
    this.nextId = 4;
    this.online = new Map();
    this.lastSent = new Map();
  }

  async ensureLoaded() {
    if (this.messages === null) {
      const stored = await this.state.storage.get('messages');
      if (Array.isArray(stored) && stored.length > 0) {
        this.messages = stored;
        this.nextId = Math.max(...stored.map((m) => Number(m.id) || 0), 3) + 1;
      } else {
        this.messages = DEFAULT_MESSAGES.slice();
        this.nextId = 4;
      }
    }
    await this.pruneExpired();
  }

  async pruneExpired() {
    const now = Date.now();
    const beforeLen = this.messages.length;
    const kept = this.messages.filter((m) => {
      if (m.isSystem) return true;
      if (!m.createdAt) return false; // Clean up legacy messages without timestamp
      return (now - Number(m.createdAt)) < MESSAGE_TTL_MS;
    });
    if (kept.length !== beforeLen) {
      this.messages = kept;
      await this.persistMessages();
    }
  }

  async persistMessages() {
    if (this.messages.length > 150) {
      this.messages = this.messages.slice(-150);
    }
    await this.state.storage.put('messages', this.messages);
  }

  touch(clientId) {
    const now = Date.now();
    if (clientId) this.online.set(clientId, now);
    for (const [k, ts] of this.online.entries()) {
      if (now - ts > 35000) this.online.delete(k);
    }
    const wsCount = this.state.getWebSockets ? this.state.getWebSockets().length : 0;
    return Math.max(1, this.online.size, wsCount);
  }

  broadcast(payload) {
    if (!this.state.getWebSockets) return;
    const raw = JSON.stringify(payload);
    for (const ws of this.state.getWebSockets()) {
      try { ws.send(raw); } catch (_) {}
    }
  }

  async fetch(request) {
    await this.ensureLoaded();
    const url = new URL(request.url);
    const { headers, allowed } = buildCorsHeaders(request.headers.get('Origin'), this.env.ALLOWED_ORIGINS || '*');

    if (request.method === 'OPTIONS') {
      return new Response(null, { status: allowed ? 204 : 403, headers });
    }
    if (!allowed) {
      return new Response(JSON.stringify({ ok: false, error: 'Origin not allowed' }), { status: 403, headers });
    }

    if (url.pathname === '/' || url.pathname === '/health') {
      return new Response(JSON.stringify({
        ok: true,
        service: 'ExilePulse Lounge Chat',
        status: 'running',
        onlineCount: this.touch('')
      }), { headers });
    }

    // Hibernatable WebSocket endpoint for near-zero idle cost
    if (url.pathname === '/ws' && request.headers.get('Upgrade') === 'websocket') {
      const pair = new WebSocketPair();
      const [client, server] = Object.values(pair);
      this.state.acceptWebSocket(server);
      const count = this.touch(url.searchParams.get('clientId') || '');
      this.broadcast({ type: 'online', count });
      return new Response(null, { status: 101, webSocket: client });
    }

    if (url.pathname === '/api/chat/messages') {
      const ch = ['general', 'price', 'build'].includes(url.searchParams.get('channel')) ? url.searchParams.get('channel') : 'general';
      const cid = url.searchParams.get('clientId') || '';
      const onlineCount = this.touch(cid);
      return new Response(JSON.stringify({
        ok: true,
        channel: ch,
        onlineCount,
        messages: this.messages.filter((m) => m.channel === ch)
      }), { headers });
    }

    if (url.pathname === '/api/chat/send' && request.method === 'POST') {
      const body = await request.json();
      const ch = ['general', 'price', 'build'].includes(body.channel) ? body.channel : 'general';
      const cid = String(body.clientId || 'anon').slice(0, 32);
      const nick = String(body.nickname || '유배자').trim().slice(0, 18);
      const text = String(body.text || '').trim().slice(0, 220);

      if (RESERVED_NICK_RX.test(nick)) {
        return new Response(JSON.stringify({ ok: false, error: '사칭 방지를 위해 사용할 수 없는 닉네임입니다.' }), { headers });
      }
      if (BLOCKED_URL_RX.test(text)) {
        return new Response(JSON.stringify({ ok: false, error: '피싱·사기 예방을 위해 외부 링크는 입력할 수 없습니다.' }), { headers });
      }
      const now = Date.now();
      if (this.lastSent.has(cid) && now - this.lastSent.get(cid) < 1200) {
        return new Response(JSON.stringify({ ok: false, error: '도배 방지를 위해 잠시 후 다시 입력해 주세요.' }), { headers });
      }
      this.lastSent.set(cid, now);

      const kst = new Date(now + 9 * 3600 * 1000).toISOString().slice(11, 16);
      const msg = {
        id: this.nextId++,
        channel: ch,
        nickname: nick,
        classTag: String(body.classTag || '').slice(0, 10),
        text,
        sentAt: kst,
        createdAt: now,
        scamWarning: RISK_RX.test(text),
        sharedItemName: String(body.sharedItemName || '').slice(0, 60),
        sharedItemPrice: String(body.sharedItemPrice || '').slice(0, 30),
        sharedItemRaw: String(body.sharedItemRaw || '').slice(0, 1500),
        isSystem: false
      };
      this.messages.push(msg);
      await this.persistMessages();

      const onlineCount = this.touch(cid);
      this.broadcast({ type: 'message', data: msg });
      this.broadcast({ type: 'online', count: onlineCount });

      return new Response(JSON.stringify({ ok: true, message: msg, onlineCount }), { headers });
    }

    return new Response(JSON.stringify({ ok: false, error: 'Not Found' }), { status: 404, headers });
  }

  webSocketClose() {
    this.broadcast({ type: 'online', count: this.touch('') });
  }
}

export default {
  async fetch(request, env) {
    const url = new URL(request.url);

    // Stateless GGG Official OAuth 2.1 (PKCE) & Stash API Proxy for pure Web App (zero .exe needed!)
    if (url.pathname.startsWith('/api/poe/')) {
      return handlePoeProxy(request, url, env);
    }

    const id = env.LOUNGE_ROOM.idFromName('global-poe2-lounge');
    const stub = env.LOUNGE_ROOM.get(id);
    return stub.fetch(request);
  }
};

async function handlePoeProxy(request, url, env) {
  const { headers, allowed } = buildCorsHeaders(request.headers.get('Origin'), env.ALLOWED_ORIGINS || '*');
  headers['Access-Control-Allow-Headers'] = 'Content-Type, Authorization';

  if (request.method === 'OPTIONS') {
    return new Response(null, { status: allowed ? 204 : 403, headers });
  }
  if (!allowed) {
    return new Response(JSON.stringify({ ok: false, error: 'Origin not allowed' }), { status: 403, headers });
  }

  const ua = 'ExilePulse/0.7.1 (https://github.com/sinja15995478-bot/mapoe2)';

  try {
    if (url.pathname === '/api/poe/token' && request.method === 'POST') {
      const body = await request.json();
      const params = new URLSearchParams();
      params.set('client_id', String(body.client_id || env.POE_CLIENT_ID || ''));
      if (env.POE_CLIENT_SECRET) params.set('client_secret', env.POE_CLIENT_SECRET);
      params.set('grant_type', 'authorization_code');
      params.set('code', String(body.code || ''));
      params.set('redirect_uri', String(body.redirect_uri || ''));
      params.set('scope', String(body.scope || 'account:profile account:stashes'));
      if (body.code_verifier) params.set('code_verifier', String(body.code_verifier));

      const upstream = await fetch('https://www.pathofexile.com/oauth/token', {
        method: 'POST',
        headers: {
          'Content-Type': 'application/x-www-form-urlencoded',
          'User-Agent': ua
        },
        body: params.toString()
      });
      const text = await upstream.text();
      return new Response(text, { status: upstream.status, headers });
    }

    const authHeader = request.headers.get('Authorization') || '';
    if (!authHeader.startsWith('Bearer ')) {
      return new Response(JSON.stringify({ ok: false, error: 'Missing Bearer token' }), { status: 401, headers });
    }

    let targetUrl = '';
    if (url.pathname === '/api/poe/profile') {
      targetUrl = 'https://api.pathofexile.com/profile';
    } else if (url.pathname === '/api/poe/stash/tabs') {
      const lg = encodeURIComponent(url.searchParams.get('league') || 'Standard');
      targetUrl = `https://api.pathofexile.com/stash/poe2/${lg}`;
    } else if (url.pathname === '/api/poe/stash/items') {
      const lg = encodeURIComponent(url.searchParams.get('league') || 'Standard');
      const sid = encodeURIComponent(url.searchParams.get('stashId') || '');
      if (!sid) return new Response(JSON.stringify({ ok: false, error: 'Missing stashId' }), { status: 400, headers });
      targetUrl = `https://api.pathofexile.com/stash/poe2/${lg}/${sid}`;
    } else {
      return new Response(JSON.stringify({ ok: false, error: 'Unknown PoE proxy endpoint' }), { status: 404, headers });
    }

    const upstream = await fetch(targetUrl, {
      method: 'GET',
      headers: {
        'Authorization': authHeader,
        'User-Agent': ua
      }
    });
    const text = await upstream.text();
    return new Response(text, { status: upstream.status, headers });
  } catch (err) {
    return new Response(JSON.stringify({ ok: false, error: String(err) }), { status: 502, headers });
  }
}

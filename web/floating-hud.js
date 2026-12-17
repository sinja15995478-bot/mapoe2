/**
 * ExilePulse Zero-Install Web Floating EP Dock + Document Picture-in-Picture Always-on-Top Overlay
 * - Works on ANY shared web URL (GitHub Pages / Cloudflare Pages) with ZERO .exe installation!
 * - On Chrome/Edge 116+, clicking "📌 항상 위" pops out a REAL Always-on-Top mini-window
 *   that floats above PoE2 (Windowed Fullscreen) with:
 *   • 1-click clipboard paste (📋 붙여넣기) + roll presets (-15% / 현재 / +10%) + ~b/o price copy
 *   • Waystone instant danger checker
 *   • Acts 1~6 mini-guide with permanent-bonus filter & synced completion checkboxes
 *   • PoE2 quick cheat sheet (Sekhemas / Chaos / Runes / Perm Bonuses)
 *   • Live global Lounge Chat synced via WebSocket
 *   • Window size presets (소 / 중 / 대)
 */
(function () {
  let pipWindow = null;
  let activePanel = null;
  let actIndex = 0;
  let actPermOnly = false;
  let cheatIndex = 0;

  function getAppData() {
    return window.__EXILE_SHARED__ || null;
  }

  function esc(str) {
    return String(str || '')
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;');
  }

  function formatBpoTag(evalRes) {
    if (!evalRes || !evalRes.formatted) return '~b/o 1 exalted';
    if (evalRes.formatted.unit === 'divine') {
      return `~b/o ${evalRes.formatted.value} divine`;
    }
    return `~b/o ${Math.max(1, Math.round(evalRes.estimatedEx))} exalted`;
  }

  function mountWebDock() {
    if (document.getElementById('webFloatingDock')) return;

    const dock = document.createElement('div');
    dock.id = 'webFloatingDock';
    dock.className = 'web-ep-dock';
    dock.innerHTML = `
      <span class="ep-dock-handle" id="epDockHandle" title="드래그하여 위치 이동">EP</span>
      <div class="ep-dock-btns" id="epDockBtns">
        <button type="button" class="ep-btn ep-gold" data-panel="price" title="미니 시세 · 티어 분석기">시세</button>
        <button type="button" class="ep-btn ep-red" data-panel="waystone" title="경로석 위험 옵션 빠른 체크">지도체크</button>
        <button type="button" class="ep-btn ep-green" data-panel="act" title="액트 1~6 미니 가이드">액트</button>
        <button type="button" class="ep-btn ep-amber" data-panel="chat" title="실시간 유배자 수다방">수다방</button>
        <button type="button" class="ep-btn ep-purple" data-panel="cheat" title="세케마/카오스·룬 치트시트">치트시트</button>
        <button type="button" class="ep-btn ep-cyan" id="btnOpenAlwaysOnTopBar" title="설치 없이 가로 미니 바 형태 그대로 게임 위에 띄우기!">📌 바 띄우기</button>
        <button type="button" class="ep-btn ep-cyan" id="btnOpenAlwaysOnTopPip" title="패널 펼친 상태로 게임 위에 띄우기">📌 창 띄우기</button>
      </div>
      <button type="button" class="ep-dock-collapse" id="epDockCollapse" title="접기/펼치기">◀</button>
    `;
    document.body.appendChild(dock);

    const panel = document.createElement('div');
    panel.id = 'webMiniHudPanel';
    panel.className = 'web-mini-hud hidden';
    panel.innerHTML = `
      <div class="wmh-header" id="wmhDragHandle">
        <span id="wmhTitle" class="wmh-title">ExilePulse 미니 HUD</span>
        <div class="wmh-actions">
          <button type="button" class="wmh-btn" id="wmhPopPip" title="항상 위 오버레이 창으로 분리">📌 항상 위</button>
          <button type="button" class="wmh-btn danger" id="wmhClose">×</button>
        </div>
      </div>
      <div id="wmhBody" class="wmh-body"></div>
    `;
    document.body.appendChild(panel);

    makeDraggable(dock, document.getElementById('epDockHandle'));
    makeDraggable(panel, document.getElementById('wmhDragHandle'));

    document.getElementById('epDockCollapse').addEventListener('click', () => {
      const btns = document.getElementById('epDockBtns');
      const collapsed = btns.classList.toggle('hidden');
      document.getElementById('epDockCollapse').textContent = collapsed ? '▶' : '◀';
    });

    dock.querySelectorAll('button[data-panel]').forEach((btn) => {
      btn.addEventListener('click', () => {
        const key = btn.getAttribute('data-panel');
        if (activePanel === key && !panel.classList.contains('hidden')) {
          panel.classList.add('hidden');
          activePanel = null;
          return;
        }
        activePanel = key;
        panel.classList.remove('hidden');
        renderPanelInto(document.getElementById('wmhBody'), document.getElementById('wmhTitle'), key, document);
      });
    });

    document.getElementById('wmhClose').addEventListener('click', () => {
      panel.classList.add('hidden');
      activePanel = null;
    });

    document.getElementById('btnOpenAlwaysOnTopBar').addEventListener('click', () => openAlwaysOnTopPip(activePanel || 'act', true));
    document.getElementById('btnOpenAlwaysOnTopPip').addEventListener('click', () => openAlwaysOnTopPip(activePanel || 'act', false));
    document.getElementById('wmhPopPip').addEventListener('click', () => openAlwaysOnTopPip(activePanel || 'act', false));
  }

  function makeDraggable(targetEl, handleEl) {
    let dragging = false;
    let ox = 0;
    let oy = 0;

    handleEl.addEventListener('mousedown', (e) => {
      dragging = true;
      const rect = targetEl.getBoundingClientRect();
      ox = e.clientX - rect.left;
      oy = e.clientY - rect.top;
      targetEl.style.left = rect.left + 'px';
      targetEl.style.top = rect.top + 'px';
      targetEl.style.right = 'auto';
      targetEl.style.bottom = 'auto';
      targetEl.style.transform = 'none';
      document.body.style.userSelect = 'none';
      e.preventDefault();
    });

    window.addEventListener('mousemove', (e) => {
      if (!dragging) return;
      const nx = Math.max(6, Math.min(window.innerWidth - 80, e.clientX - ox));
      const ny = Math.max(6, Math.min(window.innerHeight - 40, e.clientY - oy));
      targetEl.style.left = nx + 'px';
      targetEl.style.top = ny + 'px';
    });

    window.addEventListener('mouseup', () => {
      if (!dragging) return;
      dragging = false;
      document.body.style.userSelect = '';
    });
  }

  function renderPanelInto(container, titleEl, mode, targetDoc) {
    const shared = getAppData();
    const titles = {
      price: '⚔ 미니 시세 · 티어 분석 (Ctrl+V)',
      waystone: '☠ 경로석(지도) 빠른 위험 체크',
      act: '🗺 액트 1~6 미니 가이드',
      chat: '💬 유배자 실시간 수다방',
      cheat: '📖 PoE2 퀵 치트시트'
    };
    if (titleEl) titleEl.textContent = titles[mode] || 'ExilePulse 미니 HUD';

    if (mode === 'act') {
      const allSteps = (shared && shared.actsData && shared.actsData.acts)
        ? shared.actsData.acts.flatMap((a) => a.steps.map((s) => ({ ...s, actTitle: a.title })))
        : [];
      const steps = actPermOnly ? allSteps.filter((s) => s.isPermanent) : allSteps;
      if (!steps.length) {
        container.innerHTML = '<div class="muted small">액트 데이터를 불러오는 중...</div>';
        return;
      }
      const safeIdx = ((actIndex % steps.length) + steps.length) % steps.length;
      const s = steps[safeIdx];
      const isDone = shared && shared.completedSteps && shared.completedSteps.has(s.id);

      container.innerHTML = `
        <div class="wmh-row-between">
          <strong style="color:#f3cf82;font-size:12px">${esc(s.actTitle)} (${safeIdx + 1}/${steps.length})</strong>
          <div style="display:flex;gap:4px">
            <button type="button" class="wmh-mini-btn" id="hudActPrev">◀</button>
            <button type="button" class="wmh-mini-btn" id="hudActNext">▶</button>
          </div>
        </div>
        <div style="display:flex;align-items:center;justify-content:space-between;gap:6px;margin:6px 0">
          <label style="display:inline-flex;align-items:center;gap:5px;font-size:11px;color:#96a0b5;cursor:pointer">
            <input type="checkbox" id="hudActPermFilter" ${actPermOnly ? 'checked' : ''} /> 영구 보너스만
          </label>
          <button type="button" class="wmh-mini-btn ${isDone ? 'active' : ''}" id="hudActToggleDone">
            ${isDone ? '✓ 완료됨' : '완료 체크'}
          </button>
        </div>
        <div style="margin:6px 0 4px;font-size:14px;font-weight:800;color:#fff">
          ${esc(s.zoneKo)} <span style="font-size:11.5px;color:#96a0b5;font-weight:400">(${esc(s.zoneEn)})</span>
          ${s.permanentBonus ? `<span class="wmh-badge-green">${esc(s.permanentBonus)}</span>` : ''}
        </div>
        <div style="font-size:12.5px;color:#e6ecf7;margin-bottom:6px">${esc(s.objective)}</div>
        <div style="font-size:11.5px;color:#96a0b5">💡 ${esc(s.tip)}</div>
      `;
      container.querySelector('#hudActPrev').addEventListener('click', () => {
        actIndex--;
        renderPanelInto(container, titleEl, 'act', targetDoc);
      });
      container.querySelector('#hudActNext').addEventListener('click', () => {
        actIndex++;
        renderPanelInto(container, titleEl, 'act', targetDoc);
      });
      container.querySelector('#hudActPermFilter').addEventListener('change', (e) => {
        actPermOnly = e.target.checked;
        actIndex = 0;
        renderPanelInto(container, titleEl, 'act', targetDoc);
      });
      container.querySelector('#hudActToggleDone').addEventListener('click', () => {
        if (shared && shared.completedSteps) {
          if (shared.completedSteps.has(s.id)) shared.completedSteps.delete(s.id);
          else {
            shared.completedSteps.add(s.id);
            actIndex++;
          }
          localStorage.setItem('exilepulse_act_done', JSON.stringify(Array.from(shared.completedSteps)));
          renderPanelInto(container, titleEl, 'act', targetDoc);
        }
      });
      return;
    }

    if (mode === 'cheat') {
      const secs = (shared && shared.cheatsheet && shared.cheatsheet.sections) || [];
      if (!secs.length) {
        container.innerHTML = '<div class="muted small">치트시트 로딩 중...</div>';
        return;
      }
      const cur = secs[cheatIndex % secs.length];
      container.innerHTML = `
        <div style="display:flex;gap:4px;flex-wrap:wrap;margin-bottom:8px">
          ${secs.map((sec, i) => `<button type="button" class="wmh-mini-btn ${i === cheatIndex % secs.length ? 'active' : ''}" data-cidx="${i}">${esc(sec.title.split('(')[0].trim())}</button>`).join('')}
        </div>
        <div style="display:flex;flex-direction:column;gap:6px">
          ${(cur.items || []).map((it) => `
            <div class="wmh-cheat-item ${esc(it.level || 'info')}">
              <div class="wmh-cheat-tag">${esc(it.tag)}</div>
              <div>${esc(it.text)}</div>
            </div>
          `).join('')}
        </div>
      `;
      container.querySelectorAll('button[data-cidx]').forEach((b) => {
        b.addEventListener('click', () => {
          cheatIndex = Number(b.getAttribute('data-cidx'));
          renderPanelInto(container, titleEl, 'cheat', targetDoc);
        });
      });
      return;
    }

    if (mode === 'price' || mode === 'waystone') {
      const isWs = mode === 'waystone';
      const defaultSample = (shared && shared.samples)
        ? (isWs ? shared.samples.find((s) => s.id.includes('waystone')) : shared.samples[0])
        : null;

      container.innerHTML = `
        <textarea id="hudQuickInput" rows="3" class="wmh-textarea" placeholder="${isWs ? '게임에서 경로석 Ctrl+C → 아래 붙여넣기 클릭' : '게임에서 아이템 Ctrl+C → 아래 붙여넣기 클릭'}">${esc(defaultSample ? defaultSample.text : '')}</textarea>
        <div style="display:flex;gap:5px;flex-wrap:wrap;margin:6px 0">
          <button type="button" class="wmh-mini-btn active" id="hudClipPaste">📋 클립보드 붙여넣기</button>
          <button type="button" class="wmh-mini-btn" id="hudRunAnalyze">분석</button>
          ${!isWs ? `
            <button type="button" class="wmh-mini-btn" data-roll="0.85">-15%</button>
            <button type="button" class="wmh-mini-btn" data-roll="1.0">현재</button>
            <button type="button" class="wmh-mini-btn" data-roll="1.1">+10%</button>
          ` : ''}
          <button type="button" class="wmh-mini-btn" id="hudClearAnalyze">지우기</button>
        </div>
        <div id="hudQuickResult" class="wmh-result-box"></div>
      `;

      const inputEl = container.querySelector('#hudQuickInput');
      const resBox = container.querySelector('#hudQuickResult');
      let rollScale = 1.0;

      const run = () => {
        const txt = inputEl.value.trim();
        if (!txt || !shared) {
          resBox.innerHTML = '<div class="muted small">아이템 또는 경로석 텍스트를 붙여넣으세요.</div>';
          return;
        }
        const parsed = window.ExileParser.parseItem(txt, shared.modWeights, shared.waystones, shared.enabledWaystoneRules);
        if (!parsed) return;

        if (parsed.isWaystone) {
          const badge = parsed.fatalDangerCount > 0
            ? `<div class="wmh-verdict fatal">⛔ 위험 경로석 — 치명 ${parsed.fatalDangerCount} · 주의 ${parsed.warnDangerCount}</div>`
            : (parsed.warnDangerCount > 0
              ? `<div class="wmh-verdict warn">⚠ 주의 경로석 — 주의 ${parsed.warnDangerCount}개</div>`
              : '<div class="wmh-verdict safe">✓ 안전 경로석 (진행 가능)</div>');
          resBox.innerHTML = badge + parsed.mods.map((m) => `
            <div style="font-size:11.5px;margin-top:4px;color:${m.danger && m.danger.level === 'fatal' ? '#ff8e96' : (m.danger && m.danger.level === 'warn' ? '#f3cf82' : '#cfd7e6')}">
              • ${esc(m.text)}
            </div>
          `).join('');
        } else {
          if (rollScale !== 1.0) {
            parsed.mods.forEach((m) => {
              if (m.hasNumericValue) m.minValue = Math.max(0.5, Math.round(m.originalValue * rollScale * 10) / 10);
            });
          }
          const ev = window.ExilePricing.evaluateItem(parsed, shared.currencies);
          const bpo = formatBpoTag(ev);
          resBox.innerHTML = `
            <div style="display:flex;justify-content:space-between;align-items:center;gap:6px;margin-bottom:4px">
              <div>
                <strong style="color:#f3cf82;font-size:18px">${esc(ev.formatted.primary)}</strong>
                <span style="color:#67d3f5;font-size:11.5px;margin-left:6px">${esc(ev.formatted.secondary)}</span>
              </div>
              <button type="button" class="wmh-mini-btn" id="hudCopyBpo" title="판매 탭 가격 태그 복사">${esc(bpo)} 복사</button>
            </div>
            <div style="font-size:11.5px;color:#7ae8a8;margin-bottom:4px">${esc(parsed.name)} · 접두 ${parsed.prefixCount}/3 · 접미 ${parsed.suffixCount}/3</div>
            <div style="font-size:11px;color:#96a0b5;margin-bottom:5px">${esc(parsed.craftingHint || '')}</div>
            ${parsed.mods.map((m) => `<div style="font-size:11.5px;color:#e6ecf7;margin-top:2px">• [${esc(m.tierLabel || '옵션')}] ${esc(m.text)}</div>`).join('')}
          `;
          const copyBtn = resBox.querySelector('#hudCopyBpo');
          if (copyBtn) {
            copyBtn.addEventListener('click', async () => {
              try {
                await (targetDoc.defaultView || window).navigator.clipboard.writeText(bpo);
                copyBtn.textContent = '✓ 복사됨!';
              } catch (_) {}
            });
          }
        }
      };

      container.querySelector('#hudClipPaste').addEventListener('click', async () => {
        try {
          const clip = await (targetDoc.defaultView || window).navigator.clipboard.readText();
          if (clip) {
            inputEl.value = clip;
            rollScale = 1.0;
            run();
          }
        } catch (_) {
          inputEl.focus();
          resBox.innerHTML = '<div class="muted small">브라우저 권한 제한 시 입력창에서 직접 Ctrl+V 해주세요.</div>';
        }
      });

      container.querySelectorAll('button[data-roll]').forEach((rb) => {
        rb.addEventListener('click', () => {
          rollScale = Number(rb.getAttribute('data-roll')) || 1.0;
          run();
        });
      });

      container.querySelector('#hudRunAnalyze').addEventListener('click', run);
      container.querySelector('#hudClearAnalyze').addEventListener('click', () => { inputEl.value = ''; resBox.innerHTML = ''; });
      inputEl.addEventListener('paste', () => setTimeout(() => { rollScale = 1.0; run(); }, 30));
      run();
      return;
    }

    if (mode === 'chat') {
      const msgs = (shared && shared.chatMessages) || [];
      container.innerHTML = `
        <div style="font-size:10.5px;color:#f3cf82;margin-bottom:5px">⚠ 자유 수다방 (버스·대리·거래 사기 미보장)</div>
        <div id="hudChatFeed" class="wmh-chat-feed">
          ${msgs.slice(-18).map((m) => `
            <div style="margin-bottom:3px">
              <span style="color:#6b7790;font-size:10.5px">[${esc(m.sentAt || '')}]</span>
              <strong style="color:${m.isSystem ? '#f3cf82' : '#67d3f5'}">${esc(m.nickname)}:</strong>
              <span>${esc(m.text)}</span>
              ${m.scamWarning ? ' <span style="color:#ff8e96;font-weight:700">[⚠ 사기 미보장]</span>' : ''}
            </div>
          `).join('')}
        </div>
        <div style="display:flex;gap:5px;margin-top:6px">
          <input id="hudChatInput" type="text" class="wmh-input" placeholder="메시지 입력 후 Enter..." />
          <button type="button" class="wmh-mini-btn active" id="hudChatSendBtn">전송</button>
        </div>
      `;
      const feed = container.querySelector('#hudChatFeed');
      feed.scrollTop = feed.scrollHeight;
      const inp = container.querySelector('#hudChatInput');
      const sendFn = async () => {
        const val = inp.value.trim();
        if (!val) return;
        inp.value = '';
        if (shared && typeof shared.sendLoungeMessage === 'function') {
          await shared.sendLoungeMessage(val);
          setTimeout(() => renderPanelInto(container, titleEl, 'chat', targetDoc), 250);
        }
      };
      container.querySelector('#hudChatSendBtn').addEventListener('click', sendFn);
      inp.addEventListener('keydown', (e) => { if (e.key === 'Enter') sendFn(); });
    }
  }

  async function openAlwaysOnTopPip(initialMode, startAsBar) {
    if (!('documentPictureInPicture' in window)) {
      alert('이 브라우저는 "항상 위 미니창(Document PiP)"을 지원하지 않습니다.\nChrome 또는 Edge 최신 버전(PC)에서 사용하시거나, 화면 내 미니 패널을 드래그해 사용하세요!');
      return;
    }

    try {
      if (pipWindow && !pipWindow.closed) {
        pipWindow.focus();
        return;
      }

      const barW = 490;
      const barH = 54;
      let expandedW = 440;
      let expandedH = 385;
      let isBarCollapsed = Boolean(startAsBar);

      pipWindow = await window.documentPictureInPicture.requestWindow({
        width: isBarCollapsed ? barW : expandedW,
        height: isBarCollapsed ? barH : expandedH
      });

      const doc = pipWindow.document;
      doc.title = 'ExilePulse Always-on-Top Overlay';
      const style = doc.createElement('style');
      style.textContent = `
        :root { color-scheme: dark; }
        * { box-sizing: border-box; }
        body { margin: 0; background: #0e121b; color: #eef1f7; font-family: "Malgun Gothic", "Segoe UI", sans-serif; font-size: 12.5px; overflow: hidden; }
        .pip-bar { display: flex; align-items: center; justify-content: space-between; gap: 4px; padding: 6px 8px; background: #151b29; border-bottom: 1px solid rgba(223,184,107,0.45); flex-wrap: nowrap; white-space: nowrap; }
        .pip-left, .pip-right { display: flex; align-items: center; gap: 4px; }
        .pip-logo { background: #dfb86b; color: #101218; font-weight: 800; font-size: 11px; padding: 2px 7px; border-radius: 99px; margin-right: 2px; }
        .wmh-mini-btn { padding: 3px 7px; border-radius: 6px; border: 1px solid #33405c; background: #1c2436; color: #d6ddea; font-size: 11px; font-weight: 600; cursor: pointer; white-space: nowrap; }
        .wmh-mini-btn.active, .wmh-mini-btn:hover { border-color: #dfb86b; color: #f3cf82; background: rgba(223,184,107,0.16); }
        .pip-content { padding: 10px 11px; overflow-y: auto; height: calc(100vh - 42px); }
        .pip-content.collapsed { display: none; }
        .wmh-row-between { display: flex; justify-content: space-between; align-items: center; gap: 6px; }
        .wmh-badge-green { display: inline-block; margin-left: 6px; padding: 1px 6px; border-radius: 99px; font-size: 10.5px; background: rgba(88,214,141,0.18); color: #7ae8a8; border: 1px solid rgba(88,214,141,0.4); }
        .wmh-cheat-item { padding: 7px 9px; border-radius: 6px; background: #141a26; border: 1px solid #2a354d; font-size: 11.5px; }
        .wmh-cheat-item.good { border-color: rgba(88,214,141,0.45); }
        .wmh-cheat-item.danger { border-color: rgba(241,106,115,0.5); }
        .wmh-cheat-tag { font-weight: 700; font-size: 10.5px; color: #f3cf82; margin-bottom: 2px; }
        .wmh-textarea { width: 100%; background: #0a0d14; color: #eef1f7; border: 1px solid #2e3a54; border-radius: 6px; padding: 7px; font-size: 11.5px; font-family: Consolas, "Malgun Gothic", monospace; }
        .wmh-input { flex: 1; background: #0a0d14; color: #eef1f7; border: 1px solid #2e3a54; border-radius: 6px; padding: 5px 8px; font-size: 12px; }
        .wmh-chat-feed { height: 220px; overflow-y: auto; background: #0a0d14; border: 1px solid #242d40; border-radius: 6px; padding: 7px; font-size: 11.5px; }
        .wmh-verdict { padding: 6px 8px; border-radius: 6px; font-weight: 700; font-size: 12px; margin-bottom: 5px; }
        .wmh-verdict.fatal { background: rgba(241,106,115,0.2); border: 1px solid #f16a73; color: #ff8e96; }
        .wmh-verdict.warn { background: rgba(223,184,107,0.2); border: 1px solid #dfb86b; color: #f3cf82; }
        .wmh-verdict.safe { background: rgba(88,214,141,0.18); border: 1px solid #58d68d; color: #7ae8a8; }
        .muted { color: #96a0b5; }
      `;
      doc.head.appendChild(style);

      let curPipMode = initialMode || 'act';
      doc.body.innerHTML = `
        <div class="pip-bar">
          <div class="pip-left">
            <span class="pip-logo">EP</span>
            <button type="button" class="wmh-mini-btn" data-pm="price">시세</button>
            <button type="button" class="wmh-mini-btn" data-pm="waystone">지도</button>
            <button type="button" class="wmh-mini-btn" data-pm="act">액트</button>
            <button type="button" class="wmh-mini-btn" data-pm="chat">수다방</button>
            <button type="button" class="wmh-mini-btn" data-pm="cheat">치트</button>
          </div>
          <div class="pip-right">
            <button type="button" class="wmh-mini-btn" id="pipBarToggle" title="가로 미니 바 형태로 접기/펼치기">▲ 바</button>
            <button type="button" class="wmh-mini-btn" data-sz="360,300" title="작게">소</button>
            <button type="button" class="wmh-mini-btn" data-sz="440,385" title="보통">중</button>
            <button type="button" class="wmh-mini-btn" data-sz="540,480" title="크게">대</button>
          </div>
        </div>
        <div id="pipContent" class="pip-content"></div>
      `;

      const contentEl = doc.getElementById('pipContent');
      const barToggleBtn = doc.getElementById('pipBarToggle');

      const applyBarState = () => {
        contentEl.classList.toggle('collapsed', isBarCollapsed);
        barToggleBtn.textContent = isBarCollapsed ? '▼ 열기' : '▲ 바';
        barToggleBtn.classList.toggle('active', isBarCollapsed);
        const chromePadW = Math.max(0, pipWindow.outerWidth - pipWindow.innerWidth);
        const chromePadH = Math.max(0, pipWindow.outerHeight - pipWindow.innerHeight);
        try {
          if (isBarCollapsed) {
            pipWindow.resizeTo(barW + chromePadW, barH + chromePadH);
          } else {
            pipWindow.resizeTo(expandedW + chromePadW, expandedH + chromePadH);
          }
        } catch (_) {}
      };

      const switchPip = (m, toggleCollapseIfSame) => {
        if (toggleCollapseIfSame && !isBarCollapsed && curPipMode === m) {
          isBarCollapsed = true;
          applyBarState();
          return;
        }
        curPipMode = m;
        if (isBarCollapsed) {
          isBarCollapsed = false;
          applyBarState();
        }
        doc.querySelectorAll('button[data-pm]').forEach((b) => b.classList.toggle('active', b.getAttribute('data-pm') === m));
        renderPanelInto(contentEl, null, m, doc);
      };

      doc.querySelectorAll('button[data-pm]').forEach((b) => {
        b.addEventListener('click', () => switchPip(b.getAttribute('data-pm'), true));
      });

      barToggleBtn.addEventListener('click', () => {
        isBarCollapsed = !isBarCollapsed;
        applyBarState();
        if (!isBarCollapsed) {
          doc.querySelectorAll('button[data-pm]').forEach((b) => b.classList.toggle('active', b.getAttribute('data-pm') === curPipMode));
          renderPanelInto(contentEl, null, curPipMode, doc);
        }
      });

      doc.querySelectorAll('button[data-sz]').forEach((b) => {
        b.addEventListener('click', () => {
          const [w, h] = b.getAttribute('data-sz').split(',').map(Number);
          expandedW = w;
          expandedH = h;
          isBarCollapsed = false;
          applyBarState();
        });
      });

      if (isBarCollapsed) {
        applyBarState();
      } else {
        switchPip(curPipMode, false);
      }

      const refreshTimer = pipWindow.setInterval(() => {
        if (!isBarCollapsed && curPipMode === 'chat') {
          const inp = doc.getElementById('hudChatInput');
          if (doc.activeElement !== inp) {
            renderPanelInto(contentEl, null, 'chat', doc);
          }
        }
      }, 2500);

      pipWindow.addEventListener('pagehide', () => {
        pipWindow.clearInterval(refreshTimer);
        pipWindow = null;
      });
    } catch (err) {
      console.warn('Document PiP error:', err);
    }
  }

  window.ExileWebHud = { openAlwaysOnTopPip };
  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', mountWebDock);
  } else {
    mountWebDock();
  }
})();

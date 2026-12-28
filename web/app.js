(function () {
  const BRIDGE_BASE = /^4829[0-9]$/.test(window.location.port) ? '' : 'http://127.0.0.1:48290';
  const DATA_PREFIX = '../data/';

  const state = {
    manifest: null,
    currencies: null,
    modWeights: null,
    waystones: null,
    cheatsheet: null,
    actsData: null,
    samples: [],
    currentItem: null,
    enabledWaystoneRules: new Set(),
    whispers: [],
    activeAct: 1,
    completedSteps: new Set(JSON.parse(localStorage.getItem('exilepulse_act_done') || '[]')),
    bridgeOnline: false,
    bridgeInfo: null,
    activeLeague: '',
    overlaySecurableOnly: true,
    currentZone: '',
    chatChannel: 'general',
    chatClientId: localStorage.getItem('exilepulse_chat_cid') || ('u_' + Math.random().toString(36).slice(2, 8)),
    chatMessages: [],
    chatBroadcast: null,
    chatClearedBeforeId: JSON.parse(localStorage.getItem('exilepulse_chat_clear_ids') || '{}'),
    mutedUsers: new Set(JSON.parse(localStorage.getItem('exilepulse_muted_users') || '[]')),
    onlyInGameCtrlD: true,
    autoSendTradeWhisper: false,
    stashTabs: [],
    selectedStashTabs: new Set(),
    stashEval: null,
    stashCustomJson: '',
    stashWebFallback: false,
    stashPricesCatalog: null,
    demoStashData: null,
    
    webFarmRuns: 0,
    webOAuthToken: sessionStorage.getItem('exilepulse_poe_token') || '',
    webOAuthAccount: sessionStorage.getItem('exilepulse_poe_acct') || '',
    webLiveTabsCache: null,
    chatWs: null
  };

  window.__EXILE_SHARED__ = state;

  async function fetchJson(url) {
    const res = await fetch(url, { cache: 'no-store' });
    if (!res.ok) throw new Error(`HTTP ${res.status}`);
    return res.json();
  }

  async function init() {
    bindTabs();
    bindLoungeChat();
    bindPriceEvents();
    bindStashEvents();
    bindWaystoneEvents();
    bindTradeEvents();
    bindActEvents();
    bindCurrencyEvents();
    bindCompanionEvents();

    try {
      const [manifest, currencies, modWeights, waystones, cheatsheet, actsData, samples] = await Promise.all([
        fetchJson(DATA_PREFIX + 'manifest.json'),
        fetchJson(DATA_PREFIX + 'currencies.json'),
        fetchJson(DATA_PREFIX + 'mod_weights.json'),
        fetchJson(DATA_PREFIX + 'waystone_mods.json'),
        fetchJson(DATA_PREFIX + 'cheatsheet_poe2.json'),
        fetchJson(DATA_PREFIX + 'acts_poe2.json'),
        fetchJson(DATA_PREFIX + 'sample_items.json')
      ]);

      state.manifest = manifest;
      state.currencies = currencies;
      state.stashPricesCatalog=await fetchJson(DATA_PREFIX+"stash_prices.json");
      state.modWeights = modWeights;
      state.waystones = waystones;
      state.cheatsheet = cheatsheet;
      state.actsData = actsData;
      state.samples = samples;

      const savedWs = localStorage.getItem('exilepulse_ws_rules');
      if (savedWs) {
        JSON.parse(savedWs).forEach((id) => state.enabledWaystoneRules.add(id));
      } else {
        (waystones.rules || []).forEach((r) => {
          if (r.defaultEnabled) state.enabledWaystoneRules.add(r.id);
        });
      }

      document.getElementById('dataVersionBadge').textContent = 'v' + manifest.dataVersion;
      document.getElementById('sideDataVer').textContent = manifest.dataVersion;
      document.getElementById('footerUpdated').textContent = '데이터 갱신: ' + manifest.updatedAt;

      renderSamples();
      await loadServerPrefs();
      renderWaystoneRules();
      renderCheatSheet();
      renderCurrencies();
      renderActs();
      await initStashTab();

      // Default Waystone tab sample
      const wsSample = samples.find((s) => s.id.includes('waystone'));
      if (wsSample) {
        document.getElementById('waystoneInput').value = wsSample.text;
        evaluateWaystoneTab();
      }

      const hashMode = window.location.hash || '';
      if (hashMode.startsWith('#from=overlay')) {
        const loaded = await loadFromOverlayBridge(true);
        if (!loaded && samples.length) {
          document.getElementById('itemInput').value = samples[0].text;
          analyzeText(samples[0].text);
        }
      } else {
        const hashItem = readItemFromHash();
        if (hashItem) {
          document.getElementById('itemInput').value = hashItem;
          analyzeText(hashItem);
          runLiveTradeLookup();
        } else if (samples.length) {
          document.getElementById('itemInput').value = samples[0].text;
          analyzeText(samples[0].text);
        }
      }
    } catch (err) {
      console.error('Data load error:', err);
      document.getElementById('emptyPriceState').innerHTML =
        `<h3>데이터 로드 실패</h3><p class="muted">로컬 브릿지(ExilePulse.exe)를 통해 http://127.0.0.1:48290 으로 접속해 주세요. (${err.message})</p>`;
    }

    pollBridgeStatus();
    pollWhispers();
    pollChatMessages();
    connectRemoteChatWebSocket();

    // Smart Visibility-Aware Polling: pauses automatically when browser tab is hidden to save bandwidth & server quota!
    setInterval(() => {
      if (document.hidden) return;
      pollBridgeStatus();
      pollWhispers();
      if (!state.chatWs || state.chatWs.readyState !== 1) {
        pollChatMessages();
      }
    }, 3000);

    document.addEventListener('visibilitychange', () => {
      if (!document.hidden) {
        pollBridgeStatus();
        pollWhispers();
        pollChatMessages();
      }
    });
  }

  function readItemFromHash() {
    const h = window.location.hash || '';
    if (h.startsWith('#stash-auth=')) {
      switchTab('stash');
      const params = new URLSearchParams(h.slice(1));
      const msg = params.get('msg');
      if (msg) {
        const sub = document.getElementById('stashAuthSub');
        if (sub) sub.textContent = decodeURIComponent(msg);
      }
      initStashTab();
      return '';
    }
    if (h.startsWith('#item=')) {
      try { return decodeURIComponent(h.slice(6)); } catch (_) { return ''; }
    }
    return '';
  }

  async function loadFromOverlayBridge(autoSearch) {
    try {
      const snap = await fetchJson(BRIDGE_BASE + '/api/overlay/current');
      if (snap && snap.rawText) {
        if (snap.league) state.activeLeague = snap.league;
        switchTab('price');
        document.getElementById('itemInput').value = snap.rawText;
        analyzeText(snap.rawText);

        // Restore exact user checkboxes & slider values from ExilePulse.exe overlay!
        if (state.currentItem && Array.isArray(snap.mods)) {
          snap.mods.forEach((ms) => {
            const idx = Number(ms.index);
            if (idx >= 0 && idx < state.currentItem.mods.length) {
              state.currentItem.mods[idx].enabled = Boolean(ms.enabled);
              if (ms.minValue !== undefined && ms.minValue !== null) {
                state.currentItem.mods[idx].minValue = Number(ms.minValue);
              }
            }
          });
          state.overlayExactBase = Boolean(snap.exactBase);
          state.overlaySecurableOnly = Boolean(snap.securableOnly);
          renderItemWorkspace();
        }

        if (snap.tradeUrl) {
          document.getElementById('btnOpenTradeSite').href = snap.tradeUrl;
        }
        if (snap.liveResult && snap.liveResult.ok && snap.liveResult.listings && snap.liveResult.listings.length) {
          applyLiveTradeResultToDom(snap.liveResult);
        } else if (autoSearch) {
          runLiveTradeLookup();
        }
        return true;
      }
    } catch (_) {}
    return false;
  }

  window.addEventListener('hashchange', async () => {
    const h = window.location.hash || '';
    if (h.startsWith('#from=overlay')) {
      await loadFromOverlayBridge(true);
      return;
    }
    const hItem = readItemFromHash();
    if (hItem) {
      switchTab('price');
      document.getElementById('itemInput').value = hItem;
      analyzeText(hItem);
      runLiveTradeLookup();
    }
  });

  window.addEventListener('paste', (e) => {
    if (document.activeElement && (document.activeElement.tagName === 'TEXTAREA' || document.activeElement.tagName === 'INPUT')) {
      return;
    }
    const text = (e.clipboardData || window.clipboardData).getData('text');
    if (text && (text.includes('아이템') || text.includes('Rarity:'))) {
      switchTab('price');
      document.getElementById('itemInput').value = text;
      analyzeText(text);
    }
  });

  function switchTab(name) {
    document.querySelectorAll('.nav-tab').forEach((b) => b.classList.toggle('active', b.dataset.tab === name));
    document.querySelectorAll('.tab-panel').forEach((p) => p.classList.toggle('active', p.id === 'tab-' + name));
  }

  function bindTabs() {
    document.querySelectorAll('.nav-tab').forEach((btn) => {
      btn.addEventListener('click', () => switchTab(btn.dataset.tab));
    });
  }

  function renderSamples() {
    const bar = document.getElementById('sampleButtons');
    bar.innerHTML = '';
    state.samples.forEach((s) => {
      const btn = document.createElement('button');
      btn.className = 'chip';
      btn.textContent = s.title;
      btn.addEventListener('click', () => {
        document.getElementById('itemInput').value = s.text;
        analyzeText(s.text);
      });
      bar.appendChild(btn);
    });
  }

  function bindPriceEvents() {
    document.getElementById('btnParse').addEventListener('click', () => {
      analyzeText(document.getElementById('itemInput').value);
    });

    document.getElementById('itemInput').addEventListener('paste', () => {
      setTimeout(() => analyzeText(document.getElementById('itemInput').value), 30);
    });

    document.getElementById('btnClear').addEventListener('click', () => {
      document.getElementById('itemInput').value = '';
      state.currentItem = null;
      document.getElementById('priceWorkspace').classList.add('hidden');
      document.getElementById('emptyPriceState').classList.remove('hidden');
    });

    document.getElementById('btnPullClipboard').addEventListener('click', async () => {
      const ok = await loadFromOverlayBridge(true);
      if (ok) return;
      try {
        const data = await fetchJson(BRIDGE_BASE + '/api/clipboard');
        if (data && data.text) {
          document.getElementById('itemInput').value = data.text;
          analyzeText(data.text);
          runLiveTradeLookup();
        } else {
          alert('오버레이에 저장된 최근 스캔 아이템이 없습니다. 인게임에서 Ctrl+D를 눌러보세요.');
        }
      } catch (_) {
        alert('로컬 ExilePulse.exe 동반 앱이 실행 중이 아닙니다.');
      }
    });

    document.querySelectorAll('.preset-bar .chip').forEach((chip) => {
      chip.addEventListener('click', () => {
        if (!state.currentItem) return;
        const preset = chip.dataset.preset;
        state.currentItem.mods.forEach((m) => {
          if (preset === 'smart') {
            m.enabled = state.currentItem.rarity === 'Unique' ? m.hasNumericValue : m.category !== 'low';
            m.minValue = m.originalValue;
          } else if (preset === 'loose') {
            m.minValue = Math.max(m.sliderMin, Math.round(m.originalValue * 0.85 * 10) / 10);
          } else if (preset === 'exact') {
            m.minValue = m.originalValue;
          } else if (preset === 'high') {
            m.minValue = Math.min(m.sliderMax, Math.round(m.originalValue * 1.1 * 10) / 10);
          } else if (preset === 'none') {
            m.enabled = false;
          }
        });
        renderItemWorkspace();
      });
    });

    document.getElementById('btnLiveTrade').addEventListener('click', runLiveTradeLookup);
  }

  function analyzeText(rawText) {
    const parsed = window.ExileParser.parseItem(rawText, state.modWeights, state.waystones, state.enabledWaystoneRules);
    if (!parsed) return;
    state.currentItem = parsed;
    document.getElementById('emptyPriceState').classList.add('hidden');
    document.getElementById('priceWorkspace').classList.remove('hidden');
    document.getElementById('liveTradeNotice').classList.add('hidden');
    renderItemWorkspace();
  }

  function renderItemWorkspace() {
    const item = state.currentItem;
    if (!item) return;

    const evalRes = window.ExilePricing.evaluateItem(item, state.currencies);

    const card = document.getElementById('itemCard');
    card.className = 'item-card rarity-' + item.rarity.toLowerCase();
    const rarityLabelMap = { Unique: '고유', Rare: '희귀', Magic: '마법', Currency: '화폐', Normal: '일반' };
    document.getElementById('itemRarityTag').textContent = item.isWaystone ? '경로석' : (rarityLabelMap[item.rarity] || item.rarity);
    document.getElementById('itemName').textContent = item.name;
    document.getElementById('itemBase').textContent = item.baseType !== item.name ? item.baseType : (item.itemClass || '');

    const pills = [];
    if (item.waystoneTier) pills.push(`T${item.waystoneTier} 지도`);
    if (item.waystoneDropPct) pills.push(`드랍 +${item.waystoneDropPct}%`);
    if (item.itemLevel) pills.push(`ilvl ${item.itemLevel}`);
    if (item.quality) pills.push(`퀄리티 +${item.quality}%`);
    if (item.dps) pills.push(`DPS ${item.dps}`);
    if (item.energyShield) pills.push(`ES ${item.energyShield}`);
    if (item.armour) pills.push(`방어도 ${item.armour}`);
    if (item.evasion) pills.push(`회피 ${item.evasion}`);
    if (item.corrupted) pills.push('타락');
    document.getElementById('itemMetaPills').innerHTML = pills.map((p) => `<span class="meta-pill">${p}</span>`).join('');

    // Crafting Slot / Waystone Danger Banner
    const banner = document.getElementById('craftingBanner');
    const bTitle = document.getElementById('craftingBannerTitle');
    const bDesc = document.getElementById('craftingBannerDesc');
    const presetBar = document.getElementById('presetBar');
    const resultCol = document.getElementById('resultColumn');

    if (item.isWaystone) {
      banner.classList.remove('hidden');
      if (item.fatalDangerCount > 0) {
        banner.className = 'crafting-banner danger-fatal';
        bTitle.textContent = `⛔ 위험 경로석 — 치명 ${item.fatalDangerCount}개 · 주의 ${item.warnDangerCount}개 감지!`;
        bDesc.textContent = '내 빌드 설정 기준 치명 옵션이 포함되어 있습니다. 아래 빨간 강조 옵션을 확인하세요.';
      } else if (item.warnDangerCount > 0) {
        banner.className = 'crafting-banner danger-warn';
        bTitle.textContent = `⚠ 주의 경로석 — 주의 옵션 ${item.warnDangerCount}개`;
        bDesc.textContent = '치명 옵션은 없으나 연소/속도/카오스 피해 등에 주의하세요.';
      } else {
        banner.className = 'crafting-banner danger-safe';
        bTitle.textContent = '✓ 안전 경로석 — 위험 옵션 없음';
        bDesc.textContent = '쾌적하게 파밍할 수 있는 지도입니다.';
      }
      presetBar.classList.add('hidden');
      resultCol.classList.add('hidden');
    } else {
      presetBar.classList.remove('hidden');
      resultCol.classList.remove('hidden');
      if (item.craftingHint) {
        banner.classList.remove('hidden');
        banner.className = 'crafting-banner';
        const maxSide = item.rarity === 'Magic' ? 1 : 3;
        bTitle.textContent = item.rarity === 'Unique'
          ? '고유 아이템 재굴림 정보'
          : `크래프팅 슬롯 — 접두 ${item.prefixCount}/${maxSide} · 접미 ${item.suffixCount}/${maxSide}`;
        bDesc.textContent = item.craftingHint;
      } else {
        banner.classList.add('hidden');
      }
    }

    const modsEl = document.getElementById('modsList');
    modsEl.innerHTML = '';

    if (item.isWaystone) {
      item.mods.forEach((mod) => {
        const d = mod.danger;
        const sevClass = d ? d.level : 'safe';
        const sevLabel = d ? (d.level === 'fatal' ? '치명' : d.level === 'warn' ? '주의' : '참고') : '안전';
        const row = document.createElement('div');
        row.className = 'mod-row checked';
        if (sevClass === 'fatal') row.style.borderColor = '#f16a73';
        else if (sevClass === 'warn') row.style.borderColor = '#dfb86b';

        row.innerHTML = `
          <div class="mod-top">
            <span class="ws-sev ${sevClass === 'safe' ? 'info' : sevClass}">${sevLabel}</span>
            <span class="mod-text">${escapeHtml(mod.text)}</span>
          </div>
          ${d ? `<div class="muted small" style="margin-top:4px;padding-left:44px">↳ ${escapeHtml(d.name)}: ${escapeHtml(d.reason)}</div>` : ''}
        `;
        modsEl.appendChild(row);
      });
      return;
    }

    const affixKoMap = { prefix: '접두', suffix: '접미', implicit: '고정', unique: '고유' };

    item.mods.forEach((mod) => {
      const row = document.createElement('div');
      row.className = 'mod-row ' + (mod.enabled ? 'checked' : 'unchecked');

      const contrib = evalRes.modContributions[mod.uid] || 0;
      const impactText = !mod.enabled
        ? '제외됨'
        : (contrib > 0 ? `+${Math.round(contrib)} Ex` : '포함');

      const affixText = (affixKoMap[mod.affixType] || '옵션') + (mod.tierLabel ? ' ' + mod.tierLabel : '');
      const tierCls = mod.tierLabel ? mod.tierLabel.toLowerCase() : '';

      row.innerHTML = `
        <div class="mod-top">
          <input type="checkbox" class="mod-check" ${mod.enabled ? 'checked' : ''} />
          <span class="affix-pill ${tierCls}">${escapeHtml(affixText)}</span>
          <span class="mod-text">${escapeHtml(mod.text)}</span>
          <span class="mod-impact">${impactText}</span>
        </div>
        ${mod.hasNumericValue ? `
          <div class="mod-controls">
            <input type="range" class="mod-slider" min="${mod.sliderMin}" max="${mod.sliderMax}" step="${mod.originalValue < 10 ? '0.5' : '1'}" value="${mod.minValue}" />
            <input type="number" class="mod-num-input" value="${mod.minValue}" step="${mod.originalValue < 10 ? '0.5' : '1'}" />
            <span class="mod-orig">원본: ${mod.originalValue}</span>
          </div>
        ` : ''}
      `;

      const cb = row.querySelector('.mod-check');
      cb.addEventListener('change', () => {
        mod.enabled = cb.checked;
        renderItemWorkspace();
      });

      if (mod.hasNumericValue) {
        const slider = row.querySelector('.mod-slider');
        const numInput = row.querySelector('.mod-num-input');
        const impactEl = row.querySelector('.mod-impact');

        const updateVal = (v) => {
          const parsedVal = Number(v);
          if (Number.isNaN(parsedVal)) return;
          mod.minValue = parsedVal;
          if (!mod.enabled) {
            mod.enabled = true;
            cb.checked = true;
            row.className = 'mod-row checked';
          }
          slider.value = parsedVal;
          numInput.value = parsedVal;
          const liveEval = window.ExilePricing.evaluateItem(item, state.currencies);
          const liveContrib = liveEval.modContributions[mod.uid] || 0;
          impactEl.textContent = liveContrib > 0 ? `+${Math.round(liveContrib)} Ex` : '포함';
          updatePricingPanels(item, liveEval);
        };

        slider.addEventListener('input', (e) => updateVal(e.target.value));
        numInput.addEventListener('input', (e) => updateVal(e.target.value));
      }

      modsEl.appendChild(row);
    });

    updatePricingPanels(item, evalRes);
  }

  function updatePricingPanels(item, evalRes) {
    document.getElementById('priceMain').textContent = evalRes.formatted.primary;
    document.getElementById('priceSecondary').textContent = evalRes.formatted.secondary;
    document.getElementById('priceRangeText').textContent =
      `예상 거래 범위: ${evalRes.formattedLow.primary} ~ ${evalRes.formattedHigh.primary}`;
    document.getElementById('confidenceValue').textContent = evalRes.confidence + '%';

    const league = state.activeLeague || (state.manifest && state.manifest.league) || 'Standard';
    const tradeBtn = document.getElementById('btnOpenTradeSite');
    tradeBtn.href = window.ExilePricing.buildOfficialTradeUrl(item, league);
    if (window.ExilePricing.buildDirectTradeUrlAsync) {
      window.ExilePricing.buildDirectTradeUrlAsync(item, league).then((directUrl) => {
        if (state.currentItem === item && directUrl) {
          tradeBtn.href = directUrl;
        }
      }).catch(() => {});
    }

    renderSensitivityChart(evalRes);
    renderListings(evalRes.listings);
  }

  function renderSensitivityChart(evalRes) {
    const wrap = document.getElementById('sensitivityChart');
    const lbl = document.getElementById('curveTargetLabel');
    if (!evalRes.primaryMod || !evalRes.curvePoints.length) {
      lbl.textContent = '수치 옵션 없음';
      wrap.innerHTML = '<div class="muted small">수치형 옵션을 체크하면 수치별 가격 상승 곡선이 표시됩니다.</div>';
      return;
    }

    lbl.textContent = `기준: ${evalRes.primaryMod.ruleLabel} (현재 ${evalRes.primaryMod.minValue})`;
    const pts = evalRes.curvePoints;
    const maxEx = Math.max(...pts.map((p) => p.exalted), 10);
    const w = 420;
    const h = 120;
    const padX = 36;
    const padY = 22;

    const coords = pts.map((p, idx) => {
      const x = padX + (idx / (pts.length - 1)) * (w - padX * 2);
      const y = h - padY - (p.exalted / maxEx) * (h - padY * 2);
      return { ...p, x, y };
    });

    const pathD = coords.map((c, i) => `${i === 0 ? 'M' : 'L'} ${c.x.toFixed(1)} ${c.y.toFixed(1)}`).join(' ');
    const areaD = `${pathD} L ${coords[coords.length - 1].x.toFixed(1)} ${h - padY} L ${coords[0].x.toFixed(1)} ${h - padY} Z`;

    const divRate = (state.currencies && state.currencies.divineToExalted) || 145;
    wrap.innerHTML = `
      <svg viewBox="0 0 ${w} ${h}" width="100%" height="125" style="overflow:visible">
        <defs>
          <linearGradient id="curveGrad" x1="0" y1="0" x2="0" y2="1">
            <stop offset="0%" stop-color="#f3cf82" stop-opacity="0.38" />
            <stop offset="100%" stop-color="#f3cf82" stop-opacity="0.02" />
          </linearGradient>
        </defs>
        <path d="${areaD}" fill="url(#curveGrad)" />
        <path d="${pathD}" fill="none" stroke="#f3cf82" stroke-width="2.5" />
        ${coords.map((c) => {
          const shortP = window.ExilePricing.formatCurrency(c.exalted, divRate).primary;
          return `
            <circle cx="${c.x}" cy="${c.y}" r="${c.isCurrent ? 5.5 : 3.5}" fill="${c.isCurrent ? '#67d3f5' : '#f3cf82'}" stroke="#0c0e13" stroke-width="1.5" />
            <text x="${c.x}" y="${c.y - 9}" text-anchor="middle" fill="${c.isCurrent ? '#67d3f5' : '#eef1f7'}" font-size="10.5" font-weight="${c.isCurrent ? '700' : '400'}">${shortP}</text>
            <text x="${c.x}" y="${h - 4}" text-anchor="middle" fill="#96a0b5" font-size="10">${c.label} (${c.deltaPct >= 0 ? '+' : ''}${c.deltaPct}%)</text>
          `;
        }).join('')}
      </svg>
    `;
  }

  function renderListings(listings) {
    document.getElementById('listingsCount').textContent = listings.length;
    const body = document.getElementById('listingsBody');
    body.innerHTML = listings.map((l) => `
      <tr>
        <td class="price-cell">${escapeHtml(l.priceText)} <div class="muted" style="font-size:11px;font-weight:400">${escapeHtml(l.priceSub)}</div></td>
        <td>${escapeHtml(l.summary)}</td>
        <td class="muted">${escapeHtml(l.listedAt)}</td>
        <td class="muted">${escapeHtml(l.seller)}</td>
      </tr>
    `).join('');
  }

  function applyLiveTradeResultToDom(data) {
    const notice = document.getElementById('liveTradeNotice');
    if (notice) notice.classList.remove('hidden');
    if (data.tradeUrl) {
      document.getElementById('btnOpenTradeSite').href = data.tradeUrl;
    }
    if (data.ok && data.listings && data.listings.length) {
      const originLbl = data.originLabel || '한국 공식 거래소';
      const badge = document.getElementById('pricingModeBadge');
      if (badge) badge.textContent = originLbl + ' 실시간';
      if (data.primaryText) {
        const pMain = document.getElementById('priceMain');
        const pSec = document.getElementById('priceSecondary');
        const pRng = document.getElementById('priceRangeText');
        if (pMain) pMain.textContent = data.primaryText;
        if (pSec) pSec.textContent = data.secondaryText || '';
        if (pRng) pRng.textContent = data.rangeText || '';
      }
      if (notice) {
        notice.textContent = `${originLbl}에서 총 ${Number(data.total || 0).toLocaleString()}건 중 상위 ${data.listings.length}건을 불러왔습니다.`;
      }
      renderListings(data.listings);
    } else if (notice) {
      notice.textContent = data.message || '공식 거래소 응답이 제한되었거나 일치 매물이 없어 로컬 참고가 결과를 유지합니다.';
    }
  }

  async function runLiveTradeLookup() {
    if (!state.currentItem) return;
    const notice = document.getElementById('liveTradeNotice');
    notice.classList.remove('hidden');
    notice.textContent = '로컬 브릿지를 통해 한국 공식 PoE2 Trade API에 조회 중...';

    try {
      const payload = window.ExilePricing.buildTradeSearchPayload(state.currentItem);
      const isKr = /[\uAC00-\uD7A3]/.test((state.currentItem.rawText || '') + (state.currentItem.name || ''));
      const modOverrides = (state.currentItem.mods || []).map((m, idx) => ({
        index: idx,
        enabled: Boolean(m.enabled),
        minValue: Number(m.minValue) || 0
      }));
      const reqBody = {
        league: state.activeLeague || (state.manifest && state.manifest.league) || 'Standard',
        isKorean: isKr,
        rawText: state.currentItem.rawText || '',
        modOverrides,
        exactBase: Boolean(state.overlayExactBase),
        securableOnly: Boolean(state.overlaySecurableOnly),
        payload
      };
      const res = await fetch(BRIDGE_BASE + '/api/trade/search', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(reqBody)
      });
      const data = await res.json();
      applyLiveTradeResultToDom(data);
    } catch (_) {
      notice.textContent = '로컬 ExilePulse.exe 실행 시 CORS 없이 한국 공식 거래소(poe.kakaogames.com) 실시간 조회가 활성화됩니다.';
    }
  }

  // STASH NET WORTH & GGG OAUTH 2.1 PKCE (Pure Web via Cloudflare Worker Proxy + Local Bridge)
  function getPublicRedirectUri() {
    if (!BRIDGE_BASE) return window.location.origin+'/oauth/callback';
    if (window.location.protocol === 'https:') {
      return window.location.origin + window.location.pathname;
    }
    return 'https://sinja15995478-bot.github.io/mapoe2/web/';
  }

  function getPoeProxyBase() {
    return getChatApiBase();
  }

  function base64UrlEncode(bytes) {
    let bin = '';
    bytes.forEach((b) => { bin += String.fromCharCode(b); });
    return btoa(bin).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  }

  async function startWebOAuthFlow() {
    const cid = (state.manifest && state.manifest.oauthClientId || '').trim();
    const scopes = (state.manifest && state.manifest.oauthScopes) || 'account:profile account:stashes';
    const redirectUri = getPublicRedirectUri();
    const guideUri = document.getElementById('guideRedirectUri');
    if (guideUri) guideUri.textContent = redirectUri;

    if (!cid) {
      document.getElementById('stashOAuthGuideBox').classList.remove('hidden');
      document.getElementById('stashAuthSub').textContent =
        'data/manifest.json의 oauthClientId에 GGG 승인 client_id를 입력하면 웹에서 바로 PoE 로그인 연동이 열립니다.';
      return;
    }

    if (!BRIDGE_BASE) {
      try {
        const data=await fetchJson('/api/stash/auth/start');
        if(!data.ok || !data.authUrl) throw Error(data.error || '연동 설정을 확인하세요.');
        window.location.assign(data.authUrl);
      } catch(e) { document.getElementById('stashAuthSub').textContent=e.message; }
      return;
    }
    const verifierBytes = new Uint8Array(32);
    crypto.getRandomValues(verifierBytes);
    const verifier = base64UrlEncode(verifierBytes);
    const hashBuf = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(verifier));
    const challenge = base64UrlEncode(new Uint8Array(hashBuf));
    const stateBytes = new Uint8Array(16);
    crypto.getRandomValues(stateBytes);
    const oauthState = base64UrlEncode(stateBytes);

    sessionStorage.setItem('exilepulse_pkce_verifier', verifier);
    sessionStorage.setItem('exilepulse_pkce_state', oauthState);

    const authUrl = 'https://www.pathofexile.com/oauth/authorize?' + new URLSearchParams({
      client_id: cid,
      response_type: 'code',
      scope: scopes,
      state: oauthState,
      redirect_uri: redirectUri,
      code_challenge: challenge,
      code_challenge_method: 'S256'
    }).toString();

    window.location.href = authUrl;
  }

  async function checkWebOAuthCallback() {
    const params = new URLSearchParams(window.location.search);
    const code = params.get('code');
    const st = params.get('state');
    if (!code || !st) return;

    const expectedState = sessionStorage.getItem('exilepulse_pkce_state');
    const verifier = sessionStorage.getItem('exilepulse_pkce_verifier');
    sessionStorage.removeItem('exilepulse_pkce_state');
    sessionStorage.removeItem('exilepulse_pkce_verifier');
    window.history.replaceState({}, '', window.location.pathname + '#stash');
    switchTab('stash');

    if (st !== expectedState || !verifier) {
      document.getElementById('stashAuthSub').textContent = 'OAuth state 검증 실패 — 다시 로그인해 주세요.';
      return;
    }

    try {
      const tokRes = await fetch(getPoeProxyBase() + '/api/poe/token', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          client_id: (state.manifest && state.manifest.oauthClientId) || '',
          code,
          code_verifier: verifier,
          redirect_uri: getPublicRedirectUri(),
          scope: (state.manifest && state.manifest.oauthScopes) || 'account:profile account:stashes'
        })
      });
      const tok = await tokRes.json();
      if (!tok.access_token) {
        document.getElementById('stashAuthSub').textContent = '토큰 교환 실패: ' + (tok.error_description || tok.error || '알 수 없는 오류');
        return;
      }

      state.webOAuthToken = tok.access_token;
      sessionStorage.setItem('exilepulse_poe_token', tok.access_token);

      const profRes = await fetch(getPoeProxyBase() + '/api/poe/profile', {
        headers: { Authorization: 'Bearer ' + tok.access_token }
      });
      const prof = await profRes.json();
      state.webOAuthAccount = (prof && prof.name) || 'PoE Account';
      sessionStorage.setItem('exilepulse_poe_acct', state.webOAuthAccount);
    } catch (err) {
      document.getElementById('stashAuthSub').textContent = 'OAuth 연동 오류: ' + err.message;
    }
  }

  function bindStashEvents() {
    document.getElementById('btnStashOAuthLogin').addEventListener('click', () => startWebOAuthFlow());

    document.getElementById('btnStashLogout').addEventListener('click', async () => {
      state.webOAuthToken = '';
      state.webOAuthAccount = '';
      state.bridgeAccount=null;state.selectedStashTabs.clear();
      state.webLiveTabsCache = null;
      sessionStorage.removeItem('exilepulse_poe_token');
      sessionStorage.removeItem('exilepulse_poe_acct');
      try {
        await fetch(BRIDGE_BASE + '/api/stash/auth/logout', { method: 'POST', body: '{}' });
      } catch (_) {}
      await initStashTab();
    });

    document.getElementById('btnStashOAuthGuide').addEventListener('click', () => {
      document.getElementById('stashOAuthGuideBox').classList.toggle('hidden');
    });

    document.getElementById('btnStashToggleImport').addEventListener('click', () => {
      document.getElementById('stashImportBox').classList.toggle('hidden');
    });

    document.getElementById('btnStashApplyJson').addEventListener('click', async () => {
      state.stashCustomJson = document.getElementById("stashCustomJsonInput").value.trim() || " ";
      await evaluateStash();
    });

    document.getElementById('btnStashClearJson').addEventListener('click', async () => {
      state.stashCustomJson = '';
      document.getElementById('stashCustomJsonInput').value = '';
      document.getElementById('stashImportBox').classList.add('hidden');
      await evaluateStash();
    });

    document.getElementById('btnStashRefresh').addEventListener('click', () => initStashTab());

    for(const [id,op] of Object.entries({farmStart:'start',farmPause:'pause',farmEnd:'end',btnStashSnapshot:'save'}))
      elFarm(id).onclick=()=>farmAction(op);
    setInterval(()=>{
      if(!state.stashEval)return;
      try{const s=journal(state.stashEval,'read');if(s.status==='running')elFarm('farmClock').textContent='측정 중  '+clockText(s.elapsed)}catch{}
    },1000);
    document.getElementById('btnStashFarmSim').addEventListener('click', async () => {
      if(state.stashEval?.sourceMode!=="demo" || state.webOAuthToken || state.bridgeAccount)return;
      const attempt=++stashRequest;
      if (state.stashWebFallback && state.demoStashData) {
        state.webFarmRuns++;
        const addDrop = (tabId, typeLine, nameKo, qty) => {
          const tab = (state.demoStashData.tabs || []).find((t) => t.id === tabId);
          if (!tab) return;
          const found = tab.items.find((i) => i.typeLine === typeLine);
          if (found) found.stackSize += qty;
          else tab.items.push({ name: '', typeLine, nameKo, stackSize: qty, rarity: 'Currency', category: 'currency' });
        };
        addDrop('tab_currency', 'Divine Orb', '신성한 오브', 1);
        addDrop('tab_currency', 'Exalted Orb', '엑잘티드 오브', 16);
        addDrop('tab_endgame', 'Breach Splinter', '균열 파편', 40);
        state.stashEval = evaluateStashClientFallback();
        document.getElementById('stashLastDropText').textContent = '✨ 획득 드랍: 신성한 오브 +1 · 엑잘티드 오브 +16 · 균열 파편 +40';
        renderStashEvaluation();
        return;
      }
      try {
        const res = await fetch(BRIDGE_BASE + '/api/stash/demo/farm-run', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({
            league: (state.manifest && state.manifest.league) || 'Standard',
            tabIds: Array.from(state.selectedStashTabs),
            minExValue: Number(document.getElementById('stashMinExSelect').value) || 0
          })
        });
        const data = await res.json();
        if(attempt!==stashRequest)return;
        if (data && data.ok) {
          state.stashEval = data;
          const drops = Array.isArray(data.recentDrops) ? data.recentDrops.join(' · ') : '';
          document.getElementById('stashLastDropText').textContent = drops ? ('✨ 획득 드랍: ' + drops) : '맵 파밍 완료!';
          renderStashEvaluation();
        }
      } catch (_) {}
    });

    document.getElementById('btnStashBulkCopy').addEventListener('click', async () => {
      if (!state.stashEval || !state.stashEval.items) return;
      const lines = ['=== ExilePulse PoE2 Bulk Stash Sell ==='];
      state.stashEval.items.slice(0, 15).forEach((it) => {
        lines.push(`${it.nameKo} (${it.nameEn}) x${it.stackSize} — ${it.totalEx} Ex (${it.totalDiv} Div)`);
      });
      lines.push(`총 합계: ${state.stashEval.totalDiv} Div (${state.stashEval.totalEx} Ex)`);
      try { await navigator.clipboard.writeText(lines.join('\n')); } catch (_) {}
      document.getElementById('stashCopyNotice').textContent = '✓ 상위 15종 일괄 판매 텍스트가 클립보드에 복사되었습니다!';
    });

    document.getElementById('stashMinExSelect').addEventListener('change', evaluateStash);
    document.getElementById('stashSearchInput').addEventListener('input', renderStashItemsTable);
    document.getElementById('stashCatFilter').addEventListener('change', renderStashItemsTable);
  }

  async function initStashTab() {
    const guideUri = document.getElementById('guideRedirectUri');
    if (guideUri) guideUri.textContent = getPublicRedirectUri();

    ++stashRequest;
    await checkWebOAuthCallback();

    // Pure Web OAuth mode (works on GitHub Pages / mobile without ExilePulse.exe!)
    if (state.webOAuthToken) {
      try {
        state.stashWebFallback = true;
        if (!state.stashPricesCatalog) {
          state.stashPricesCatalog = await fetchJson(DATA_PREFIX + 'stash_prices.json');
        }
        const lg = (state.manifest && state.manifest.league) || 'Standard';
        const tabsRes = await fetch(getPoeProxyBase() + '/api/poe/stash/tabs?league=' + encodeURIComponent(lg), {
          headers: { Authorization: 'Bearer ' + state.webOAuthToken }
        });
        const tabsJson = await tabsRes.json();
        if(!tabsRes.ok||!Array.isArray(tabsJson.stashes))throw Error("계정 창고 목록 조회 실패");
        const flat = [];
        const walk = (arr, prefix) => {
          (arr || []).forEach((t) => {
            const nm = prefix ? `${prefix} / ${t.name}` : t.name;
            if (Array.isArray(t.children) && t.children.length) walk(t.children, nm);
            else flat.push({ id: t.id, name: nm, color: t.metadata && t.metadata.colour ? '#' + t.metadata.colour : '#d4a853' });
          });
        };
        walk(tabsJson.stashes || [], '');
        if(state.tabIdentity!==state.webOAuthAccount)state.selectedStashTabs.clear();state.tabIdentity=state.webOAuthAccount;
        state.stashTabs = flat;
        if (state.selectedStashTabs.size === 0) {
          flat.slice(0, 4).forEach((t) => state.selectedStashTabs.add(t.id));
        }

        const pill = document.getElementById('stashModePill');
        pill.textContent = 'PoE 공식 웹 OAuth 연동됨';
        pill.style.background = 'rgba(88, 214, 141, 0.18)';
        pill.style.color = '#7ae8a8';
        document.getElementById('stashAccountLabel').textContent = state.webOAuthAccount || 'PoE Account';
        document.getElementById('stashAuthSub').textContent = '무설치 웹 OAuth 2.1 (Cloudflare 프록시) 실계정 조회 중';
        document.getElementById('btnStashLogout').classList.remove('hidden');

        renderStashTabsStrip();
        await evaluateStash();
        return;
      } catch (e) {
        farmError(e);return;
      }
    }

    try {
      const [auth, tabsResp] = await Promise.all([
        fetchJson(BRIDGE_BASE + '/api/stash/auth/status'),
        fetchJson(BRIDGE_BASE + '/api/stash/tabs')
      ]);

      if (auth && auth.ok) {
        state.stashWebFallback=false;state.bridgeAccount=auth.isAuthenticated?auth.accountName:null;
        const pill = document.getElementById('stashModePill');
        const acct = document.getElementById('stashAccountLabel');
        const logoutBtn = document.getElementById('btnStashLogout');

        if (auth.isAuthenticated) {
          pill.textContent = 'PoE 공식 OAuth 연동됨';
          pill.style.background = 'rgba(88, 214, 141, 0.18)';
          pill.style.color = '#7ae8a8';
          logoutBtn.classList.remove('hidden');
          document.getElementById('stashAuthSub').textContent = 'GGG 공식 Stash API 실시간 조회 활성';
        } else {
          pill.textContent = '데모 시뮬레이션 모드';
          logoutBtn.classList.add('hidden');
        }
        acct.textContent = auth.accountName || 'ExileDemo#2026';
      }

      if (tabsResp && tabsResp.ok && Array.isArray(tabsResp.tabs)) {
        if(state.tabIdentity!==auth.accountName)state.selectedStashTabs.clear();state.tabIdentity=auth.accountName;
        state.stashTabs = tabsResp.tabs;
        if (state.selectedStashTabs.size === 0) {
          tabsResp.tabs.forEach((t) => state.selectedStashTabs.add(t.id));
        }
        renderStashTabsStrip();
      }
      await evaluateStash();
    } catch (_) {
      if(!BRIDGE_BASE || state.bridgeAccount){farmError(Error("로컬 창고 연결 실패 · 새로고침하세요."));return;}
      // Static web-only standalone fallback (works even on GitHub Pages / Cloudflare Pages without ExilePulse.exe!)
      try {
        state.stashWebFallback = true;
        const [prices, demo] = await Promise.all([
          fetchJson(DATA_PREFIX + 'stash_prices.json'),
          fetchJson(DATA_PREFIX + 'demo_stash.json')
        ]);
        state.stashPricesCatalog = prices;
        if(state.tabIdentity!=="web-demo")state.selectedStashTabs.clear();state.tabIdentity="web-demo";state.demoStashData=state.demoStashData||demo;
        state.stashTabs = (demo.tabs || []).map((t) => ({ id: t.id, name: t.name, color: t.color, itemCount: (t.items || []).length }));
        if (state.selectedStashTabs.size === 0) {
          state.stashTabs.forEach((t) => state.selectedStashTabs.add(t.id));
        }
        document.getElementById('stashModePill').textContent = '웹 단독 데모 모드';
        document.getElementById('stashAccountLabel').textContent = demo.accountName || 'ExileDemo#2026';
        renderStashTabsStrip();
        await evaluateStash();
      } catch (e) {
        console.warn('Stash fallback unavailable:', e);
      }
    }
  }

  function evaluateStashClientFallback(liveTabs) {
    const divRate=state.currencies?.divineToExalted;
    if(!(divRate>0))throw Error('환율 데이터가 없어 자산 평가를 중단합니다.');
    const minEx = Number(document.getElementById('stashMinExSelect').value) || 0;
    const lookup = {};
    ((state.stashPricesCatalog && state.stashPricesCatalog.items) || []).forEach((e) => {
      if (e.nameEn) lookup[e.nameEn.toLowerCase()] = e;
      if (e.nameKo) lookup[e.nameKo.toLowerCase()] = e;
    });

    let sourceTabs = [];
    let sourceMode = 'demo';
    if (state.stashCustomJson) {
      sourceMode = 'imported_json';
      sourceTabs=[{id:'imported',name:'직접 입력',items:parseStashInput(state.stashCustomJson)}];
    } else if(liveTabs){sourceTabs=liveTabs;
    } else if (state.demoStashData) {
      sourceTabs = (state.demoStashData.tabs || []).filter((t) => state.selectedStashTabs.has(t.id));
    }

    let totalEx = 0;
    const categories = { currency: 0, socketable: 0, endgame: 0, unique: 0 };
    const items = [];
    sourceTabs.forEach((tab) => {
      (tab.items || []).forEach((raw) => {
        const qty = Math.max(1, Number(raw.stackSize) || 1);
        const entry =
          lookup[(raw.name || '').toLowerCase()] ||
          lookup[(raw.typeLine || raw.baseType || '').toLowerCase()] ||
          lookup[(raw.nameKo || '').toLowerCase()] || null;
        const unitEx = entry ? entry.exaltedValue : 0;
        const rowEx = unitEx * qty;
        
        const cat = entry ? entry.category : (raw.category || 'currency');
        categories[cat] = (categories[cat] || 0) + rowEx;
        totalEx += rowEx;
        if(rowEx<minEx)return;
        items.push({
          nameKo: entry ? entry.nameKo : (raw.nameKo || raw.name || raw.typeLine),
          nameEn: entry ? entry.nameEn : (raw.name || raw.typeLine),
          tabName: tab.name,
          tabColor: tab.color || '#d4a853',
          category: cat,
          stackSize: qty,
          unitEx: Math.round(unitEx * 100) / 100,
          totalEx: Math.round(rowEx * 10) / 10,
          totalDiv: Number((rowEx / divRate).toFixed(2))
        });
      });
    });
    items.sort((a, b) => b.totalEx - a.totalEx);

    return {
      ok: true,
      sourceMode,
      divineRate: divRate,
      totalEx: Math.round(totalEx * 10) / 10,
      totalDiv: Number((totalEx / divRate).toFixed(2)),
      loadedTabs:sourceTabs.length,
      categories,
      items,
      snapshots: []
    };
  }

  function renderStashTabsStrip() {
    const strip = document.getElementById('stashTabsStrip');
    strip.innerHTML = '';
    state.stashTabs.forEach((t) => {
      const lbl = document.createElement('label');
      lbl.className = 'stash-tab-pill';
      lbl.innerHTML = `
        <input type="checkbox" class="mod-check" ${state.selectedStashTabs.has(t.id) ? 'checked' : ''} />
        <span class="tab-swatch" style="background:${escapeHtml(t.color || '#d4a853')}"></span>
        <span>${escapeHtml(t.name)}</span>
      `;
      lbl.querySelector('input').addEventListener('change', (e) => {
        if (e.target.checked) state.selectedStashTabs.add(t.id);
        else state.selectedStashTabs.delete(t.id);
        evaluateStash();
      });
      strip.appendChild(lbl);
    });
  }

  let stashRequest=0, farmBusy=false;
  const demoEpoch=Date.now();
  const elFarm=id=>document.getElementById(id);
  function farmScope(ev) {
    return JSON.stringify([state.manifest?.league,ev.sourceMode,
      ev.sourceMode==='oauth' ? (state.webOAuthAccount || state.bridgeAccount || 'unknown') : ev.sourceMode==='demo'?demoEpoch:'',
      ev.sourceMode==='imported_json'?[]:[...state.selectedStashTabs].sort()]);
  }
  function journal(ev,op){
    return farmSession(ev.sourceMode==='demo'?sessionStorage:localStorage,farmScope(ev),op,ev);
  }
  function farmMessage(msg){elFarm('farmMessage').textContent=msg}
  function farmError(error){
    state.stashEval=null;
    farmMessage('계산 중단 · '+error.message);
    for(const id of ['stashTotalDiv','stashTotalEx','stashDivPerHour','stashDeltaEx','stashItemCountText','farmClock']) elFarm(id).textContent='—';
    elFarm('stashTrendChart').replaceChildren();
    elFarm('farmButtons').hidden=true;
    elFarm('btnStashFarmSim').hidden=true;
    elFarm('stashLastDropText').textContent='새 기록이 저장되지 않았습니다.';
    elFarm('btnStashBulkCopy').disabled=true;
    for(const id of ['stashItemsBody','stashCategoryBar','stashCategoryLegend','stashTableCount'])elFarm(id).replaceChildren();
  }
  function updateFarmPanel(ev) {
    const s=journal(ev,'read');
    const live=s.status==='running', paused=s.status==='paused';
    elFarm('farmButtons').hidden=false;
    elFarm('btnStashBulkCopy').disabled=false;
    elFarm('btnStashFarmSim').hidden=ev.sourceMode!=='demo';
    elFarm('btnStashSnapshot').disabled=!live;
    elFarm('farmStart').disabled=live||paused;
    elFarm('farmPause').disabled=!live&&!paused;
    elFarm('farmPause').textContent=paused?'재개':'일시정지';
    elFarm('farmEnd').disabled=!live&&!paused;
    elFarm('farmClock').textContent=({idle:'측정 전',running:'측정 중',paused:'일시정지',done:'종료'})[s.status]+'  '+clockText(s.elapsed);
    elFarm('stashDivPerHour').textContent=s.rate==null?'측정 대기':(s.rate>=0?'+':'')+s.rate.toFixed(2)+' Div/h';
    elFarm('stashDeltaEx').textContent=s.delta==null?'—':(s.delta>=0?'+':'')+s.delta.toFixed(1)+' Ex';
    elFarm('stashLastDropText').textContent='기록 '+s.points.length+'개 · 마지막 기록 기준 · 1분 이상 측정 후 표시';
    const time=state.currencies?.updatedAt;
    const stamp=time?new Date(time).toLocaleString('ko-KR'):'확인 불가';
    farmMessage((ev.sourceMode==='demo'?'연습용 데모 · ':ev.sourceMode==='oauth'?'실계정 · ':'직접 입력 · ')+(ev.loadedTabs??1)+'개 탭 · 시세 '+stamp+
      ((!time||Date.now()-Date.parse(time)>86400000)?' · 시세 갱신 필요':'')+(state.currencies?.retainedStashCount?' · 이전 가격 유지 '+state.currencies.retainedStashCount+'종':''));
    renderStashTrendChart(s.points);
  }
  function clockText(ms){
    const t=Math.floor(ms/1000);
    return [Math.floor(t/3600),Math.floor(t/60)%60,t%60].map(x=>String(x).padStart(2,'0')).join(':');
  }
  async function farmAction(op){
    if(farmBusy||!state.stashEval)return;
    farmBusy=true;
    try{
      const old=state.stashEval, before=farmScope(old);
      const s=journal(old,'read');
      if(op==='pause' && s.status==='paused')op='resume';
      if(op==='start' && s.status==='done' && !confirm('이 조건의 이전 측정 기록을 새 기록으로 교체할까요?'))return;
      if(old.sourceMode==='oauth' && op!=='resume' && !(op==='end'&&s.status==='paused')){
        if(!await evaluateStash() || !state.stashEval || before!==farmScope(state.stashEval))return;
      }
      journal(state.stashEval,op);
      updateFarmPanel(state.stashEval);
    }catch(e){farmMessage('기록 저장 실패 · '+e.message)}
    finally{farmBusy=false}
  }
  async function evaluateStash(){
    const request=++stashRequest;state.stashEval=null;elFarm("farmButtons").hidden=true;elFarm("btnStashFarmSim").hidden=true;
    try{
      let ev;
      farmMessage('창고를 계산하는 중…');
      if(state.stashCustomJson){
        parseStashInput(state.stashCustomJson);
        if(!state.stashPricesCatalog)state.stashPricesCatalog=await fetchJson(DATA_PREFIX+'stash_prices.json');
        ev=evaluateStashClientFallback();
      }else if(!state.selectedStashTabs.size)throw Error('창고를 하나 이상 선택하세요.');
      else if(state.webOAuthToken){
        const lg=state.manifest?.league||'Standard';
        const tabs=await loadSelectedTabs(state.stashTabs,new Set(state.selectedStashTabs),tab=>{
          if(request!==stashRequest)throw Error('조회 취소');
          return fetch(getPoeProxyBase()+'/api/poe/stash/items?league='+encodeURIComponent(lg)+'&stashId='+encodeURIComponent(tab.id),{headers:{Authorization:'Bearer '+state.webOAuthToken}});
        },(i,n)=>{if(request===stashRequest)farmMessage('창고 조회 중 '+i+' / '+n)});
        if(request!==stashRequest)return false;
        ev=evaluateStashClientFallback(tabs);
        ev.sourceMode='oauth';
      }else if(state.stashWebFallback)ev=evaluateStashClientFallback();
      else{
        const res=await fetch(BRIDGE_BASE+'/api/stash/evaluate',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({
          league:state.manifest?.league||'Standard',tabIds:[...state.selectedStashTabs],minExValue:Number(elFarm('stashMinExSelect').value)||0
        })});
        ev=await res.json();
        if(!res.ok||!ev.ok||ev.loadedTabs!==state.selectedStashTabs.size|| (state.bridgeAccount && ev.sourceMode!=='oauth')) throw Error(ev.error||'선택한 창고를 전부 조회하지 못했습니다.');
      }
      if(request!==stashRequest)return false;
      state.stashEval=ev;
      renderStashEvaluation();
      return true;
    }catch(e){if(request===stashRequest)farmError(e);return false}
  }
  
function renderStashEvaluation() {
    const ev = state.stashEval;
    if (!ev) return;

    document.getElementById('stashTotalDiv').textContent = `${Number(ev.totalDiv || 0).toFixed(2)} Div`;
    document.getElementById('stashTotalEx').textContent = `≈ ${Math.round(ev.totalEx || 0).toLocaleString()} Ex`;
    document.getElementById('stashItemCountText').textContent = `계산된 아이템 ${(ev.items || []).length}종 (${ev.sourceMode === 'imported_json' ? '직접 불러온 JSON' : (ev.sourceMode === 'oauth' ? 'PoE 실계정' : '데모 창고')})`;

    updateFarmPanel(ev);
    renderStashCategories(ev.categories || {}, ev.totalEx || 0, ev.divineRate || 145);
    renderStashItemsTable();
  }

  function renderStashTrendChart(snaps) {
    const wrap = document.getElementById('stashTrendChart');
    if (!snaps || snaps.length < 2) {
      wrap.innerHTML = '<div class="muted small">스냅샷이 2개 이상 쌓이면 자산 성장 그래프가 표시됩니다.</div>';
      return;
    }
    const vals = snaps.map((s) => Number(s.totalDiv || 0));
    const minV = Math.min(...vals) * 0.95;
    const maxV = Math.max(...vals) * 1.03;
    const span = Math.max(0.1, maxV - minV);
    const w = 440;
    const h = 128;
    const padX = 32;
    const padY = 20;

    const coords = snaps.map((s, idx) => {
      const x = padX + (idx / (snaps.length - 1)) * (w - padX * 2);
      const y = h - padY - ((Number(s.totalDiv || 0) - minV) / span) * (h - padY * 2);
      return { ...s, x, y };
    });

    const pathD = coords.map((c, i) => `${i === 0 ? 'M' : 'L'} ${c.x.toFixed(1)} ${c.y.toFixed(1)}`).join(' ');
    const areaD = `${pathD} L ${coords[coords.length - 1].x.toFixed(1)} ${h - padY} L ${coords[0].x.toFixed(1)} ${h - padY} Z`;

    wrap.innerHTML = `
      <svg viewBox="0 0 ${w} ${h}" width="100%" height="130" style="overflow:visible">
        <defs>
          <linearGradient id="stashGrad" x1="0" y1="0" x2="0" y2="1">
            <stop offset="0%" stop-color="#58d68d" stop-opacity="0.35" />
            <stop offset="100%" stop-color="#58d68d" stop-opacity="0.02" />
          </linearGradient>
        </defs>
        <path d="${areaD}" fill="url(#stashGrad)" />
        <path d="${pathD}" fill="none" stroke="#58d68d" stroke-width="2.5" />
        ${coords.map((c, i) => {
          const showLbl = i === 0 || i === coords.length - 1 || coords.length <= 5;
          return `
            <circle cx="${c.x}" cy="${c.y}" r="${i === coords.length - 1 ? 5 : 3.5}" fill="${i === coords.length - 1 ? '#f3cf82' : '#58d68d'}" stroke="#0c0e13" stroke-width="1.5" />
            ${showLbl ? `<text x="${c.x}" y="${c.y - 8}" text-anchor="middle" fill="#eef1f7" font-size="10">${Number(c.totalDiv).toFixed(1)}D</text>` : ''}
            ${showLbl ? `<text x="${c.x}" y="${h - 4}" text-anchor="middle" fill="#96a0b5" font-size="9.5">${escapeHtml(c.timeLabel || '')}</text>` : ''}
          `;
        }).join('')}
      </svg>
    `;
  }

  function renderStashCategories(cats, totalEx, divRate) {
    const meta = [
      { key: 'currency', label: '화폐', color: '#f3cf82' },
      { key: 'unique', label: '고유 아이템', color: '#d97732' },
      { key: 'socketable', label: '룬 · 영혼핵 · 징조', color: '#67d3f5' },
      { key: 'endgame', label: '엔드게임 · 경로석', color: '#b992ff' }
    ];
    const denom = Math.max(1, totalEx);
    const bar = document.getElementById('stashCategoryBar');
    const legend = document.getElementById('stashCategoryLegend');

    bar.innerHTML = meta.map((m) => {
      const pct = ((cats[m.key] || 0) / denom) * 100;
      return `<div class="stash-cat-seg" style="width:${pct.toFixed(1)}%;background:${m.color}" title="${m.label}: ${pct.toFixed(1)}%"></div>`;
    }).join('');

    legend.innerHTML = meta.map((m) => {
      const ex = Math.round(cats[m.key] || 0);
      const pct = (((cats[m.key] || 0) / denom) * 100).toFixed(1);
      return `
        <div class="stash-cat-row">
          <span class="stash-cat-left"><span class="stash-cat-dot" style="background:${m.color}"></span>${m.label}</span>
          <strong>${(ex / divRate).toFixed(2)} Div <span class="muted small">(${ex.toLocaleString()} Ex · ${pct}%)</span></strong>
        </div>
      `;
    }).join('');
  }

  function renderStashItemsTable() {
    const ev = state.stashEval;
    if (!ev) return;
    const q = (document.getElementById('stashSearchInput').value || '').trim().toLowerCase();
    const cat = document.getElementById('stashCatFilter').value;
    const totalEx = Math.max(1, ev.totalEx || 1);

    const filtered = (ev.items || []).filter((it) => {
      if (cat !== 'all' && it.category !== cat) return false;
      if (q && !(it.nameKo || '').toLowerCase().includes(q) && !(it.nameEn || '').toLowerCase().includes(q)) return false;
      return true;
    });

    document.getElementById('stashTableCount').textContent = filtered.length;
    const body = document.getElementById('stashItemsBody');
    body.innerHTML = filtered.map((it) => {
      const entry=state.stashPricesCatalog?.items?.find(p=>p.nameEn===it.nameEn || p.nameKo===it.nameKo);
      const tag=!entry?"미등록":entry.updatedAt!==state.currencies.updatedAt?"이전 가격":"";
      const share = ((it.totalEx / totalEx) * 100).toFixed(1);
      return `
        <tr>
          <td><strong>${escapeHtml(it.nameKo)}</strong> <span class="muted small">${escapeHtml(it.nameEn)}</span></td>
          <td><span class="meta-pill" style="border-left:3px solid ${escapeHtml(it.tabColor || '#d4a853')}">${escapeHtml(it.tabName)}</span></td>
          <td>x${it.stackSize}</td>
          <td class="muted">${it.unitEx} Ex <small style="color:#efcd8c">${tag}</small></td>
          <td class="price-cell">${it.totalDiv} Div <span class="muted small">(${it.totalEx.toLocaleString()} Ex)</span></td>
          <td class="muted">${share}%</td>
        </tr>
      `;
    }).join('');
  }

  // WAYSTONE TAB
  function bindWaystoneEvents() {
    document.getElementById('waystoneInput').addEventListener('input', evaluateWaystoneTab);
    document.getElementById('btnLoadWaystoneSample').addEventListener('click', () => {
      const ws = state.samples.find((s) => s.id.includes('waystone'));
      if (ws) {
        document.getElementById('waystoneInput').value = ws.text;
        evaluateWaystoneTab();
      }
    });
    document.getElementById('btnPresetWsDefault').addEventListener('click', () => {
      state.enabledWaystoneRules.clear();
      (state.waystones.rules || []).forEach((r) => { if (r.defaultEnabled) state.enabledWaystoneRules.add(r.id); });
      saveWaystoneRules();
    });
    document.getElementById('btnPresetWsCi').addEventListener('click', () => {
      state.enabledWaystoneRules.clear();
      (state.waystones.rules || []).forEach((r) => {
        if (r.defaultEnabled && r.id !== 'extra_chaos') state.enabledWaystoneRules.add(r.id);
      });
      saveWaystoneRules();
    });
    document.getElementById('btnPresetWsAll').addEventListener('click', () => {
      state.enabledWaystoneRules.clear();
      (state.waystones.rules || []).forEach((r) => state.enabledWaystoneRules.add(r.id));
      saveWaystoneRules();
    });
  }

  async function loadServerPrefs() {
    try {
      const res = await fetchJson(BRIDGE_BASE + '/api/prefs');
      if (res && res.ok && res.prefs) {
        state.onlyInGameCtrlD = Boolean(res.prefs.onlyInGameCtrlD);
        state.autoSendTradeWhisper = Boolean(res.prefs.autoSendTradeWhisper);
        if (Array.isArray(res.prefs.enabledWaystoneRuleIds) && res.prefs.enabledWaystoneRuleIds.length > 0) {
          state.enabledWaystoneRules = new Set(res.prefs.enabledWaystoneRuleIds);
        }
        if (Array.isArray(res.prefs.mutedUsers)) {
          res.prefs.mutedUsers.forEach((u) => state.mutedUsers.add(u));
          localStorage.setItem('exilepulse_muted_users', JSON.stringify(Array.from(state.mutedUsers)));
        }
        const cbCtrlD = document.getElementById('prefOnlyInGameCtrlD');
        const cbTrade = document.getElementById('prefAutoSendTrade');
        if (cbCtrlD) cbCtrlD.checked = state.onlyInGameCtrlD;
        if (cbTrade) cbTrade.checked = state.autoSendTradeWhisper;
        updateUnmuteButton();
      }
    } catch (_) {}
  }

  async function saveServerPrefs() {
    const payload = {
      onlyInGameCtrlD: state.onlyInGameCtrlD,
      autoSendTradeWhisper: state.autoSendTradeWhisper,
      enabledWaystoneRuleIds: Array.from(state.enabledWaystoneRules),
      mutedUsers: Array.from(state.mutedUsers)
    };
    try {
      await fetch(BRIDGE_BASE + '/api/prefs', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload)
      });
    } catch (_) {}
  }

  function saveWaystoneRules() {
    localStorage.setItem('exilepulse_ws_rules', JSON.stringify(Array.from(state.enabledWaystoneRules)));
    saveServerPrefs();
    renderWaystoneRules();
    evaluateWaystoneTab();
    if (state.currentItem && state.currentItem.isWaystone) {
      analyzeText(state.currentItem.rawText);
    }
  }

  function renderWaystoneRules() {
    if (!state.waystones) return;
    const host = document.getElementById('waystoneRulesList');
    host.innerHTML = '';
    const sevKo = { fatal: '치명', warn: '주의', info: '참고' };
    (state.waystones.rules || []).forEach((r) => {
      const row = document.createElement('label');
      row.className = 'ws-rule-item';
      row.innerHTML = `
        <input type="checkbox" class="mod-check" ${state.enabledWaystoneRules.has(r.id) ? 'checked' : ''} style="margin-top:2px" />
        <span class="ws-sev ${r.severity}">${sevKo[r.severity] || '주의'}</span>
        <div>
          <div style="font-weight:700">${escapeHtml(r.name)}</div>
          <div class="muted small">${escapeHtml(r.reason)}</div>
        </div>
      `;
      row.querySelector('input').addEventListener('change', (e) => {
        if (e.target.checked) state.enabledWaystoneRules.add(r.id);
        else state.enabledWaystoneRules.delete(r.id);
        saveWaystoneRules();
      });
      host.appendChild(row);
    });
  }

  function evaluateWaystoneTab() {
    const raw = document.getElementById('waystoneInput').value;
    const verdict = document.getElementById('waystoneVerdict');
    const list = document.getElementById('waystoneModResults');
    if (!raw.trim()) {
      verdict.className = 'waystone-verdict safe';
      verdict.textContent = '경로석 텍스트를 입력하면 위험 옵션이 자동 분석됩니다.';
      list.innerHTML = '';
      return;
    }

    const parsed = window.ExileParser.parseItem(raw, state.modWeights, state.waystones, state.enabledWaystoneRules);
    if (!parsed) return;

    if (parsed.fatalDangerCount > 0) {
      verdict.className = 'waystone-verdict fatal';
      verdict.textContent = `⛔ 진입 비추천 (치명 ${parsed.fatalDangerCount}개 · 주의 ${parsed.warnDangerCount}개) — T${parsed.waystoneTier || '?'} 경로석`;
    } else if (parsed.warnDangerCount > 0) {
      verdict.className = 'waystone-verdict warn';
      verdict.textContent = `⚠ 주의해서 진행 (주의 ${parsed.warnDangerCount}개) — T${parsed.waystoneTier || '?'} 경로석`;
    } else {
      verdict.className = 'waystone-verdict safe';
      verdict.textContent = `✓ 안전 — 선택된 금지 옵션 없음 (T${parsed.waystoneTier || '?'} 경로석)`;
    }

    list.innerHTML = parsed.mods.map((m) => {
      const d = m.danger;
      const cls = d ? d.level : 'info';
      const label = d ? (d.level === 'fatal' ? '치명' : d.level === 'warn' ? '주의' : '참고') : '안전';
      return `
        <div class="mod-row checked" style="${d && d.level === 'fatal' ? 'border-color:#f16a73' : d && d.level === 'warn' ? 'border-color:#dfb86b' : ''}">
          <div class="mod-top">
            <span class="ws-sev ${cls}">${label}</span>
            <span class="mod-text">${escapeHtml(m.text)}</span>
          </div>
          ${d ? `<div class="muted small" style="margin-top:4px;padding-left:42px">↳ ${escapeHtml(d.reason)}</div>` : ''}
        </div>
      `;
    }).join('');
  }

  // TRADE WHISPERS TAB
  function bindTradeEvents() {
    document.getElementById('btnSimWhisper').addEventListener('click', async () => {
      try {
        await fetch(BRIDGE_BASE + '/api/trade/whisper/simulate', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: '{}'
        });
        await pollWhispers();
      } catch (_) {
        // Offline web-only demo fallback
        const id = 'web_' + Date.now();
        state.whispers.unshift({
          id,
          buyer: '번개수도승KR',
          itemName: '폭풍의 매듭 자수정 반지',
          price: '4.5 divine',
          stashTab: '판매4D',
          posLeft: 4,
          posTop: 7,
          receivedAt: new Date().toTimeString().slice(0, 8),
          dismissed: false
        });
        renderWhispers();
      }
    });

    document.getElementById('btnOpenTradeHud').addEventListener('click', () => toggleRemoteHud('trade'));
  }

  async function pollWhispers() {
    try {
      const data = await fetchJson(BRIDGE_BASE + '/api/whispers');
      if (data && Array.isArray(data.whispers)) {
        state.whispers = data.whispers;
        renderWhispers();
      }
    } catch (_) {}
  }

  function renderWhispers() {
    const list = document.getElementById('whisperList');
    const badge = document.getElementById('navWhisperBadge');
    const activeCount = state.whispers.filter((w) => !w.dismissed).length;

    if (activeCount > 0) {
      badge.textContent = activeCount;
      badge.classList.remove('hidden');
    } else {
      badge.classList.add('hidden');
    }

    if (!state.whispers.length) {
      list.innerHTML = `
        <div class="empty-card">
          <div class="empty-icon">💬</div>
          <h3>아직 수신된 거래 귓속말이 없습니다</h3>
          <p class="muted">위의 <strong>테스트 귓속말 시뮬레이션</strong> 버튼을 누르거나, 인게임에서 구매 요청이 오면 여기에 실시간 표시됩니다.</p>
        </div>
      `;
      return;
    }

    list.innerHTML = '';
    state.whispers.forEach((w) => {
      const card = document.createElement('div');
      card.className = 'whisper-card' + (w.dismissed ? ' dismissed' : '');
      card.innerHTML = `
        <div class="whisper-top">
          <span class="whisper-buyer">${escapeHtml(w.buyer)} <span class="muted small">(${escapeHtml(w.receivedAt || '')})</span>${w.dismissed ? '<span class="done-pill">완료됨</span>' : ''}</span>
          <span class="whisper-price">${escapeHtml(w.price)}</span>
        </div>
        <div class="whisper-item">${escapeHtml(w.itemName)}</div>
        <div class="whisper-stash">📦 보관함 탭: "${escapeHtml(w.stashTab || '-')}" · 위치: 왼쪽 ${w.posLeft || 0}, 위쪽 ${w.posTop || 0}</div>
        <div class="whisper-actions">
          <button class="btn btn-gold" data-cmd="/invite ${escapeHtml(w.buyer)}">파티 초대</button>
          <button class="btn btn-secondary" data-cmd="/tradewith ${escapeHtml(w.buyer)}">거래 요청</button>
          <button class="btn btn-secondary" data-cmd="@${escapeHtml(w.buyer)} 1분만 기다려주세요! (맵 진행 중)">1분 대기</button>
          <button class="btn btn-secondary" data-dismiss="${escapeHtml(w.id)}" data-cmd="@${escapeHtml(w.buyer)} 감사합니다! 즐겜하세요 :)">감사 · 완료</button>
          <button class="btn btn-ghost" data-dismiss="${escapeHtml(w.id)}" data-cmd="@${escapeHtml(w.buyer)} 죄송합니다, 방금 판매되었습니다.">품절</button>
        </div>
      `;

      card.querySelectorAll('button[data-cmd]').forEach((btn) => {
        btn.addEventListener('click', async () => {
          const cmd = btn.getAttribute('data-cmd');
          const dismissId = btn.getAttribute('data-dismiss');
          try { await navigator.clipboard.writeText(cmd); } catch (_) {}
          const toast = document.getElementById('tradeCopyToast');
          toast.classList.remove('hidden');
          toast.textContent = `클립보드에 복사됨 (인게임 Enter → Ctrl+V): ${cmd}`;

          if (dismissId) {
            w.dismissed = true;
            renderWhispers();
            try {
              await fetch(BRIDGE_BASE + '/api/trade/whisper/dismiss', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json' },
                body: JSON.stringify({ id: dismissId })
              });
            } catch (_) {}
          }
        });
      });

      list.appendChild(card);
    });
  }

  // ACTS & CHEATSHEET
  function bindActEvents() {
    document.getElementById('filterPermanentOnly').addEventListener('change', renderActs);
    document.getElementById('btnResetActs').addEventListener('click', () => {
      if (!confirm('액트 진행 체크를 초기화할까요?')) return;
      state.completedSteps.clear();
      localStorage.setItem('exilepulse_act_done', '[]');
      renderActs();
    });
    const simBtn = document.getElementById('btnSimZone');
    if (simBtn) {
      const demoZones = ['Freythorn', 'Ogham Manor', 'Spires of Deshar', 'Azak Bog'];
      let idx = 0;
      simBtn.addEventListener('click', async () => {
        const zone = demoZones[idx % demoZones.length];
        idx++;
        try {
          await fetch(BRIDGE_BASE + '/api/zone/simulate', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ zone })
          });
          await pollBridgeStatus();
        } catch (_) {
          state.currentZone = zone;
          document.getElementById('detectedZoneText').textContent = zone + ' (시뮬레이션)';
          renderActs();
        }
      });
    }
  }

  function renderCheatSheet() {
    if (!state.cheatsheet) return;
    const grid = document.getElementById('cheatSheetGrid');
    grid.innerHTML = (state.cheatsheet.sections || []).map((sec) => `
      <div class="cheat-card">
        <div class="cheat-card-head">
          <h3>${escapeHtml(sec.title)}</h3>
          <span class="meta-pill">${escapeHtml(sec.badge || '')}</span>
        </div>
        ${(sec.items || []).map((it) => `
          <div class="cheat-item ${escapeHtml(it.level || 'info')}">
            <div class="cheat-tag">${escapeHtml(it.tag)}</div>
            <div>${escapeHtml(it.text)}</div>
          </div>
        `).join('')}
      </div>
    `).join('');
  }

  function renderActs() {
    if (!state.actsData) return;
    const permOnly = document.getElementById('filterPermanentOnly').checked;

    const allSteps = state.actsData.acts.flatMap((a) => a.steps);
    const doneCount = allSteps.filter((s) => state.completedSteps.has(s.id)).length;
    document.getElementById('actProgressText').textContent = `${doneCount} / ${allSteps.length} 완료`;
    document.getElementById('actProgressFill').style.width = `${Math.round((doneCount / Math.max(1, allSteps.length)) * 100)}%`;

    const subtabs = document.getElementById('actSubtabs');
    subtabs.innerHTML = '';
    state.actsData.acts.forEach((act) => {
      const btn = document.createElement('button');
      btn.className = 'act-subtab' + (act.actNumber === state.activeAct ? ' active' : '');
      btn.textContent = act.title;
      btn.addEventListener('click', () => {
        state.activeAct = act.actNumber;
        renderActs();
      });
      subtabs.appendChild(btn);
    });

    const actObj = state.actsData.acts.find((a) => a.actNumber === state.activeAct) || state.actsData.acts[0];
    const listEl = document.getElementById('actStepsList');
    listEl.innerHTML = '';

    actObj.steps
      .filter((s) => !permOnly || s.isPermanent)
      .forEach((step) => {
        const isDone = state.completedSteps.has(step.id);
        const isLiveZone = state.currentZone && step.logMatchers.some((m) => state.currentZone.toLowerCase().includes(m.toLowerCase()));

        const card = document.createElement('div');
        card.className = 'act-step' + (isDone ? ' done' : '') + (isLiveZone ? ' current-zone' : '');
        card.innerHTML = `
          <input type="checkbox" class="mod-check" ${isDone ? 'checked' : ''} style="margin-top:4px" />
          <div class="act-step-main">
            <div class="act-step-head">
              <span class="zone-name">${escapeHtml(step.zoneKo)}</span>
              <span class="zone-en">${escapeHtml(step.zoneEn)}</span>
              ${step.permanentBonus ? `<span class="bonus-badge">${escapeHtml(step.permanentBonus)}</span>` : ''}
              ${isLiveZone ? `<span class="live-zone-badge">현재 위치</span>` : ''}
            </div>
            <div>${escapeHtml(step.objective)}</div>
            <div class="act-tip">💡 ${escapeHtml(step.tip)}</div>
          </div>
        `;
        const cb = card.querySelector('input');
        cb.addEventListener('change', () => {
          if (cb.checked) state.completedSteps.add(step.id);
          else state.completedSteps.delete(step.id);
          localStorage.setItem('exilepulse_act_done', JSON.stringify(Array.from(state.completedSteps)));
          renderActs();
        });
        listEl.appendChild(card);
      });
  }

  // CURRENCY
  function bindCurrencyEvents() {
    ['convAmount', 'convFrom', 'convTo'].forEach((id) => {
      document.getElementById(id).addEventListener('input', updateConverter);
      document.getElementById(id).addEventListener('change', updateConverter);
    });
    const swapBtn = document.getElementById('btnSwapCurrency');
    if (swapBtn) {
      swapBtn.addEventListener('click', () => {
        const fromSel = document.getElementById('convFrom');
        const toSel = document.getElementById('convTo');
        const tmp = fromSel.value;
        fromSel.value = toSel.value;
        toSel.value = tmp;
        updateConverter();
      });
    }
  }

  function renderCurrencies() {
    if (!state.currencies) return;
    const rates = state.currencies.rates;

    document.getElementById('miniRates').innerHTML = rates.slice(0, 5).map((r) => `
      <div class="mini-rate-row">
        <span>${escapeHtml(r.nameKo)}</span>
        <strong style="color:${r.color}">${r.exaltedValue} Ex</strong>
      </div>
    `).join('');

    const fromSel = document.getElementById('convFrom');
    const toSel = document.getElementById('convTo');
    const opts = rates.map((r) => `<option value="${r.id}">${r.nameKo} (${r.short})</option>`).join('');
    fromSel.innerHTML = opts;
    toSel.innerHTML = opts;
    fromSel.value = 'divine';
    toSel.value = 'exalted';
    updateConverter();

    const grid = document.getElementById('currencyGrid');
    grid.innerHTML = rates.map((r) => {
      const maxS = Math.max(...r.sparkline);
      const minS = Math.min(...r.sparkline);
      const span = Math.max(0.0001, maxS - minS);
      const pts = r.sparkline.map((v, i) => {
        const x = (i / (r.sparkline.length - 1)) * 180;
        const y = 34 - ((v - minS) / span) * 28;
        return `${x.toFixed(1)},${y.toFixed(1)}`;
      }).join(' ');

      return `
        <div class="currency-card">
          <div class="curr-top">
            <div>
              <div class="curr-name" style="color:${r.color}">${escapeHtml(r.nameKo)}</div>
              <div class="curr-en">${escapeHtml(r.nameEn)}</div>
            </div>
            <span class="curr-change ${r.change24h >= 0 ? 'up' : 'down'}">${r.change24h >= 0 ? '+' : ''}${r.change24h}%</span>
          </div>
          <div class="curr-val">${r.exaltedValue.toLocaleString()} Ex</div>
          <svg viewBox="0 0 180 38" width="100%" height="38">
            <polyline fill="none" stroke="${r.color}" stroke-width="2" points="${pts}" />
          </svg>
        </div>
      `;
    }).join('');
  }

  function updateConverter() {
    if (!state.currencies) return;
    const inputEl = document.getElementById('convAmount');
    let amt = Number(inputEl.value);
    if (Number.isNaN(amt) || amt < 0) {
      amt = 0;
      if (inputEl.value !== '') inputEl.value = '0';
    }
    const from = state.currencies.rates.find((r) => r.id === document.getElementById('convFrom').value);
    const to = state.currencies.rates.find((r) => r.id === document.getElementById('convTo').value);
    if (!from || !to) return;
    const result = (amt * from.exaltedValue) / to.exaltedValue;
    document.getElementById('convResult').textContent = `${result >= 100 ? Math.round(result).toLocaleString() : result.toFixed(2)} ${to.short}`;
  }

  // COMPANION BRIDGE
  function bindCompanionEvents() {
    document.getElementById('btnRefreshBridge').addEventListener('click', pollBridgeStatus);
    document.getElementById('btnCheckDataUpdate').addEventListener('click', async () => {
      const box = document.getElementById('updateStatusBox');
      box.classList.remove('hidden');
      box.textContent = '원격/로컬 패치 데이터 핫-업데이트 확인 중...';
      try {
        const res = await fetch(BRIDGE_BASE + '/api/data/update', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' });
        const data = await res.json();
        box.textContent = data.message || `최신 데이터 확인 완료 — 버전 ${data.dataVersion}`;
      } catch (_) {
        try {
          const latest = await fetchJson(DATA_PREFIX + 'manifest.json?t=' + Date.now());
          box.textContent = `최신 데이터 확인 완료 — 버전 ${latest.dataVersion} (리그: ${latest.league}, 갱신일: ${latest.updatedAt})`;
        } catch (e) {
          box.textContent = '업데이트 확인 실패: ' + e.message;
        }
      }
    });

    const cbCtrlD = document.getElementById('prefOnlyInGameCtrlD');
    if (cbCtrlD) {
      cbCtrlD.addEventListener('change', () => {
        state.onlyInGameCtrlD = cbCtrlD.checked;
        saveServerPrefs();
      });
    }
    const cbTrade = document.getElementById('prefAutoSendTrade');
    if (cbTrade) {
      cbTrade.addEventListener('change', () => {
        state.autoSendTradeWhisper = cbTrade.checked;
        saveServerPrefs();
      });
    }

    document.querySelectorAll('button[data-hud]').forEach((btn) => {
      btn.addEventListener('click', () => toggleRemoteHud(btn.getAttribute('data-hud')));
    });

    const topLaunchBtn = document.getElementById('topLaunchAppBtn');
    if (topLaunchBtn) {
      topLaunchBtn.addEventListener('click', () => launchDesktopProtocol('launch'));
    }
    const compLaunchBtn = document.getElementById('btnLaunchDesktopApp');
    if (compLaunchBtn) {
      compLaunchBtn.addEventListener('click', () => launchDesktopProtocol('launch'));
    }
    if (state.manifest && state.manifest.downloadUrl) {
      const topDl = document.getElementById('topDownloadAppBtn');
      const compDl = document.getElementById('btnDownloadWindowsZip');
      if (topDl) topDl.href = state.manifest.downloadUrl;
      if (compDl) compDl.href = state.manifest.downloadUrl;
    }
  }

  async function toggleRemoteHud(hudName) {
    const hudNamesKo = {
      toolbar: '통합 미니 툴바',
      price: '시세 · 한국 거래소 오버레이',
      inspect: '빠른 티어 인스펙트',
      'stash-search': '창고 정규식 검색',
      command: '빠른 명령어 팔레트',
      waystone: '위험 경로석 오버레이',
      act: '미니 액트 HUD',
      trade: '거래 귓속말 HUD',
      session: '파밍 세션 · Div/h HUD',
      note: '인게임 스티커 메모',
      chat: '수다방 HUD',
      cheat: '퀵 치트시트 HUD'
    };
    const box = document.getElementById('updateStatusBox');
    try {
      const res = await fetch(BRIDGE_BASE + '/api/hud/toggle', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ hud: hudName })
      });
      const data = await res.json();
      if (box && data && data.ok) {
        box.classList.remove('hidden');
        box.textContent = `✓ [${hudNamesKo[hudName] || hudName}] 토글 신호를 로컬 ExilePulse.exe에 전달했습니다. (화면 위/우측에 표시됨)`;
      }
    } catch (_) {
      launchDesktopProtocol('hud/' + encodeURIComponent(hudName));
    }
  }

  function launchDesktopProtocol(pathSuffix) {
    const statusBox = document.getElementById('appLaunchStatusBox') || document.getElementById('updateStatusBox');
    const targetUri = 'exilepulse://' + (pathSuffix || 'launch');
    if (statusBox) {
      statusBox.classList.remove('hidden');
      statusBox.textContent = `⚡ PC의 ExilePulse.exe 실행을 요청했습니다 (${targetUri})... 브라우저 확인 팝업이 뜨면 [열기]를 눌러주세요.`;
    }
    try {
      window.location.href = targetUri;
    } catch (_) {}

    let checks = 0;
    const poll = setInterval(async () => {
      checks++;
      await pollBridgeStatus();
      if (state.bridgeOnline) {
        clearInterval(poll);
        if (statusBox) {
          statusBox.textContent = '✓ ExilePulse.exe가 실행되어 웹사이트와 실시간 연결되었습니다!';
        }
      } else if (checks >= 6) {
        clearInterval(poll);
        if (statusBox) {
          statusBox.textContent = 'PC에 아직 ExilePulse.exe가 없거나 최초 실행 전입니다. 왼쪽 [⬇ Windows 오버레이 다운로드] 버튼으로 받은 뒤 한 번 실행해 주세요.';
        }
      }
    }, 850);
  }

  async function pollBridgeStatus() {
    const badge = document.getElementById('bridgeBadge');
    const text = document.getElementById('bridgeText');
    try {
      const info = await fetchJson(BRIDGE_BASE + '/api/status');
      state.bridgeOnline = true;
      state.bridgeInfo = info;
      if (info.league) state.activeLeague = info.league;
      badge.classList.remove('offline');
      badge.classList.add('online');
      text.textContent = `오버레이 연결됨 (${info.memoryMb} MB)`;
      const topDl = document.getElementById('topDownloadAppBtn');
      const topLaunch = document.getElementById('topLaunchAppBtn');
      if (topDl) topDl.classList.add('hidden');
      if (topLaunch) topLaunch.classList.add('hidden');
      document.getElementById('sideCompanionSummary').textContent =
        `ExilePulse.exe 실행 중 · 현재 메모리 ${info.memoryMb} MB · 통합 미니 툴바 및 핫키 활성`;

      if (info.currentZone && info.currentZone !== state.currentZone) {
        state.currentZone = info.currentZone;
        document.getElementById('detectedZoneText').textContent = info.currentZone;
        if (state.actsData) {
          for (const act of state.actsData.acts) {
            if (act.steps.some((s) => s.logMatchers.some((m) => info.currentZone.toLowerCase().includes(m.toLowerCase())))) {
              state.activeAct = act.actNumber;
              break;
            }
          }
          renderActs();
        }
      } else if (!info.currentZone) {
        document.getElementById('detectedZoneText').textContent = info.clientTxtPath
          ? 'Client.txt 감시 중 — 지역 이동 대기'
          : 'Client.txt 경로 미감지 (오버레이 트레이에서 지정 가능)';
      }

      renderCompanionDetails(info);
    } catch (_) {
      state.bridgeOnline = false;
      badge.classList.remove('online');
      badge.classList.add('offline');
      text.textContent = '웹 단독 모드';
      const topDl = document.getElementById('topDownloadAppBtn');
      const topLaunch = document.getElementById('topLaunchAppBtn');
      if (topDl) topDl.classList.remove('hidden');
      if (topLaunch) topLaunch.classList.remove('hidden');
      renderCompanionDetails(null);
    }
  }

  function renderCompanionDetails(info) {
    const el = document.getElementById('companionStatusDetails');
    if (!info) {
      el.innerHTML = `
        <div class="kv-row"><span class="muted">브릿지 상태</span><strong>미연결 (웹 단독 모드)</strong></div>
        <div class="kv-row"><span class="muted">실행 방법</span><strong>Start-ExilePulse.bat 실행</strong></div>
        <div class="kv-row"><span class="muted">로컬 포트</span><strong>127.0.0.1:48290</strong></div>
      `;
      return;
    }
    el.innerHTML = `
      <div class="kv-row"><span class="muted">브릿지 상태</span><strong style="color:var(--green)">정상 연결됨</strong></div>
      <div class="kv-row"><span class="muted">메모리 점유율</span><strong>${info.memoryMb} MB</strong></div>
      <div class="kv-row"><span class="muted">데이터 버전</span><strong>${escapeHtml(info.dataVersion || '--')}</strong></div>
      <div class="kv-row"><span class="muted">대기 거래 귓속말</span><strong>${info.activeWhispers || 0}건</strong></div>
      <div class="kv-row"><span class="muted">Client.txt 감시</span><strong>${escapeHtml(info.clientTxtPath || '자동 탐지 대기')}</strong></div>
      <div class="kv-row"><span class="muted">최근 감지 지역</span><strong>${escapeHtml(info.currentZone || '없음')}</strong></div>
    `;
  }

  // LOUNGE CHAT (Resizable Top Bar + Multi-tab BroadcastChannel + Bridge/Remote API)
  function getChatApiBase() {
    if (state.manifest && state.manifest.chatServerUrl) {
      return state.manifest.chatServerUrl.replace(/\/$/, '');
    }
    return BRIDGE_BASE;
  }

  function connectRemoteChatWebSocket() {
    if (!state.manifest || !state.manifest.chatServerUrl) return;
    try {
      const wsUrl = state.manifest.chatServerUrl.replace(/^http/, 'ws').replace(/\/$/, '') + '/ws?clientId=' + encodeURIComponent(state.chatClientId);
      const ws = new WebSocket(wsUrl);
      state.chatWs = ws;
      ws.onmessage = (ev) => {
        try {
          const msg = JSON.parse(ev.data);
          if (msg.type === 'message' && msg.data && msg.data.channel === state.chatChannel) {
            if (!state.chatMessages.some((m) => m.id === msg.data.id)) {
              state.chatMessages.push(msg.data);
              renderChatMessages(true);
            }
          } else if (msg.type === 'online' && typeof msg.count === 'number') {
            document.getElementById('chatOnlineCount').textContent = msg.count;
          }
        } catch (_) {}
      };
      ws.onclose = () => {
        state.chatWs = null;
        if (!document.hidden) {
          setTimeout(connectRemoteChatWebSocket, 5000);
        }
      };
    } catch (_) {}
  }

  function bindLoungeChat() {
    localStorage.setItem('exilepulse_chat_cid', state.chatClientId);

    const nickEl = document.getElementById('chatNickname');
    const clsEl = document.getElementById('chatClassSelect');
    const msgEl = document.getElementById('chatMessageInput');
    const msgsWrap = document.getElementById('chatMessages');
    const section = document.getElementById('loungeChatSection');

    nickEl.value = localStorage.getItem('exilepulse_chat_nick') || ('유배자_' + state.chatClientId.slice(2, 6));
    clsEl.value = localStorage.getItem('exilepulse_chat_cls') || '수도승';

    nickEl.addEventListener('change', () => localStorage.setItem('exilepulse_chat_nick', nickEl.value.trim() || '유배자'));
    clsEl.addEventListener('change', () => localStorage.setItem('exilepulse_chat_cls', clsEl.value));

    // Restore saved height / collapsed state
    const savedH = Number(localStorage.getItem('exilepulse_chat_h'));
    if (savedH >= 54 && savedH <= 460) {
      msgsWrap.style.height = savedH + 'px';
    }
    if (localStorage.getItem('exilepulse_chat_collapsed') === '1') {
      section.classList.add('collapsed');
      document.getElementById('btnChatCollapse').textContent = '펼치기';
    }

    // Multi-tab instant sync fallback
    if (typeof BroadcastChannel !== 'undefined') {
      state.chatBroadcast = new BroadcastChannel('exilepulse_lounge_chat');
      state.chatBroadcast.onmessage = (ev) => {
        if (ev.data && ev.data.type === 'msg') {
          if (ev.data.message.channel === state.chatChannel) {
            state.chatMessages.push(ev.data.message);
            renderChatMessages(true);
          }
        }
      };
    }

    // Channel switch buttons
    document.querySelectorAll('.lounge-channels .ch-btn').forEach((btn) => {
      btn.addEventListener('click', () => {
        state.chatChannel = btn.dataset.channel;
        document.querySelectorAll('.lounge-channels .ch-btn').forEach((b) => b.classList.toggle('active', b === btn));
        pollChatMessages(true);
      });
    });

    // Quick height controls
    const setHeight = (px) => {
      section.classList.remove('collapsed');
      document.getElementById('btnChatCollapse').textContent = '접기';
      localStorage.setItem('exilepulse_chat_collapsed', '0');
      const clamped = Math.max(54, Math.min(460, px));
      msgsWrap.style.height = clamped + 'px';
      localStorage.setItem('exilepulse_chat_h', String(clamped));
      requestAnimationFrame(() => {
        msgsWrap.scrollTop = msgsWrap.scrollHeight <= msgsWrap.clientHeight ? 0 : msgsWrap.scrollHeight;
      });
    };

    document.getElementById('btnChatCollapse').addEventListener('click', () => {
      const collapsed = section.classList.toggle('collapsed');
      document.getElementById('btnChatCollapse').textContent = collapsed ? '펼치기' : '접기';
      localStorage.setItem('exilepulse_chat_collapsed', collapsed ? '1' : '0');
    });
    document.getElementById('btnChatDefault').addEventListener('click', () => setHeight(92));
    document.getElementById('btnChatExpand').addEventListener('click', () => setHeight(270));
    document.getElementById('btnChatPopHud').addEventListener('click', () => toggleRemoteHud('chat'));
    document.getElementById('btnChatClearView').addEventListener('click', () => {
      const maxId = state.chatMessages.reduce((acc, m) => Math.max(acc, Number(m.id) || 0), 0);
      state.chatClearedBeforeId[state.chatChannel] = maxId;
      localStorage.setItem('exilepulse_chat_clear_ids', JSON.stringify(state.chatClearedBeforeId));
      renderChatMessages(false);
    });
    document.getElementById('btnChatUnmuteAll').addEventListener('click', () => {
      state.mutedUsers.clear();
      localStorage.setItem('exilepulse_muted_users', '[]');
      updateUnmuteButton();
      saveServerPrefs();
      renderChatMessages(false);
    });
    updateUnmuteButton();

    // Drag-to-resize bottom handle
    const handle = document.getElementById('chatResizeHandle');
    let dragging = false;
    let startY = 0;
    let startH = 92;

    handle.addEventListener('mousedown', (e) => {
      dragging = true;
      startY = e.clientY;
      startH = msgsWrap.getBoundingClientRect().height;
      document.body.style.userSelect = 'none';
      e.preventDefault();
    });

    window.addEventListener('mousemove', (e) => {
      if (!dragging) return;
      const nextH = Math.max(54, Math.min(460, Math.round(startH + (e.clientY - startY))));
      msgsWrap.style.height = nextH + 'px';
    });

    window.addEventListener('mouseup', () => {
      if (!dragging) return;
      dragging = false;
      document.body.style.userSelect = '';
      localStorage.setItem('exilepulse_chat_h', String(Math.round(msgsWrap.getBoundingClientRect().height)));
    });

    // Send & Share Item
    const doSend = async (shareCurrentItem) => {
      const text = msgEl.value.trim();
      let sharedItemName = '';
      let sharedItemPrice = '';
      let sharedItemRaw = '';

      if (shareCurrentItem && state.currentItem) {
        sharedItemName = state.currentItem.name;
        const ev = window.ExilePricing.evaluateItem(state.currentItem, state.currencies);
        sharedItemPrice = state.currentItem.isWaystone
          ? `T${state.currentItem.waystoneTier} 경로석`
          : ev.formatted.primary;
        sharedItemRaw = state.currentItem.rawText;
      }

      const finalText = text || (sharedItemName ? '이 아이템 어때요?' : '');
      if (!finalText) return;

      const payload = {
        channel: state.chatChannel,
        clientId: state.chatClientId,
        nickname: nickEl.value.trim() || '유배자',
        classTag: clsEl.value,
        text: finalText,
        sharedItemName,
        sharedItemPrice,
        sharedItemRaw
      };

      const errBanner = document.getElementById('chatErrorBanner');
      const showChatError = (msg) => {
        if (!errBanner) return;
        errBanner.textContent = '⚠ ' + msg;
        errBanner.classList.remove('hidden');
        clearTimeout(errBanner._t);
        errBanner._t = setTimeout(() => errBanner.classList.add('hidden'), 4000);
      };

      const reservedRx = /(?:시스템|관리자|운영자|개발자|어드민|공지|system|admin|moderator|\bgm\b|staff|official)/i;
      const blockedUrlRx = /(?:https?:\/\/|www\.|discord\.gg|open\.kakao\.com|bit\.ly|tinyurl\.com|t\.me\/)/i;
      if (reservedRx.test(payload.nickname)) {
        showChatError('사칭 방지를 위해 사용할 수 없는 닉네임입니다 (시스템/관리자/운영자 등).');
        return;
      }
      if (blockedUrlRx.test(payload.text)) {
        showChatError('피싱·사기 예방을 위해 외부 링크(URL/오픈채팅/디스코드 초대)는 입력할 수 없습니다.');
        return;
      }

      msgEl.value = '';
      if (errBanner) errBanner.classList.add('hidden');
      try {
        const res = await fetch(getChatApiBase() + '/api/chat/send', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify(payload)
        });
        const data = await res.json();
        if (data.ok) {
          await pollChatMessages(true);
        } else if (data.error) {
          showChatError(data.error);
        }
      } catch (_) {
        // Static web-only fallback (BroadcastChannel)
        const riskRx = /(?:버스|선불|대리|계좌|현금|카톡|오픈채팅|carry|bus|rmt|선입금)/i;
        const localMsg = {
          id: Date.now(),
          ...payload,
          sentAt: new Date().toTimeString().slice(0, 5),
          scamWarning: riskRx.test(finalText),
          isSystem: false
        };
        state.chatMessages.push(localMsg);
        renderChatMessages(true);
        if (state.chatBroadcast) state.chatBroadcast.postMessage({ type: 'msg', message: localMsg });
      }
    };

    state.sendLoungeMessage = async (customText) => {
      msgEl.value = customText;
      await doSend(false);
    };

    document.getElementById('btnChatSend').addEventListener('click', () => doSend(false));
    document.getElementById('btnChatShareItem').addEventListener('click', () => {
      if (!state.currentItem) {
        alert('먼저 시세 · 제작 탭에서 아이템을 불러오거나 붙여넣어 주세요.');
        return;
      }
      doSend(true);
    });
    msgEl.addEventListener('keydown', (e) => {
      if (e.key === 'Enter') {
        e.preventDefault();
        doSend(false);
      }
    });
  }

  async function pollChatMessages(forceScroll) {
    try {
      const url = `${getChatApiBase()}/api/chat/messages?channel=${encodeURIComponent(state.chatChannel)}&clientId=${encodeURIComponent(state.chatClientId)}`;
      const data = await fetchJson(url);
      if (data && data.ok) {
        document.getElementById('chatOnlineCount').textContent = data.onlineCount || 1;
        const prevLen = state.chatMessages.length;
        const prevLastId = prevLen ? state.chatMessages[prevLen - 1].id : 0;
        const nextMsgs = data.messages || [];
        const nextLastId = nextMsgs.length ? nextMsgs[nextMsgs.length - 1].id : 0;
        if (forceScroll || nextMsgs.length !== prevLen || nextLastId !== prevLastId) {
          state.chatMessages = nextMsgs;
          renderChatMessages(forceScroll || nextLastId !== prevLastId);
        }
      }
    } catch (_) {
      if (!state.chatMessages.length) {
        state.chatMessages = [{
          id: 1,
          channel: state.chatChannel,
          nickname: '시스템',
          classTag: '안내',
          text: '유배자 자유 수다방입니다. 여기서 버스·대리·거래 구인 시 발생하는 사기 피해에 대해 보장하지 않습니다.',
          sentAt: new Date().toTimeString().slice(0, 5),
          isSystem: true
        }];
        renderChatMessages(true);
      }
    }
  }

  function updateUnmuteButton() {
    const btn = document.getElementById('btnChatUnmuteAll');
    if (!btn) return;
    const count = state.mutedUsers.size;
    if (count > 0) {
      btn.textContent = `차단 해제 (${count})`;
      btn.classList.remove('hidden');
    } else {
      btn.classList.add('hidden');
    }
  }

  function renderChatMessages(scrollBottom) {
    const box = document.getElementById('chatMessages');
    box.innerHTML = '';
    const clearedId = Number(state.chatClearedBeforeId[state.chatChannel] || 0);
    state.chatMessages.forEach((m) => {
      if (!m.isSystem && state.mutedUsers.has(m.nickname)) return;
      if (!m.isSystem && Number(m.id || 0) <= clearedId) return;

      const line = document.createElement('div');
      line.className = 'chat-line' + (m.isSystem ? ' system' : '');

      line.innerHTML = `
        <span class="chat-time">[${escapeHtml(m.sentAt || '')}]</span>
        ${m.classTag ? `<span class="chat-cls-tag">${escapeHtml(m.classTag)}</span>` : ''}
        <span class="chat-nick">${escapeHtml(m.nickname)}:</span>
        <span class="chat-text">${escapeHtml(m.text)}</span>
        ${m.sharedItemName ? `<button type="button" class="chat-item-chip" title="클릭하여 시세 분석기로 불러오기">⚔ ${escapeHtml(m.sharedItemName)} (${escapeHtml(m.sharedItemPrice || '')})</button>` : ''}
        ${m.scamWarning ? `<span class="chat-scam-badge">⚠ 버스·거래 사기 미보장</span>` : ''}
        ${!m.isSystem ? `<button type="button" class="chat-mute-btn" title="이 유저의 채팅 숨기기">차단</button>` : ''}
      `;

      const chip = line.querySelector('.chat-item-chip');
      if (chip && m.sharedItemRaw) {
        chip.addEventListener('click', () => {
          switchTab('price');
          document.getElementById('itemInput').value = m.sharedItemRaw;
          analyzeText(m.sharedItemRaw);
        });
      }

      const muteBtn = line.querySelector('.chat-mute-btn');
      if (muteBtn) {
        muteBtn.addEventListener('click', () => {
          state.mutedUsers.add(m.nickname);
          localStorage.setItem('exilepulse_muted_users', JSON.stringify(Array.from(state.mutedUsers)));
          updateUnmuteButton();
          saveServerPrefs();
          renderChatMessages(false);
        });
      }

      box.appendChild(line);
    });
    if (scrollBottom) {
      box.scrollTop = box.scrollHeight;
    }
  }

  function escapeHtml(str) {
    return String(str || '')
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;');
  }

  init();
})();


/**
 * ExilePulse Real-Time Roll-Sensitive Price Engine
 * - Instantly recalculates estimated market price, sensitivity curve, and comparable listings
 *   whenever the user checks/unchecks a mod or drags any stat slider.
 * - Builds official PoE2 Trade search query payloads & URLs.
 */
window.ExilePricing = (function () {
  function seededNoise(seedStr) {
    let h = 2166136261;
    for (let i = 0; i < seedStr.length; i++) {
      h ^= seedStr.charCodeAt(i);
      h = Math.imul(h, 16777619);
    }
    return ((h >>> 0) % 1000) / 1000;
  }

  function formatCurrency(exaltedVal, divRate) {
    const rate = divRate || 145;
    if (exaltedVal >= rate * 0.85) {
      const divs = exaltedVal / rate;
      const divStr = divs >= 10 ? divs.toFixed(1) : divs.toFixed(2);
      return {
        primary: `${divStr} Div`,
        secondary: `≈ ${Math.round(exaltedVal).toLocaleString()} Ex`,
        unit: 'divine',
        value: Number(divStr)
      };
    }
    const exStr = exaltedVal >= 10 ? Math.round(exaltedVal).toString() : exaltedVal.toFixed(1);
    return {
      primary: `${exStr} Ex`,
      secondary: `≈ ${(exaltedVal / rate).toFixed(2)} Div`,
      unit: 'exalted',
      value: Number(exStr)
    };
  }

  function calcModContribution(mod) {
    if (!mod.enabled) return 0;
    const val = Number(mod.minValue) || 0;
    const ref = Math.max(1, Number(mod.refValue) || 50);
    const ratio = Math.max(0.15, val / ref);
    const raw = (mod.baseWeight || 4) * Math.pow(ratio, mod.curve || 1.5);
    return Math.max(1, raw);
  }

  function evaluateItem(item, currencyData) {
    const divRate = (currencyData && currencyData.divineToExalted) || 145;
    const uniqueMap = (currencyData && currencyData.uniqueBaselines) || {};
    const activeMods = item.mods.filter((m) => m.enabled);

    let estimatedEx = 2;
    const modContributions = {};

    // Unique item roll-curve model (e.g., Ingenuity 40% vs 76% vs 80%)
    const uniqueInfo =
      item.rarity === 'Unique' ? (uniqueMap[item.name] || uniqueMap[item.baseType] || null) : null;

    if (uniqueInfo) {
      let primaryMod = activeMods.find((m) => m.hasNumericValue) || item.mods.find((m) => m.hasNumericValue);
      if (primaryMod) {
        const val = Number(primaryMod.minValue) || uniqueInfo.minKey;
        const norm = Math.max(
          0.05,
          Math.min(1.35, (val - uniqueInfo.minKey * 0.75) / Math.max(1, uniqueInfo.maxKey - uniqueInfo.minKey * 0.75))
        );
        estimatedEx = uniqueInfo.baseEx * (0.28 + 1.45 * Math.pow(norm, uniqueInfo.exponent || 2.5));
        modContributions[primaryMod.uid] = estimatedEx;
      } else {
        estimatedEx = uniqueInfo.baseEx * 0.45;
      }
      if (item.corrupted) estimatedEx *= 0.88;
    } else {
      // Rare / Magic synergy model
      let sum = 0;
      let highTierCount = 0;
      for (const m of item.mods) {
        const c = calcModContribution(m);
        modContributions[m.uid] = Math.round(c);
        if (m.enabled) {
          sum += c;
          if (c >= 22) highTierCount++;
        }
      }

      // Synergy multiplier: combining 3+ strong mods multiplies value exponentially in PoE2
      const synergy = 1 + Math.max(0, activeMods.length - 1) * 0.24 + Math.max(0, highTierCount - 1) * 0.38;

      // Weapon DPS bonus
      let dpsBonus = 0;
      if (item.dps >= 250) {
        dpsBonus = Math.pow((item.dps - 200) / 90, 2.1) * 18;
      }

      // High ilvl crafting base bonus
      const ilvlFactor = item.itemLevel >= 82 ? 1.22 : item.itemLevel >= 78 ? 1.08 : 0.92;
      const corruptFactor = item.corrupted ? 0.85 : 1.0;

      estimatedEx = Math.max(1, (sum * synergy + dpsBonus) * ilvlFactor * corruptFactor);
    }

    // Confidence score based on selected mods
    const confidence = activeMods.length === 0 ? 40 : Math.min(96, 68 + activeMods.length * 6);
    const lowEx = Math.max(1, estimatedEx * 0.82);
    const highEx = Math.max(lowEx + 1, estimatedEx * 1.24);

    // Pick primary sensitive mod for curve chart
    let primaryMod = null;
    let bestScore = -1;
    for (const m of activeMods) {
      if (!m.hasNumericValue) continue;
      const score = modContributions[m.uid] || 0;
      if (score > bestScore) {
        bestScore = score;
        primaryMod = m;
      }
    }

    // Build sensitivity curve points (-20% to +20% on primaryMod)
    const curvePoints = [];
    if (primaryMod) {
      const steps = [-0.2, -0.1, 0, 0.1, 0.2];
      const savedVal = primaryMod.minValue;
      for (const delta of steps) {
        const testVal = Math.max(1, Math.round(savedVal * (1 + delta) * 10) / 10);
        primaryMod.minValue = testVal;
        const pointEx = quickEstimateOnly(item, currencyData, uniqueInfo);
        curvePoints.push({
          label: `${testVal}`,
          deltaPct: Math.round(delta * 100),
          value: testVal,
          exalted: Math.round(pointEx),
          isCurrent: delta === 0
        });
      }
      primaryMod.minValue = savedVal;
    }

    // Generate deterministic realistic comparable listings reflecting current filter thresholds
    const sellers = [
      'Kaelen_PoE2', 'ExileMarketKR', 'VaalCrafter', 'StormWeaver99',
      'DeadeyeFast', 'MonkBellSpam', 'AtlasRunner', 'DivineFlipper'
    ];
    const times = ['방금 전', '3분 전', '11분 전', '26분 전', '48분 전', '1시간 전', '3시간 전'];
    const listings = [];
    for (let i = 0; i < 6; i++) {
      const seed = `${item.name}_${i}_${activeMods.map((m) => m.minValue).join('_')}`;
      const noise = seededNoise(seed);
      const mult = 0.84 + i * 0.085 + (noise - 0.5) * 0.06;
      const listEx = Math.max(1, estimatedEx * mult);
      const formatted = formatCurrency(listEx, divRate);

      const modSnapshot = activeMods.slice(0, 2).map((m) => {
        const bump = Math.round(m.minValue * (1 + (i * 0.025 + noise * 0.06)));
        return `${m.ruleLabel} ${bump}`;
      });

      listings.push({
        priceEx: listEx,
        priceText: formatted.primary,
        priceSub: formatted.secondary,
        summary: modSnapshot.length ? modSnapshot.join(' · ') : '기본 베이스 일치',
        listedAt: times[(i + Math.floor(noise * 3)) % times.length],
        seller: sellers[(i + Math.floor(noise * sellers.length)) % sellers.length]
      });
    }
    listings.sort((a, b) => a.priceEx - b.priceEx);

    return {
      estimatedEx,
      lowEx,
      highEx,
      formatted: formatCurrency(estimatedEx, divRate),
      formattedLow: formatCurrency(lowEx, divRate),
      formattedHigh: formatCurrency(highEx, divRate),
      confidence,
      modContributions,
      primaryMod,
      curvePoints,
      listings
    };
  }

  function quickEstimateOnly(item, currencyData, uniqueInfo) {
    const activeMods = item.mods.filter((m) => m.enabled);
    if (uniqueInfo) {
      const primaryMod = activeMods.find((m) => m.hasNumericValue) || item.mods.find((m) => m.hasNumericValue);
      if (!primaryMod) return uniqueInfo.baseEx * 0.45;
      const val = Number(primaryMod.minValue) || uniqueInfo.minKey;
      const norm = Math.max(
        0.05,
        Math.min(1.35, (val - uniqueInfo.minKey * 0.75) / Math.max(1, uniqueInfo.maxKey - uniqueInfo.minKey * 0.75))
      );
      return uniqueInfo.baseEx * (0.28 + 1.45 * Math.pow(norm, uniqueInfo.exponent || 2.5)) * (item.corrupted ? 0.88 : 1);
    }
    let sum = 0;
    let highTierCount = 0;
    for (const m of activeMods) {
      const c = calcModContribution(m);
      sum += c;
      if (c >= 22) highTierCount++;
    }
    const synergy = 1 + Math.max(0, activeMods.length - 1) * 0.24 + Math.max(0, highTierCount - 1) * 0.38;
    const dpsBonus = item.dps >= 250 ? Math.pow((item.dps - 200) / 90, 2.1) * 18 : 0;
    const ilvlFactor = item.itemLevel >= 82 ? 1.22 : item.itemLevel >= 78 ? 1.08 : 0.92;
    return Math.max(1, (sum * synergy + dpsBonus) * ilvlFactor * (item.corrupted ? 0.85 : 1));
  }

  const KNOWN_RULE_STAT_IDS = {
    max_life: 'explicit.stat_3299347043',
    max_mana: 'explicit.stat_1050105434',
    max_es: 'explicit.stat_3489782002',
    move_speed: 'explicit.stat_2250533757',
    all_res: 'explicit.stat_2901986750',
    chaos_res: 'explicit.stat_2923486259',
    fire_res: 'explicit.stat_3372524247',
    cold_res: 'explicit.stat_4220027924',
    lightning_res: 'explicit.stat_1671376347',
    rarity: 'explicit.stat_3917489142',
    spirit: 'explicit.stat_3981240776',
    phys_pct: 'explicit.stat_1509134228',
    spell_dmg: 'explicit.stat_2974417149',
    cast_speed: 'explicit.stat_2891184298',
    attack_speed: 'explicit.stat_681332047',
    crit_chance: 'explicit.stat_587431675',
    crit_multi: 'explicit.stat_3556824919',
    all_attr: 'explicit.stat_1379411836'
  };

  function isKoreanText(str) {
    return /[\uAC00-\uD7A3]/.test(str || '');
  }

  function resolveCategoryOption(item) {
    const cls = (item.itemClass || '').toLowerCase().replace(/[\s-]+/g, '');
    const bt = (item.baseType || '').toLowerCase().replace(/[\s-]+/g, '');
    if (cls.includes('반지') || cls.includes('ring') || bt.includes('반지') || bt.includes('ring')) return 'accessory.ring';
    if (cls.includes('목걸이') || cls.includes('amulet')) return 'accessory.amulet';
    if (cls.includes('허리띠') || cls.includes('belt')) return 'accessory.belt';
    if (cls.includes('장화') || cls.includes('boot')) return 'armour.boots';
    if (cls.includes('장갑') || cls.includes('glove')) return 'armour.gloves';
    if (cls.includes('투구') || cls.includes('helmet')) return 'armour.helmet';
    if (cls.includes('갑옷') || cls.includes('bodyarmour')) return 'armour.chest';
    if (cls.includes('화살통') || cls.includes('quiver')) return 'armour.quiver';
    if (cls.includes('집중구') || cls.includes('focus') || cls.includes('foci')) return 'armour.focus';
    if (cls.includes('버클러') || cls.includes('buckler')) return 'armour.buckler';
    if (cls.includes('방패') || cls.includes('shield') || cls.includes('targe')) return 'armour.shield';
    if (cls.includes('석궁') || cls.includes('crossbow')) return 'weapon.crossbow';
    if (cls.includes('활') || cls.includes('bow')) return 'weapon.bow';
    if (cls.includes('육척봉') || cls.includes('quarterst')) return 'weapon.warstaff';
    if (cls.includes('마법봉') || cls.includes('wand')) return 'weapon.wand';
    if (cls.includes('셉터') || cls.includes('sceptre')) return 'weapon.sceptre';
    if (cls.includes('지팡이') || cls.includes('staves') || cls.includes('staff')) return 'weapon.staff';
    if (cls.includes('한손검') || cls.includes('onehandsword')) return 'weapon.onesword';
    if (cls.includes('양손검') || cls.includes('twohandsword')) return 'weapon.twosword';
    if (cls.includes('한손도끼') || cls.includes('onehandaxe')) return 'weapon.oneaxe';
    if (cls.includes('양손도끼') || cls.includes('twohandaxe')) return 'weapon.twoaxe';
    if (cls.includes('한손철퇴') || cls.includes('onehandmace')) return 'weapon.onemace';
    if (cls.includes('양손철퇴') || cls.includes('twohandmace')) return 'weapon.twomace';
    if (cls === '창' || cls.includes('spear')) return 'weapon.spear';
    if (cls.includes('도리깨') || cls.includes('flail')) return 'weapon.flail';
    if (cls.includes('단검') || cls.includes('dagger')) return 'weapon.dagger';
    if (cls.includes('클로') || cls.includes('claw')) return 'weapon.claw';
    if (cls.includes('부적') || cls.includes('talisman')) return 'weapon.talisman';
    if (cls.includes('주얼') || cls.includes('jewel')) return 'jewel';
    if (cls.includes('호신부') || cls.includes('charm')) return 'flask.charm';
    if (cls.includes('생명력플라스크') || cls.includes('lifeflask')) return 'flask.life';
    if (cls.includes('마나플라스크') || cls.includes('manaflask')) return 'flask.mana';
    if (cls.includes('서판') || cls.includes('tablet')) return 'map.tablet';
    if (cls.includes('유물') || cls.includes('relic')) return 'sanctum.relic';
    if (bt.includes('대검') || bt.includes('장검') || bt.includes('greatsword') || bt.includes('longsword')) return 'weapon.twosword';
    return null;
  }

  function buildTradeSearchPayload(item) {
    const filters = [];
    const seen = new Set();
    (item.mods || []).forEach((m) => {
      if (!m.enabled || m.isImplicit) return;
      let statId = KNOWN_RULE_STAT_IDS[m.ruleId];
      if (!statId && m.text) {
        if (/화염 저항|Fire Resistance/i.test(m.text)) statId = 'explicit.stat_3372524247';
        else if (/냉기 저항|Cold Resistance/i.test(m.text)) statId = 'explicit.stat_4220027924';
        else if (/번개 저항|Lightning Resistance/i.test(m.text)) statId = 'explicit.stat_1671376347';
      }
      if (!statId || seen.has(statId)) return;
      seen.add(statId);
      const entry = { id: statId };
      if (m.hasNumericValue && Number(m.minValue) > 0) {
        entry.value = { min: Number(m.minValue) };
      }
      filters.push(entry);
    });

    const query = {
      status: { option: 'available' },
      stats: [{ type: 'and', filters }]
    };

    const typeFilters = {};
    const cat = resolveCategoryOption(item);
    if (item.rarity === 'Unique' && item.name) {
      query.name = item.name;
      typeFilters.rarity = { option: 'unique' };
    } else {
      if (cat) typeFilters.category = { option: cat };
      else if (item.baseType) query.type = item.baseType;
      typeFilters.rarity = { option: 'nonunique' };
      if (item.itemLevel >= 75) {
        typeFilters.ilvl = { min: Math.max(1, item.itemLevel - 2) };
      }
    }

    // Use PoE2 official Trade2 default ("Exalted Orb Equivalent") so Chaos/Annul/Exalted/Divine all match
    if (Object.keys(typeFilters).length > 0) {
      query.filters = {
        type_filters: { filters: typeFilters }
      };
    }

    return {
      query,
      sort: { price: 'asc' }
    };
  }

  async function encodeTradeQueryIdAsync(queryObj) {
    if (!queryObj || typeof CompressionStream === 'undefined') return '';
    try {
      const json = JSON.stringify(queryObj);
      const stream = new Blob([json]).stream().pipeThrough(new CompressionStream('gzip'));
      const buf = new Uint8Array(await new Response(stream).arrayBuffer());
      let bin = '';
      for (let i = 0; i < buf.length; i++) bin += String.fromCharCode(buf[i]);
      return btoa(bin).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
    } catch (_) {
      return '';
    }
  }

  function buildOfficialTradeUrl(item, league, queryId) {
    const isKr = isKoreanText(item.rawText || item.name || item.baseType || item.itemClass);
    const origin = isKr ? 'https://poe.kakaogames.com' : 'https://www.pathofexile.com';
    const lg = encodeURIComponent(league || 'Standard');
    if (queryId) {
      return `${origin}/trade2/search/poe2/${lg}/${encodeURIComponent(queryId)}`;
    }
    return `${origin}/trade2/search/poe2/${lg}`;
  }

  async function buildDirectTradeUrlAsync(item, league) {
    const payload = buildTradeSearchPayload(item);
    const qid = await encodeTradeQueryIdAsync(payload.query);
    return buildOfficialTradeUrl(item, league, qid || null);
  }

  return {
    evaluateItem,
    formatCurrency,
    buildTradeSearchPayload,
    buildOfficialTradeUrl,
    buildDirectTradeUrlAsync
  };
})();

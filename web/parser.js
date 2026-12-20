/**
 * ExilePulse PoE2 Clipboard Item Parser (Korean & English)
 * - Parses rarity, class, name, base, ilvl, quality, DPS/ES, corrupted state, Waystone metadata.
 * - Computes Affix Type (prefix/suffix), Tier (T1~T6), Open Crafting Slots, and Waystone Danger flags.
 */
window.ExileParser = (function () {
  function detectRarity(line) {
    const clean = line.trim();
    const m = clean.match(/^(?:아이템 희귀도|Rarity):\s*(.+)$/i);
    if (!m) return null;
    const raw = m[1].trim().toLowerCase();
    if (raw.includes('고유') || raw.includes('unique')) return 'Unique';
    if (raw.includes('희귀') || raw.includes('rare')) return 'Rare';
    if (raw.includes('마법') || raw.includes('magic')) return 'Magic';
    if (raw.includes('화폐') || raw.includes('currency')) return 'Currency';
    return 'Normal';
  }

  function extractNumbers(text) {
    const matches = text.match(/[0-9]+(?:\.[0-9]+)?/g);
    return matches ? matches.map(Number) : [];
  }

  function computeTierLabel(val, tiers) {
    if (!val || val <= 0 || !Array.isArray(tiers) || !tiers.length) return '';
    for (let i = 0; i < tiers.length; i++) {
      if (val >= tiers[i]) return 'T' + (i + 1);
    }
    return 'T' + (tiers.length + 1);
  }

  function matchRule(modText, rules) {
    for (const rule of rules) {
      if (rule.id === 'generic_low') continue;
      for (const pat of rule.patterns || []) {
        try {
          const rx = new RegExp(pat, 'i');
          if (rx.test(modText)) {
            const nums = extractNumbers(modText);
            let value = nums.length ? nums[0] : 1;
            if (rule.id === 'flat_dmg' && nums.length >= 2) {
              value = Math.round(((nums[0] + nums[1]) / 2) * 10) / 10;
            }
            return { rule, value };
          }
        } catch (_) {}
      }
    }
    const nums = extractNumbers(modText);
    const fallback = rules.find((r) => r.id === 'generic_low') || {
      id: 'generic_low',
      label: '기타 옵션',
      category: 'low',
      affixType: 'suffix',
      tiers: [],
      autoSelect: false,
      refValue: 50,
      maxCap: 200,
      baseWeight: 4,
      curve: 1.15,
      tradeStatId: 'explicit.stat_generic'
    };
    return { rule: fallback, value: nums.length ? nums[0] : 0 };
  }

  function evaluateWaystoneMod(modText, waystoneRules, enabledRuleIds) {
    if (!Array.isArray(waystoneRules)) return null;
    for (const r of waystoneRules) {
      if (enabledRuleIds && !enabledRuleIds.has(r.id)) continue;
      for (const pat of r.patterns || []) {
        try {
          if (new RegExp(pat, 'i').test(modText)) {
            return {
              ruleId: r.id,
              level: r.severity || 'warn',
              name: r.name,
              reason: r.reason
            };
          }
        } catch (_) {}
      }
    }
    return null;
  }

  function parseItem(rawText, modWeightsData, waystoneData, enabledWaystoneRuleIds) {
    if (!rawText || !rawText.trim()) return null;
    const rules = (modWeightsData && modWeightsData.rules) || [];
    const wsRules = (waystoneData && waystoneData.rules) || [];
    const normalized = rawText.replace(/\r\n/g, '\n').trim();
    const sections = normalized
      .split(/\n-{4,}\n/)
      .map((sec) => sec.split('\n').map((l) => l.trim()).filter(Boolean))
      .filter((sec) => sec.length > 0);

    if (!sections.length) return null;

    const item = {
      rawText: normalized,
      itemClass: '',
      rarity: 'Rare',
      name: '',
      baseType: '',
      itemLevel: 0,
      quality: 0,
      corrupted: false,
      dps: 0,
      physDps: 0,
      aps: 0,
      energyShield: 0,
      armour: 0,
      evasion: 0,
      prefixCount: 0,
      suffixCount: 0,
      craftingHint: '',
      isWaystone: false,
      waystoneTier: 0,
      waystoneDropPct: 0,
      fatalDangerCount: 0,
      warnDangerCount: 0,
      mods: []
    };

    const header = sections[0];
    const nameLines = [];
    for (const line of header) {
      if (/^(?:아이템 종류|Item Class):/i.test(line)) {
        item.itemClass = line.split(':').slice(1).join(':').trim();
        if (/경로석|waystone|map/i.test(item.itemClass)) item.isWaystone = true;
        continue;
      }
      const r = detectRarity(line);
      if (r) {
        item.rarity = r;
        continue;
      }
      nameLines.push(line);
    }

    if (nameLines.length >= 2) {
      item.name = nameLines[0];
      item.baseType = nameLines[1];
    } else if (nameLines.length === 1) {
      item.name = nameLines[0];
      item.baseType = nameLines[0];
    } else {
      item.name = '알 수 없는 아이템';
      item.baseType = '';
    }

    if (/경로석|waystone/i.test(item.baseType)) item.isWaystone = true;

    let physRange = null;
    let eleTotalAvg = 0;

    for (let i = 1; i < sections.length; i++) {
      const sec = sections[i];
      const joined = sec.join('\n');

      if (/^(?:요구 사항|Requirements):/i.test(sec[0])) continue;

      let isMetaSection = false;
      for (const line of sec) {
        const wtMatch = line.match(/^(?:경로석 티어|Waystone Tier):\s*(\d+)/i);
        if (wtMatch) {
          item.isWaystone = true;
          item.waystoneTier = parseInt(wtMatch[1], 10);
          isMetaSection = true;
          continue;
        }
        const wdMatch = line.match(/^(?:경로석 드랍 확률|Waystone Drop Chance):\s*\+?(\d+)%/i);
        if (wdMatch) {
          item.isWaystone = true;
          item.waystoneDropPct = parseInt(wdMatch[1], 10);
          isMetaSection = true;
          continue;
        }
        const ilvlMatch = line.match(/^(?:아이템 레벨|Item Level):\s*(\d+)/i);
        if (ilvlMatch) {
          item.itemLevel = parseInt(ilvlMatch[1], 10);
          isMetaSection = true;
          continue;
        }
        const qualMatch = line.match(/^(?:퀄리티|Quality):\s*\+?(\d+)%/i);
        if (qualMatch) {
          item.quality = parseInt(qualMatch[1], 10);
          isMetaSection = true;
          continue;
        }
        const physMatch = line.match(/^(?:물리 피해|Physical Damage):\s*(\d+)-(\d+)/i);
        if (physMatch) {
          physRange = [Number(physMatch[1]), Number(physMatch[2])];
          isMetaSection = true;
          continue;
        }
        const eleMatch = line.match(/^(?:원소 피해|Elemental Damage):\s*(.+)/i);
        if (eleMatch) {
          const pairs = eleMatch[1].match(/\d+-\d+/g) || [];
          pairs.forEach((p) => {
            const [a, b] = p.split('-').map(Number);
            eleTotalAvg += (a + b) / 2;
          });
          isMetaSection = true;
          continue;
        }
        const apsMatch = line.match(/^(?:초당 공격 횟수|Attacks per Second):\s*([0-9.]+)/i);
        if (apsMatch) {
          item.aps = Number(apsMatch[1]);
          isMetaSection = true;
          continue;
        }
        const esMatch = line.match(/^(?:에너지 보호막|Energy Shield):\s*(\d+)/i);
        if (esMatch) {
          item.energyShield = parseInt(esMatch[1], 10);
          isMetaSection = true;
          continue;
        }
        const arMatch = line.match(/^(?:방어도|Armour):\s*(\d+)/i);
        if (arMatch) {
          item.armour = parseInt(arMatch[1], 10);
          isMetaSection = true;
          continue;
        }
        const evMatch = line.match(/^(?:회피|Evasion Rating):\s*(\d+)/i);
        if (evMatch) {
          item.evasion = parseInt(evMatch[1], 10);
          isMetaSection = true;
          continue;
        }
        if (/^(?:치명타 확률|Critical Hit Chance|무기 범위|Weapon Range|소켓|Sockets):/i.test(line)) {
          isMetaSection = true;
          continue;
        }
        if (/^(?:타락|Corrupted)$/i.test(line)) {
          item.corrupted = true;
          isMetaSection = true;
          continue;
        }
      }

      if (isMetaSection) continue;

      if (/(?:장착하십시오|우클릭하면|Shift\s*클릭|Place into an allocated|Right click to|Shift click to)/i.test(joined) && sec.length <= 3) {
        continue;
      }

      if (item.rarity === 'Unique' && i === sections.length - 1 && !/\d/.test(joined) && sec.length <= 4) {
        continue;
      }

      let pendingAffix = null;
      let pendingImp = false;
      let pendingTier = null;

      for (const line of sec) {
        if (/^(?:미확인|Unidentified|타락|Corrupted|분열됨|Fractured Item|미러 복제됨|Mirrored)$/i.test(line)) {
          if (/타락|Corrupted/i.test(line)) item.corrupted = true;
          continue;
        }
        if (/(?:장착하십시오|우클릭하면|Shift\s*클릭|Place into an allocated|Right click to|Shift click to)/i.test(line)) {
          continue;
        }
        if (line.startsWith('{') && line.endsWith('}')) {
          pendingImp = /타락 향상|고정|인챈트|Implicit|Enchant/i.test(line);
          if (pendingImp) pendingAffix = 'implicit';
          else if (/접두어|Prefix/i.test(line)) pendingAffix = 'prefix';
          else if (/접미어|Suffix/i.test(line)) pendingAffix = 'suffix';
          else if (/고유|Unique/i.test(line)) pendingAffix = 'unique';
          else pendingAffix = null;
          const tm = line.match(/(?:등급|Tier)\s*:\s*(\d+)/i);
          pendingTier = tm ? ('T' + tm[1]) : null;
          continue;
        }
        const isImplicit = pendingImp || /\((?:implicit|고정|인챈트|enchant)\)/i.test(line);
        const cleanText = line
          .replace(/\s*\((?:implicit|고정|enchant|인챈트|crafted|제작|fractured|분열|desecrated|모독|augmented|증폭|unmet)\)\s*/gi, ' ')
          .replace(/\(\s*-?[0-9]+(?:\.[0-9]+)?\s*[-–~]\s*-?[0-9]+(?:\.[0-9]+)?\s*\)/g, '')
          .replace(/\s+/g, ' ')
          .trim();
        if (!cleanText) continue;
        const { rule, value } = matchRule(cleanText, rules);

        const maxSlider = Math.max(Math.ceil(value * 1.45), rule.maxCap || Math.ceil(value * 1.5), 10);
        const minSlider = value > 0 ? Math.max(0, Math.floor(value * 0.4)) : 0;
        const danger = item.isWaystone ? evaluateWaystoneMod(cleanText, wsRules, enabledWaystoneRuleIds) : null;

        if (danger) {
          if (danger.level === 'fatal') item.fatalDangerCount++;
          else if (danger.level === 'warn') item.warnDangerCount++;
        }

        item.mods.push({
          uid: 'm_' + item.mods.length,
          text: cleanText,
          isImplicit,
          ruleId: rule.id,
          ruleLabel: rule.label,
          category: rule.category,
          affixType: isImplicit ? 'implicit' : (pendingAffix || rule.affixType || 'suffix'),
          tierLabel: pendingTier || computeTierLabel(value, rule.tiers),
          danger,
          tradeStatId: rule.tradeStatId,
          refValue: rule.refValue || 50,
          baseWeight: rule.baseWeight || 4,
          curve: rule.curve || 1.2,
          originalValue: value,
          minValue: value,
          sliderMin: minSlider,
          sliderMax: maxSlider,
          hasNumericValue: value > 0,
          enabled: item.rarity === 'Unique' ? false : (!isImplicit && Boolean(rule.autoSelect))
        });
      }
    }

    if (physRange && item.aps > 0) {
      item.physDps = Math.round(((physRange[0] + physRange[1]) / 2) * item.aps);
      item.dps = Math.round((((physRange[0] + physRange[1]) / 2) + eleTotalAvg) * item.aps);
    }

    if (!item.isWaystone && (item.rarity === 'Rare' || item.rarity === 'Magic')) {
      let pref = 0;
      let suff = 0;
      item.mods.forEach((m) => {
        if (m.isImplicit) return;
        if (m.affixType === 'prefix') pref++;
        else suff++;
      });
      const maxSide = item.rarity === 'Magic' ? 1 : 3;
      if (suff > maxSide) { pref += (suff - maxSide); suff = maxSide; }
      if (pref > maxSide) { suff += (pref - maxSide); pref = maxSide; }
      item.prefixCount = Math.min(maxSide, pref);
      item.suffixCount = Math.min(maxSide, suff);
      const openPref = Math.max(0, maxSide - item.prefixCount);
      const openSuff = Math.max(0, maxSide - item.suffixCount);

      if (item.corrupted) {
        item.craftingHint = '타락 아이템 — 추가 제작/오브 사용 불가';
      } else if (openPref > 0 || openSuff > 0) {
        item.craftingHint = `빈 슬롯: 접두 ${openPref}칸 / 접미 ${openSuff}칸 — 엑잘티드 오브 제작 가치 높음!`;
      } else {
        item.craftingHint = '6옵션 가득 참 — 카오스/소멸 오브 도박만 가능';
      }
    } else if (item.rarity === 'Unique') {
      item.craftingHint = item.corrupted
        ? '타락 고유 아이템 (바알 인챈트/수정 불가)'
        : '고유 아이템 — 신성한 오브(Divine)로 핵심 수치 재굴림 가능';
    }

    let enabledCnt = item.mods.filter((m) => m.enabled).length;
    if (!item.isWaystone && item.rarity !== 'Unique' && enabledCnt < 2) {
      for (const m of item.mods) {
        if (enabledCnt >= 3) break;
        if (!m.enabled && !m.isImplicit && m.hasNumericValue) {
          m.enabled = true;
          enabledCnt++;
        }
      }
    }
    if (item.rarity !== 'Unique' && item.mods.length && enabledCnt === 0) {
      item.mods[0].enabled = true;
    }

    return item;
  }

  return { parseItem, evaluateWaystoneMod };
})();

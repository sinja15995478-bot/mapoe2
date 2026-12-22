using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ExilePulse
{
    public static class ItemParser
    {
        private static readonly Regex RarityRx = new Regex(@"^(?:아이템 희귀도|Rarity):\s*(.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex ClassRx = new Regex(@"^(?:아이템 종류|Item Class):\s*(.+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex IlvlRx = new Regex(@"^(?:아이템 레벨|Item Level):\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex QualRx = new Regex(@"^(?:퀄리티|Quality):\s*\+?(\d+)%", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex StackRx = new Regex(@"^(?:중첩 크기|Stack Size):\s*([\d,]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex PhysRx = new Regex(@"^(?:물리 피해|Physical Damage):\s*(\d+)-(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex EleRx = new Regex(@"^(?:원소 피해|Elemental Damage):\s*(.+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex ApsRx = new Regex(@"^(?:초당 공격 횟수|Attacks per Second):\s*([0-9.]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex EsRx = new Regex(@"^(?:에너지 보호막|Energy Shield):\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex ArmRx = new Regex(@"^(?:방어도|Armour):\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex EvaRx = new Regex(@"^(?:회피|Evasion Rating):\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex WaystoneTierRx = new Regex(@"^(?:경로석 티어|Waystone Tier):\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex WaystoneDropRx = new Regex(@"^(?:경로석 드랍 확률|Waystone Drop Chance):\s*\+?(\d+)%", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex NumRx = new Regex(@"[0-9]+(?:\.[0-9]+)?", RegexOptions.Compiled);
        private static readonly Regex TagStripRx = new Regex(@"\s*\((?:implicit|고정|enchant|인챈트|crafted|제작|fractured|분열|desecrated|모독|훼손|rune|룬|augmented|증폭|unmet)\)\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RollRangeRx = new Regex(@"\(\s*(-?[0-9]+(?:\.[0-9]+)?)\s*[-–~]\s*(-?[0-9]+(?:\.[0-9]+)?)\s*\)", RegexOptions.Compiled);
        private static readonly Regex AdvHeaderTierRx = new Regex(@"(?:등급|Tier)\s*:\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex HelperLineRx = new Regex(@"(?:장착하십시오|우클릭하면|Shift\s*클릭|Place into an allocated|Right click to|Shift click to|Hold Alt|보관함에서|아이템에 적용하여)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static bool LooksLikePoEItem(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            return text.IndexOf("아이템 희귀도:", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("Rarity:", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("아이템 종류:", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   text.IndexOf("Item Class:", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static ParsedItem Parse(string rawText, ModWeightsData modWeights)
        {
            return Parse(rawText, modWeights, null, null);
        }

        public static ParsedItem Parse(string rawText, ModWeightsData modWeights, WaystoneData waystones)
        {
            return Parse(rawText, modWeights, waystones, null);
        }

        public static ParsedItem Parse(string rawText, ModWeightsData modWeights, WaystoneData waystones, HashSet<string> enabledWaystoneRuleIds)
        {
            if (string.IsNullOrWhiteSpace(rawText)) return null;

            List<ModRule> rules = (modWeights != null && modWeights.rules != null)
                ? modWeights.rules
                : new List<ModRule>();

            List<WaystoneRule> wsRules = (waystones != null && waystones.rules != null)
                ? waystones.rules
                : new List<WaystoneRule>();

            string normalized = rawText.Replace("\r\n", "\n").Trim();
            string[] rawSections = Regex.Split(normalized, @"\n-{4,}\n");
            List<List<string>> sections = new List<List<string>>();

            foreach (string sec in rawSections)
            {
                string[] lines = sec.Split('\n');
                List<string> cleaned = new List<string>();
                foreach (string l in lines)
                {
                    string t = l.Trim();
                    if (t.Length > 0) cleaned.Add(t);
                }
                if (cleaned.Count > 0) sections.Add(cleaned);
            }

            if (sections.Count == 0) return null;

            ParsedItem item = new ParsedItem();
            item.RawText = normalized;

            // Header section
            List<string> nameLines = new List<string>();
            foreach (string line in sections[0])
            {
                Match cm = ClassRx.Match(line);
                if (cm.Success)
                {
                    item.ItemClass = cm.Groups[1].Value.Trim();
                    if (item.ItemClass.IndexOf("경로석", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        item.ItemClass.IndexOf("Waystone", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        item.ItemClass.IndexOf("Map", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        item.IsWaystone = true;
                    }
                    continue;
                }
                Match rm = RarityRx.Match(line);
                if (rm.Success)
                {
                    string rawR = rm.Groups[1].Value.Trim().ToLowerInvariant();
                    if (rawR.Contains("고유") || rawR.Contains("unique")) item.Rarity = "Unique";
                    else if (rawR.Contains("희귀") || rawR.Contains("rare")) item.Rarity = "Rare";
                    else if (rawR.Contains("마법") || rawR.Contains("magic")) item.Rarity = "Magic";
                    else if (rawR.Contains("화폐") || rawR.Contains("currency")) item.Rarity = "Currency";
                    else item.Rarity = "Normal";
                    continue;
                }
                nameLines.Add(line);
            }

            if (nameLines.Count >= 2)
            {
                item.Name = nameLines[0];
                item.BaseType = nameLines[1];
            }
            else if (nameLines.Count == 1)
            {
                item.Name = nameLines[0];
                item.BaseType = nameLines[0];
            }
            else
            {
                item.Name = "알 수 없는 아이템";
                item.BaseType = "";
            }

            if ((item.BaseType ?? "").IndexOf("경로석", StringComparison.OrdinalIgnoreCase) >= 0 ||
                (item.BaseType ?? "").IndexOf("Waystone", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                item.IsWaystone = true;
            }

            double physMin = 0, physMax = 0;
            bool hasPhys = false;
            double eleAvg = 0;

            for (int i = 1; i < sections.Count; i++)
            {
                List<string> sec = sections[i];
                if (Regex.IsMatch(sec[0], @"^(?:요구 사항|Requirements):", RegexOptions.IgnoreCase))
                    continue;

                bool isMetaSection = false;
                foreach (string line in sec)
                {
                    Match m;
                    if ((m = WaystoneTierRx.Match(line)).Success)
                    {
                        item.IsWaystone = true;
                        item.WaystoneTier = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                        isMetaSection = true;
                        continue;
                    }
                    if ((m = WaystoneDropRx.Match(line)).Success)
                    {
                        item.IsWaystone = true;
                        item.WaystoneDropPct = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                        isMetaSection = true;
                        continue;
                    }
                    if ((m = IlvlRx.Match(line)).Success)
                    {
                        item.ItemLevel = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                        isMetaSection = true;
                        continue;
                    }
                    if ((m = QualRx.Match(line)).Success)
                    {
                        item.Quality = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                        isMetaSection = true;
                        continue;
                    }
                    if ((m = StackRx.Match(line)).Success)
                    {
                        int stVal;
                        if (int.TryParse(m.Groups[1].Value.Replace(",", ""), NumberStyles.Any, CultureInfo.InvariantCulture, out stVal) && stVal > 0)
                            item.StackSize = stVal;
                        isMetaSection = true;
                        continue;
                    }
                    if ((m = PhysRx.Match(line)).Success)
                    {
                        physMin = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                        physMax = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                        hasPhys = true;
                        isMetaSection = true;
                        continue;
                    }
                    if ((m = EleRx.Match(line)).Success)
                    {
                        MatchCollection pairs = Regex.Matches(m.Groups[1].Value, @"(\d+)-(\d+)");
                        foreach (Match pm in pairs)
                        {
                            double a = double.Parse(pm.Groups[1].Value, CultureInfo.InvariantCulture);
                            double b = double.Parse(pm.Groups[2].Value, CultureInfo.InvariantCulture);
                            eleAvg += (a + b) / 2.0;
                        }
                        isMetaSection = true;
                        continue;
                    }
                    if ((m = ApsRx.Match(line)).Success)
                    {
                        item.Aps = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                        isMetaSection = true;
                        continue;
                    }
                    if ((m = EsRx.Match(line)).Success)
                    {
                        item.EnergyShield = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                        isMetaSection = true;
                        continue;
                    }
                    if ((m = ArmRx.Match(line)).Success)
                    {
                        item.Armour = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                        isMetaSection = true;
                        continue;
                    }
                    if ((m = EvaRx.Match(line)).Success)
                    {
                        item.Evasion = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                        isMetaSection = true;
                        continue;
                    }
                    Match sockM = Regex.Match(line, @"^(?:소켓|홈|Sockets):\s*(.+)$", RegexOptions.IgnoreCase);
                    if (sockM.Success)
                    {
                        string sv = sockM.Groups[1].Value;
                        int cnt = 0;
                        foreach (char ch in sv)
                        {
                            if (ch == 'S' || ch == 's' || ch == 'R' || ch == 'G' || ch == 'B' || ch == 'W' || ch == 'A') cnt++;
                        }
                        if (cnt > 0) item.RuneSockets = cnt;
                        isMetaSection = true;
                        continue;
                    }
                    if (Regex.IsMatch(line, @"^(?:치명타 확률|Critical Hit Chance|무기 범위|Weapon Range):", RegexOptions.IgnoreCase))
                    {
                        isMetaSection = true;
                        continue;
                    }
                    if (Regex.IsMatch(line, @"^(?:타락|Corrupted)$", RegexOptions.IgnoreCase))
                    {
                        item.Corrupted = true;
                        isMetaSection = true;
                        continue;
                    }
                    if (Regex.IsMatch(line, @"^(?:분열됨|분열된 아이템|Fractured Item)$", RegexOptions.IgnoreCase))
                    {
                        item.Fractured = true;
                        isMetaSection = true;
                        continue;
                    }
                    if (Regex.IsMatch(line, @"^(?:훼손됨|모독됨|Desecrated)$", RegexOptions.IgnoreCase))
                    {
                        item.Desecrated = true;
                        isMetaSection = true;
                        continue;
                    }
                    if (Regex.IsMatch(line, @"^(?:미러 복제됨|복제됨|Mirrored)$", RegexOptions.IgnoreCase))
                    {
                        item.Mirrored = true;
                        isMetaSection = true;
                        continue;
                    }
                }

                if (isMetaSection) continue;

                // Skip instructional / helper text sections (e.g., Jewel socket instructions)
                string joined = string.Join("\n", sec.ToArray());
                if (HelperLineRx.IsMatch(joined) && sec.Count <= 3)
                    continue;

                // Skip flavor text on uniques
                if (item.Rarity == "Unique" && i == sections.Count - 1 && !Regex.IsMatch(joined, @"\d") && sec.Count <= 4)
                    continue;

                // Track PoE2 Advanced Mod Description headers (from Ctrl+Alt+C / Alt+E)
                string pendingAffixType = null;
                bool pendingIsImplicit = false;
                bool pendingIsFractured = false;
                bool pendingIsDesecrated = false;
                string pendingTier = null;

                foreach (string line in sec)
                {
                    if (Regex.IsMatch(line, @"^(?:미확인|Unidentified|타락|Corrupted|분열됨|분열된 아이템|Fractured Item|훼손됨|모독됨|Desecrated|미러 복제됨|복제됨|Mirrored)$", RegexOptions.IgnoreCase))
                    {
                        if (line.IndexOf("타락", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            line.IndexOf("Corrupted", StringComparison.OrdinalIgnoreCase) >= 0)
                            item.Corrupted = true;
                        if (line.IndexOf("분열", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            line.IndexOf("Fractured", StringComparison.OrdinalIgnoreCase) >= 0)
                            item.Fractured = true;
                        if (line.IndexOf("훼손", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            line.IndexOf("모독", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            line.IndexOf("Desecrated", StringComparison.OrdinalIgnoreCase) >= 0)
                            item.Desecrated = true;
                        if (line.IndexOf("복제", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            line.IndexOf("Mirrored", StringComparison.OrdinalIgnoreCase) >= 0)
                            item.Mirrored = true;
                        continue;
                    }

                    if (HelperLineRx.IsMatch(line))
                        continue;

                    // Parse PoE2 Advanced Mod Header: { 접두어 속성 부여 "치명상의" (등급: 1) — 피해, 공격 }
                    if (line.StartsWith("{") && line.EndsWith("}"))
                    {
                        pendingIsImplicit =
                            line.IndexOf("타락 향상", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            line.IndexOf("고정", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            line.IndexOf("인챈트", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            line.IndexOf("Implicit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            line.IndexOf("Enchant", StringComparison.OrdinalIgnoreCase) >= 0;

                        pendingIsFractured =
                            line.IndexOf("분열", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            line.IndexOf("Fractured", StringComparison.OrdinalIgnoreCase) >= 0;

                        pendingIsDesecrated =
                            line.IndexOf("훼손", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            line.IndexOf("모독", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            line.IndexOf("Desecrated", StringComparison.OrdinalIgnoreCase) >= 0;

                        if (pendingIsFractured) item.Fractured = true;
                        if (pendingIsDesecrated) item.Desecrated = true;

                        if (pendingIsImplicit) pendingAffixType = "implicit";
                        else if (line.IndexOf("접두어", StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf("Prefix", StringComparison.OrdinalIgnoreCase) >= 0)
                            pendingAffixType = "prefix";
                        else if (line.IndexOf("접미어", StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf("Suffix", StringComparison.OrdinalIgnoreCase) >= 0)
                            pendingAffixType = "suffix";
                        else if (line.IndexOf("고유", StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf("Unique", StringComparison.OrdinalIgnoreCase) >= 0)
                            pendingAffixType = "unique";
                        else
                            pendingAffixType = null;

                        Match tm = AdvHeaderTierRx.Match(line);
                        pendingTier = tm.Success ? ("T" + tm.Groups[1].Value) : null;
                        continue;
                    }

                    bool isImplicit = pendingIsImplicit || Regex.IsMatch(line, @"\((?:implicit|고정|enchant|인챈트)\)", RegexOptions.IgnoreCase);
                    bool isFractured = pendingIsFractured || Regex.IsMatch(line, @"\((?:fractured|분열)\)", RegexOptions.IgnoreCase);
                    bool isDesecrated = pendingIsDesecrated || Regex.IsMatch(line, @"\((?:desecrated|모독|훼손)\)", RegexOptions.IgnoreCase);
                    bool isRuneMod = Regex.IsMatch(line, @"\((?:rune|룬)\)", RegexOptions.IgnoreCase) || line.StartsWith("결속됨:") || line.StartsWith("Bonded:");
                    if (isFractured) item.Fractured = true;
                    if (isDesecrated) item.Desecrated = true;

                    double rollMin = 0, rollMax = 0;
                    Match rmRoll = RollRangeRx.Match(line);
                    if (rmRoll.Success)
                    {
                        double r1, r2;
                        if (double.TryParse(rmRoll.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out r1) &&
                            double.TryParse(rmRoll.Groups[2].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out r2))
                        {
                            rollMin = Math.Min(r1, r2);
                            rollMax = Math.Max(r1, r2);
                        }
                    }

                    string strippedTags = TagStripRx.Replace(line, " ").Trim();
                    string cleanText = RollRangeRx.Replace(strippedTags, "").Trim();
                    cleanText = Regex.Replace(cleanText, @"\s+", " ");
                    if (string.IsNullOrWhiteSpace(cleanText)) continue;

                    ModRule matchedRule;
                    double val;
                    MatchModRule(cleanText, rules, out matchedRule, out val);

                    double sliderMax = Math.Max(Math.Ceiling(val * 1.45), Math.Max(matchedRule.maxCap, 10));
                    double sliderMin = val > 0 ? Math.Max(0, Math.Floor(val * 0.4)) : 0;

                    ParsedMod pm = new ParsedMod();
                    pm.Uid = "m_" + item.Mods.Count;
                    pm.Text = cleanText;
                    pm.IsImplicit = isImplicit;
                    pm.IsFractured = isFractured;
                    pm.IsDesecrated = isDesecrated;
                    pm.IsRuneMod = isRuneMod;
                    pm.RollMin = rollMin;
                    pm.RollMax = rollMax;
                    pm.RuleId = matchedRule.id;
                    pm.RuleLabel = matchedRule.label;
                    pm.Category = matchedRule.category;
                    pm.AffixType = isImplicit
                        ? "implicit"
                        : (!string.IsNullOrEmpty(pendingAffixType) ? pendingAffixType : (string.IsNullOrEmpty(matchedRule.affixType) ? "suffix" : matchedRule.affixType));
                    pm.TierLabel = !string.IsNullOrEmpty(pendingTier) ? pendingTier : ComputeTierLabel(val, matchedRule.tiers);
                    pm.TradeStatId = matchedRule.tradeStatId;
                    pm.RefValue = matchedRule.refValue > 0 ? matchedRule.refValue : 50;
                    pm.BaseWeight = matchedRule.baseWeight > 0 ? matchedRule.baseWeight : 4;
                    pm.Curve = matchedRule.curve > 0 ? matchedRule.curve : 1.2;
                    pm.OriginalValue = val;
                    pm.MinValue = val;
                    pm.SliderMin = sliderMin;
                    pm.SliderMax = sliderMax;
                    pm.HasNumericValue = val > 0;
                    // On Unique items, leave roll mods unchecked by default so baseline Unique price (e.g. 1 Ex) shows first;
                    // user can check specific rolls to inspect max-roll premiums!
                    pm.Enabled = (item.Rarity == "Unique") ? false : (!isImplicit && matchedRule.autoSelect);

                    if (item.IsWaystone)
                    {
                        EvaluateWaystoneDanger(pm, wsRules, enabledWaystoneRuleIds);
                        if (pm.DangerLevel == "fatal") item.FatalDangerCount++;
                        else if (pm.DangerLevel == "warn") item.WarnDangerCount++;
                    }

                    item.Mods.Add(pm);
                }
            }

            if (hasPhys && item.Aps > 0)
            {
                item.PhysDps = (int)Math.Round(((physMin + physMax) / 2.0) * item.Aps);
                item.Dps = (int)Math.Round((((physMin + physMax) / 2.0) + eleAvg) * item.Aps);
            }

            // Compute Prefix / Suffix slots & crafting advice for equipment
            if (!item.IsWaystone && (item.Rarity == "Rare" || item.Rarity == "Magic"))
            {
                int pref = 0, suff = 0;
                foreach (ParsedMod m in item.Mods)
                {
                    if (m.IsImplicit) continue;
                    if (m.AffixType == "prefix") pref++;
                    else suff++;
                }
                int maxPerSide = (item.Rarity == "Magic") ? 1 : 3;
                if (suff > maxPerSide) { pref += (suff - maxPerSide); suff = maxPerSide; }
                if (pref > maxPerSide) { suff += (pref - maxPerSide); pref = maxPerSide; }
                item.PrefixCount = Math.Min(maxPerSide, pref);
                item.SuffixCount = Math.Min(maxPerSide, suff);

                int openPref = Math.Max(0, maxPerSide - item.PrefixCount);
                int openSuff = Math.Max(0, maxPerSide - item.SuffixCount);

                if (item.Corrupted)
                {
                    item.CraftingHint = "타락 아이템 — 추가 제작/오브 사용 불가";
                }
                else if (openPref > 0 || openSuff > 0)
                {
                    item.CraftingHint = string.Format("빈 슬롯: 접두 {0} / 접미 {1} — 엑잘티드 오브 제작 가능!", openPref, openSuff);
                }
                else
                {
                    item.CraftingHint = "6옵션 가득 참 — 카오스/소멸 오브 도박만 가능";
                }
            }
            else if (item.Rarity == "Unique")
            {
                item.CraftingHint = item.Corrupted
                    ? "타락 고유 아이템 (바알 인챈트/수정 불가)"
                    : "고유 아이템 — 신성한 오브(Divine)로 수치 재굴림 가능";
            }

            int enabledCount = 0;
            foreach (ParsedMod m in item.Mods)
            {
                if (m.Enabled) enabledCount++;
            }
            // For non-Unique items with build-specific mods outside mod_weights.json (like Jewels), auto-enable up to 3 explicit mods!
            if (!item.IsWaystone && item.Rarity != "Unique" && enabledCount < 2)
            {
                foreach (ParsedMod m in item.Mods)
                {
                    if (enabledCount >= 3) break;
                    if (!m.Enabled && !m.IsImplicit && m.HasNumericValue)
                    {
                        m.Enabled = true;
                        enabledCount++;
                    }
                }
            }
            if (item.Rarity != "Unique" && enabledCount == 0 && item.Mods.Count > 0)
                item.Mods[0].Enabled = true;

            return item;
        }

        private static string ComputeTierLabel(double val, List<double> tiers)
        {
            if (val <= 0 || tiers == null || tiers.Count == 0) return "";
            for (int i = 0; i < tiers.Count; i++)
            {
                if (val >= tiers[i]) return "T" + (i + 1);
            }
            return "T" + (tiers.Count + 1);
        }

        private static void EvaluateWaystoneDanger(ParsedMod mod, List<WaystoneRule> rules, HashSet<string> enabledIds)
        {
            if (rules == null) return;
            foreach (WaystoneRule r in rules)
            {
                if (enabledIds != null && !enabledIds.Contains(r.id)) continue;
                if (r.patterns == null) continue;
                foreach (string pat in r.patterns)
                {
                    try
                    {
                        if (Regex.IsMatch(mod.Text, pat, RegexOptions.IgnoreCase))
                        {
                            mod.DangerLevel = r.severity;
                            mod.DangerReason = r.name + " — " + r.reason;
                            return;
                        }
                    }
                    catch { }
                }
            }
        }

        private static List<double> ExtractNumbers(string text)
        {
            List<double> list = new List<double>();
            MatchCollection mc = NumRx.Matches(text);
            foreach (Match m in mc)
            {
                double v;
                if (double.TryParse(m.Value, NumberStyles.Any, CultureInfo.InvariantCulture, out v))
                    list.Add(v);
            }
            return list;
        }

        private static void MatchModRule(string modText, List<ModRule> rules, out ModRule matchedRule, out double value)
        {
            List<double> nums = ExtractNumbers(modText);
            foreach (ModRule r in rules)
            {
                if (r.id == "generic_low" || r.patterns == null) continue;
                foreach (string pat in r.patterns)
                {
                    try
                    {
                        if (Regex.IsMatch(modText, pat, RegexOptions.IgnoreCase))
                        {
                            matchedRule = r;
                            if (r.id == "flat_dmg" && nums.Count >= 2)
                                value = Math.Round(((nums[0] + nums[1]) / 2.0) * 10.0) / 10.0;
                            else
                                value = nums.Count > 0 ? nums[0] : 1.0;
                            return;
                        }
                    }
                    catch { }
                }
            }

            ModRule fallback = null;
            foreach (ModRule r in rules)
            {
                if (r.id == "generic_low") { fallback = r; break; }
            }
            if (fallback == null)
            {
                fallback = new ModRule
                {
                    id = "generic_low",
                    label = "기타 옵션",
                    category = "low",
                    affixType = "suffix",
                    autoSelect = false,
                    refValue = 50,
                    maxCap = 200,
                    baseWeight = 4,
                    curve = 1.15
                };
            }
            matchedRule = fallback;
            value = nums.Count > 0 ? nums[0] : 0;
        }
    }
}

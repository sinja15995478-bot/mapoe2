using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ExilePulse
{
    public static class PriceEngine
    {
        private static readonly object _cacheLock = new object();

        // Separate live caches per language (KR: poe.kakaogames.com, EN: www.pathofexile.com)
        private static Dictionary<string, string> _explicitStatMapKr;
        private static Dictionary<string, string> _implicitStatMapKr;
        private static Dictionary<string, string> _explicitStatMapEn;
        private static Dictionary<string, string> _implicitStatMapEn;
        private static bool _statsLoadedKr;
        private static bool _statsLoadedEn;

        private static HashSet<string> _validTypesKr;
        private static HashSet<string> _validUniquesKr;
        private static HashSet<string> _validTypesEn;
        private static HashSet<string> _validUniquesEn;
        private static bool _itemsLoadedKr;
        private static bool _itemsLoadedEn;

        private static List<KeyValuePair<string, string>> _liveLeagues;
        private static bool _leaguesAttempted;
        private static readonly Dictionary<string, KeyValuePair<DateTime, Dictionary<string, object>>> _searchCache =
            new Dictionary<string, KeyValuePair<DateTime, Dictionary<string, object>>>();

        private static readonly Regex NumRangeRx = new Regex(@"[+-]?[0-9]+(?:\.[0-9]+)?\s*(?:~|-|to)\s*[+-]?[0-9]+(?:\.[0-9]+)?", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex NumSingleRx = new Regex(@"[+-]?[0-9]+(?:\.[0-9]+)?", RegexOptions.Compiled);
        private static readonly Regex MultiSpaceRx = new Regex(@"\s+", RegexOptions.Compiled);

        // Live-verified PoE2 official explicit stat IDs (validated against poe.kakaogames.com/api/trade2/data/stats)
        private static readonly Dictionary<string, string> KnownRuleStatIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "max_life", "explicit.stat_3299347043" },
            { "max_mana", "explicit.stat_1050105434" },
            { "max_es", "explicit.stat_3489782002" },
            { "move_speed", "explicit.stat_2250533757" },
            { "all_res", "explicit.stat_2901986750" },
            { "chaos_res", "explicit.stat_2923486259" },
            { "fire_res", "explicit.stat_3372524247" },
            { "cold_res", "explicit.stat_4220027924" },
            { "lightning_res", "explicit.stat_1671376347" },
            { "rarity", "explicit.stat_3917489142" },
            { "spirit", "explicit.stat_3981240776" },
            { "phys_pct", "explicit.stat_1509134228" },
            { "spell_dmg", "explicit.stat_2974417149" },
            { "cast_speed", "explicit.stat_2891184298" },
            { "attack_speed", "explicit.stat_681332047" },
            { "crit_chance", "explicit.stat_587431675" },
            { "crit_multi", "explicit.stat_3556824919" },
            { "all_attr", "explicit.stat_1379411836" }
        };

        public static bool ContainsKorean(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c >= '\uAC00' && c <= '\uD7A3') return true;
            }
            return false;
        }

        public static bool IsKoreanItem(ParsedItem item)
        {
            if (item == null) return true;
            if (ContainsKorean(item.RawText) || ContainsKorean(item.Name) || ContainsKorean(item.BaseType) || ContainsKorean(item.ItemClass))
                return true;
            return false;
        }

        public static string GetTradeOrigin(bool isKorean)
        {
            return isKorean ? "https://poe.kakaogames.com" : "https://www.pathofexile.com";
        }

        public static void FormatCurrency(double exaltedVal, double divRate, out string primary, out string secondary)
        {
            double rate = divRate > 0 ? divRate : 145.0;
            if (exaltedVal >= rate * 0.85)
            {
                double divs = exaltedVal / rate;
                string divStr = divs >= 10 ? divs.ToString("0.0", CultureInfo.InvariantCulture) : divs.ToString("0.00", CultureInfo.InvariantCulture);
                primary = divStr + " Div";
                secondary = string.Format("≈ {0:N0} Ex", Math.Round(exaltedVal));
            }
            else
            {
                string exStr = exaltedVal >= 10
                    ? Math.Round(exaltedVal).ToString("0", CultureInfo.InvariantCulture)
                    : exaltedVal.ToString("0.0", CultureInfo.InvariantCulture);
                primary = exStr + " Ex";
                secondary = string.Format("≈ {0:0.00} Div", exaltedVal / rate);
            }
        }

        public static double ConvertCurrencyToExalted(double amount, string currencyId, CurrenciesData currencies)
        {
            if (amount <= 0) return 0;
            double divRate = (currencies != null && currencies.divineToExalted > 0) ? currencies.divineToExalted : 200.0;
            string c = (currencyId ?? "").Trim().ToLowerInvariant();
            if (c == "exalted" || c == "ex" || c == "exa") return amount;
            if (c == "divine" || c == "div") return amount * divRate;

            if (currencies != null && currencies.rates != null)
            {
                foreach (CurrencyRate r in currencies.rates)
                {
                    if (string.Equals(r.id, c, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(r.shortName, c, StringComparison.OrdinalIgnoreCase))
                    {
                        if (r.exaltedValue > 0) return amount * r.exaltedValue;
                    }
                }
            }

            // Practical PoE2 currency fallbacks
            if (c == "chaos") return amount * 3.0;
            if (c == "annul") return amount * 12.0;
            if (c == "chance") return amount * 6.0;
            if (c == "vaal") return amount * 1.5;
            if (c == "alch" || c == "alchemy") return amount * 0.6;
            if (c == "regal") return amount * 0.4;
            if (c == "aug" || c == "augmentation") return amount * 0.05;
            if (c == "transmute" || c == "transmutation") return amount * 0.03;
            if (c == "mirror") return amount * divRate * 400.0;
            return amount;
        }

        public static string FormatShortCurrencyName(string currencyId)
        {
            string c = (currencyId ?? "").Trim().ToLowerInvariant();
            if (c == "divine") return "Div";
            if (c == "exalted") return "Ex";
            if (c == "chaos") return "Chaos";
            if (c == "annul") return "Annul";
            if (c == "regal") return "Regal";
            if (c == "alch") return "Alch";
            if (c == "vaal") return "Vaal";
            if (c == "chance") return "Chance";
            if (c == "aug") return "Aug";
            if (c == "transmute") return "Trans";
            if (c == "mirror") return "Mirror";
            return currencyId ?? "";
        }

        public static double CalcModContribution(ParsedMod mod)
        {
            if (!mod.Enabled) return 0;
            double refVal = Math.Max(1.0, mod.RefValue);
            double ratio = Math.Max(0.15, mod.MinValue / refVal);
            double raw = (mod.BaseWeight > 0 ? mod.BaseWeight : 4.0) * Math.Pow(ratio, mod.Curve > 0 ? mod.Curve : 1.45);
            return Math.Max(1.0, raw);
        }

        public static bool TryLookupCatalogUnitEx(ParsedItem item, DataRepository repo, out double unitEx)
        {
            unitEx = 0;
            if (item == null || repo == null || repo.CatalogPrices == null || repo.CatalogPrices.Count == 0) return false;
            if (item.Rarity == "Rare" || item.Rarity == "Magic") return false;
            if (item.Rarity == "Unique" && item.Mods != null && item.Mods.Count > 0) return false;

            string n = (item.Name ?? "").Trim();
            string b = CleanItemBaseName(item.BaseType);
            if (!string.IsNullOrEmpty(n) && repo.CatalogPrices.TryGetValue(n, out unitEx) && unitEx > 0) return true;
            if (!string.IsNullOrEmpty(b) && repo.CatalogPrices.TryGetValue(b, out unitEx) && unitEx > 0) return true;
            return false;
        }

        public static PriceEvaluation Evaluate(ParsedItem item, CurrenciesData currencies)
        {
            PriceEvaluation res = new PriceEvaluation();
            if (item == null) return res;

            double divRate = (currencies != null && currencies.divineToExalted > 0) ? currencies.divineToExalted : 145.0;
            List<ParsedMod> activeMods = new List<ParsedMod>();
            foreach (ParsedMod m in item.Mods)
            {
                if (m.Enabled) activeMods.Add(m);
            }

            UniqueBaseline uniqueInfo = null;
            if (item.Rarity == "Unique" && currencies != null && currencies.uniqueBaselines != null)
            {
                if (!string.IsNullOrEmpty(item.Name) && currencies.uniqueBaselines.ContainsKey(item.Name))
                    uniqueInfo = currencies.uniqueBaselines[item.Name];
                else if (!string.IsNullOrEmpty(item.BaseType) && currencies.uniqueBaselines.ContainsKey(item.BaseType))
                    uniqueInfo = currencies.uniqueBaselines[item.BaseType];
            }

            double estimatedEx = 2.0;
            if (uniqueInfo != null)
            {
                ParsedMod primary = null;
                foreach (ParsedMod m in activeMods) { if (m.HasNumericValue) { primary = m; break; } }
                if (primary == null)
                {
                    foreach (ParsedMod m in item.Mods) { if (m.HasNumericValue) { primary = m; break; } }
                }

                if (primary != null)
                {
                    double val = primary.MinValue > 0 ? primary.MinValue : uniqueInfo.minKey;
                    double denom = Math.Max(1.0, uniqueInfo.maxKey - uniqueInfo.minKey * 0.75);
                    double norm = Math.Max(0.05, Math.Min(1.35, (val - uniqueInfo.minKey * 0.75) / denom));
                    double exp = uniqueInfo.exponent > 0 ? uniqueInfo.exponent : 2.5;
                    estimatedEx = uniqueInfo.baseEx * (0.28 + 1.45 * Math.Pow(norm, exp));
                    res.ModContributions[primary.Uid] = Math.Round(estimatedEx);
                }
                else
                {
                    estimatedEx = uniqueInfo.baseEx * 0.45;
                }
                if (item.Corrupted) estimatedEx *= 0.88;
            }
            else
            {
                double sum = 0;
                int highTierCount = 0;
                foreach (ParsedMod m in item.Mods)
                {
                    double c = CalcModContribution(m);
                    res.ModContributions[m.Uid] = Math.Round(c);
                    if (m.Enabled)
                    {
                        sum += c;
                        if (c >= 22.0) highTierCount++;
                    }
                }

                double synergy = 1.0 + Math.Max(0, activeMods.Count - 1) * 0.22 + Math.Max(0, highTierCount - 1) * 0.34;
                double dpsBonus = item.Dps >= 250 ? Math.Pow((item.Dps - 200.0) / 90.0, 2.0) * 18.0 : 0.0;
                double ilvlFactor = item.ItemLevel >= 82 ? 1.18 : (item.ItemLevel >= 78 ? 1.06 : 0.92);
                double corruptFactor = item.Corrupted ? 0.85 : 1.0;

                estimatedEx = Math.Max(1.0, (sum * synergy + dpsBonus) * ilvlFactor * corruptFactor);
            }

            res.EstimatedEx = estimatedEx;
            res.LowEx = Math.Max(1.0, estimatedEx * 0.78);
            res.HighEx = Math.Max(res.LowEx + 1.0, estimatedEx * 1.28);
            res.Confidence = activeMods.Count == 0 ? 35 : Math.Min(82, 52 + activeMods.Count * 6);

            string pMain, pSub, pLow, pLowSub, pHigh, pHighSub;
            FormatCurrency(res.EstimatedEx, divRate, out pMain, out pSub);
            FormatCurrency(res.LowEx, divRate, out pLow, out pLowSub);
            FormatCurrency(res.HighEx, divRate, out pHigh, out pHighSub);

            res.PrimaryText = pMain;
            res.SecondaryText = pSub;
            res.RangeText = string.Format("로컬 참고 범위: {0} ~ {1}", pLow, pHigh);
            return res;
        }

        public static string EncodeTradeQueryId(object queryObj)
        {
            if (queryObj == null) return null;
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                string json = js.Serialize(queryObj);
                byte[] raw = Encoding.UTF8.GetBytes(json);
                using (MemoryStream ms = new MemoryStream())
                {
                    using (GZipStream gz = new GZipStream(ms, CompressionMode.Compress, true))
                    {
                        gz.Write(raw, 0, raw.Length);
                    }
                    return Convert.ToBase64String(ms.ToArray())
                        .Replace('+', '-')
                        .Replace('/', '_')
                        .TrimEnd('=');
                }
            }
            catch
            {
                return null;
            }
        }

        public static string BuildDirectTradeUrl(ParsedItem item, string league, bool exactBase, bool instantBuyoutOnly, bool allowLiveStatFetch)
        {
            TradeSearchOptions opts = new TradeSearchOptions
            {
                ExactBase = exactBase,
                InstantBuyoutOnly = instantBuyoutOnly
            };
            return BuildDirectTradeUrl(item, league, opts, allowLiveStatFetch, false);
        }

        public static string BuildDirectTradeUrl(ParsedItem item, string league, TradeSearchOptions opts, bool allowLiveStatFetch, bool forceEnglish)
        {
            bool isKr = !forceEnglish && IsKoreanItem(item);
            string origin = GetTradeOrigin(isKr);
            string resolvedLeague = allowLiveStatFetch ? ResolveValidLeague(league, isKr) : (string.IsNullOrEmpty(league) ? "Standard" : league);
            string lg = Uri.EscapeDataString(resolvedLeague);
            if (item != null && !item.IsWaystone)
            {
                Dictionary<string, object> payload = BuildTradeSearchPayload(item, allowLiveStatFetch, opts);
                if (payload != null && payload.ContainsKey("query"))
                {
                    // For English trade URL when item was Korean, strip Korean name/type so stat/category filters still open cleanly
                    if (forceEnglish && IsKoreanItem(item))
                    {
                        Dictionary<string, object> q = payload["query"] as Dictionary<string, object>;
                        if (q != null)
                        {
                            if (q.ContainsKey("name") && ContainsKorean(Convert.ToString(q["name"]))) q.Remove("name");
                            if (q.ContainsKey("type") && ContainsKorean(Convert.ToString(q["type"]))) q.Remove("type");
                        }
                    }
                    string qid = EncodeTradeQueryId(payload["query"]);
                    if (!string.IsNullOrEmpty(qid))
                    {
                        return origin + "/trade2/search/poe2/" + lg + "/" + Uri.EscapeDataString(qid);
                    }
                }
            }
            return origin + "/trade2/search/poe2/" + lg;
        }

        public static string BuildOfficialTradeUrl(ParsedItem item, string league)
        {
            return BuildDirectTradeUrl(item, league, false, true, false);
        }

        public static string BuildOfficialTradeUrl(ParsedItem item, string league, string queryId)
        {
            bool isKr = IsKoreanItem(item);
            string origin = GetTradeOrigin(isKr);
            string lg = Uri.EscapeDataString(string.IsNullOrEmpty(league) ? "Standard" : league);
            if (!string.IsNullOrEmpty(queryId))
            {
                return origin + "/trade2/search/poe2/" + lg + "/" + Uri.EscapeDataString(queryId);
            }
            return BuildDirectTradeUrl(item, league, false, true, false);
        }

        private static readonly Regex RollRangeStripRx = new Regex(@"\(\s*-?[0-9]+(?:\.[0-9]+)?\s*[-–~]\s*-?[0-9]+(?:\.[0-9]+)?\s*\)", RegexOptions.Compiled);

        private static string NormalizeStatTemplate(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string s = RollRangeStripRx.Replace(text, "").Trim();
            s = NumRangeRx.Replace(s, "#~#");
            s = NumSingleRx.Replace(s, "#");
            s = s.Replace("+#", "#");
            s = s.Replace("+ #", "#");
            s = s.Replace("—", "-");
            s = MultiSpaceRx.Replace(s, " ").Trim().ToLowerInvariant();
            return s;
        }

        private static string CleanItemBaseName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Trim();
            string[] prefixes = new string[] { "상급 ", "Superior ", "타락한 ", "Corrupted " };
            foreach (string p in prefixes)
            {
                if (s.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                    s = s.Substring(p.Length).Trim();
            }
            return s;
        }

        public static string ResolveCategoryOption(ParsedItem item)
        {
            if (item == null) return null;
            string cls = (item.ItemClass ?? "").Trim().ToLowerInvariant();
            string clsNoSpace = cls.Replace(" ", "").Replace("-", "");
            string btype = (item.BaseType ?? "").Trim().ToLowerInvariant();
            string btypeNoSpace = btype.Replace(" ", "").Replace("-", "");

            // Accessories
            if (clsNoSpace.Contains("반지") || clsNoSpace.Contains("ring")) return "accessory.ring";
            if (clsNoSpace.Contains("목걸이") || clsNoSpace.Contains("amulet")) return "accessory.amulet";
            if (clsNoSpace.Contains("허리띠") || clsNoSpace.Contains("belt")) return "accessory.belt";

            // Armour & Off-hand
            if (clsNoSpace.Contains("투구") || clsNoSpace.Contains("helmet")) return "armour.helmet";
            if (clsNoSpace.Contains("갑옷") || clsNoSpace.Contains("bodyarmour")) return "armour.chest";
            if (clsNoSpace.Contains("장갑") || clsNoSpace.Contains("glove")) return "armour.gloves";
            if (clsNoSpace.Contains("장화") || clsNoSpace.Contains("boot")) return "armour.boots";
            if (clsNoSpace.Contains("화살통") || clsNoSpace.Contains("quiver")) return "armour.quiver";
            if (clsNoSpace.Contains("집중구") || clsNoSpace.Contains("foci") || clsNoSpace.Contains("focus")) return "armour.focus";
            if (clsNoSpace.Contains("버클러") || clsNoSpace.Contains("buckler")) return "armour.buckler";
            if (clsNoSpace.Contains("방패") || clsNoSpace.Contains("shield") || clsNoSpace.Contains("targe")) return "armour.shield";

            // Weapons (whitespace-normalized so "양손 검" == "양손검", "one-hand sword" == "onehandsword")
            if (clsNoSpace.Contains("석궁") || clsNoSpace.Contains("crossbow")) return "weapon.crossbow";
            if (clsNoSpace.Contains("활") || clsNoSpace.Contains("bow")) return "weapon.bow";
            if (clsNoSpace.Contains("육척봉") || clsNoSpace.Contains("quarterst")) return "weapon.warstaff";
            if (clsNoSpace.Contains("마법봉") || clsNoSpace.Contains("wand")) return "weapon.wand";
            if (clsNoSpace.Contains("셉터") || clsNoSpace.Contains("sceptre")) return "weapon.sceptre";
            if (clsNoSpace.Contains("지팡이") || clsNoSpace.Contains("staves") || clsNoSpace.Contains("staff")) return "weapon.staff";
            if (clsNoSpace.Contains("한손철퇴") || clsNoSpace.Contains("onehandmace")) return "weapon.onemace";
            if (clsNoSpace.Contains("양손철퇴") || clsNoSpace.Contains("twohandmace")) return "weapon.twomace";
            if (clsNoSpace.Contains("한손검") || clsNoSpace.Contains("onehandsword")) return "weapon.onesword";
            if (clsNoSpace.Contains("양손검") || clsNoSpace.Contains("twohandsword")) return "weapon.twosword";
            if (clsNoSpace.Contains("한손도끼") || clsNoSpace.Contains("onehandaxe")) return "weapon.oneaxe";
            if (clsNoSpace.Contains("양손도끼") || clsNoSpace.Contains("twohandaxe")) return "weapon.twoaxe";
            if (clsNoSpace == "창" || clsNoSpace.Contains("spear")) return "weapon.spear";
            if (clsNoSpace.Contains("도리깨") || clsNoSpace.Contains("flail")) return "weapon.flail";
            if (clsNoSpace.Contains("단검") || clsNoSpace.Contains("dagger")) return "weapon.dagger";
            if (clsNoSpace.Contains("클로") || clsNoSpace.Contains("claw")) return "weapon.claw";
            if (clsNoSpace.Contains("부적") || clsNoSpace.Contains("talisman")) return "weapon.talisman";
            if (clsNoSpace.Contains("낚싯대") || clsNoSpace.Contains("fishingrod")) return "weapon.rod";
            if (clsNoSpace == "덫" || clsNoSpace.Contains("trap")) return "weapon.trap";

            // Jewels, Flasks, Charms, Gems, Endgame, Relics
            if (clsNoSpace.Contains("주얼") || clsNoSpace.Contains("jewel")) return "jewel";
            if (clsNoSpace.Contains("호신부") || clsNoSpace.Contains("charm")) return "flask.charm";
            if (clsNoSpace.Contains("생명력플라스크") || clsNoSpace.Contains("lifeflask")) return "flask.life";
            if (clsNoSpace.Contains("마나플라스크") || clsNoSpace.Contains("manaflask")) return "flask.mana";
            if (clsNoSpace.Contains("스킬젬") || clsNoSpace.Contains("skillgem")) return "gem.activegem";
            if (clsNoSpace.Contains("보조젬") || clsNoSpace.Contains("supportgem")) return "gem.supportgem";
            if (clsNoSpace.Contains("메타젬") || clsNoSpace.Contains("metagem")) return "gem.metagem";
            if (clsNoSpace.Contains("경로석") || clsNoSpace.Contains("waystone")) return "map.waystone";
            if (clsNoSpace.Contains("서판") || clsNoSpace.Contains("tablet")) return "map.tablet";
            if (clsNoSpace.Contains("일지") || clsNoSpace.Contains("logbook")) return "map.logbook";
            if (clsNoSpace.Contains("균열석") || clsNoSpace.Contains("breachstone")) return "map.breachstone";
            if (clsNoSpace.Contains("바리야") || clsNoSpace.Contains("barya")) return "map.barya";
            if (clsNoSpace.Contains("지도조각") || clsNoSpace.Contains("fragment")) return "map.fragment";
            if (clsNoSpace.Contains("유물") || clsNoSpace.Contains("relic")) return "sanctum.relic";
            if (clsNoSpace.Contains("징조") || clsNoSpace.Contains("omen")) return "currency.omen";
            if (clsNoSpace.Contains("영혼핵") || clsNoSpace.Contains("soulcore")) return "currency.soulcore";
            if (clsNoSpace.Contains("룬") || clsNoSpace.Contains("rune")) return "currency.rune";
            if (clsNoSpace.Contains("우상") || clsNoSpace.Contains("idol")) return "currency.idol";

            // Fallback inference from base type when ItemClass header was missing
            if (btypeNoSpace.Contains("반지") || btypeNoSpace.Contains("ring")) return "accessory.ring";
            if (btypeNoSpace.Contains("목걸이") || btypeNoSpace.Contains("amulet")) return "accessory.amulet";
            if (btypeNoSpace.Contains("허리띠") || btypeNoSpace.Contains("belt")) return "accessory.belt";
            if (btypeNoSpace.Contains("장화") || btypeNoSpace.Contains("신발") || btypeNoSpace.Contains("각반") || btypeNoSpace.Contains("boots") || btypeNoSpace.Contains("greaves") || btypeNoSpace.Contains("shoes")) return "armour.boots";
            if (btypeNoSpace.Contains("장갑") || btypeNoSpace.Contains("건틀릿") || btypeNoSpace.Contains("gloves") || btypeNoSpace.Contains("gauntlets")) return "armour.gloves";
            if (btypeNoSpace.Contains("대검") || btypeNoSpace.Contains("장검") || btypeNoSpace.Contains("클레이모어") || btypeNoSpace.Contains("greatsword") || btypeNoSpace.Contains("longsword")) return "weapon.twosword";
            if (btypeNoSpace.Contains("석궁") || btypeNoSpace.Contains("crossbow")) return "weapon.crossbow";
            if (btypeNoSpace.Contains("활") || btypeNoSpace.Contains("bow")) return "weapon.bow";
            return null;
        }

        public static string GetCategoryDisplayLabel(string categoryOpt)
        {
            if (string.IsNullOrEmpty(categoryOpt)) return "모든 베이스";
            switch (categoryOpt)
            {
                case "weapon.twosword": return "양손검";
                case "weapon.onesword": return "한손검";
                case "weapon.twoaxe": return "양손 도끼";
                case "weapon.oneaxe": return "한손 도끼";
                case "weapon.twomace": return "양손 철퇴";
                case "weapon.onemace": return "한손 철퇴";
                case "weapon.spear": return "창";
                case "weapon.flail": return "도리깨";
                case "weapon.warstaff": return "육척봉";
                case "weapon.bow": return "활";
                case "weapon.crossbow": return "석궁";
                case "weapon.wand": return "마법봉";
                case "weapon.sceptre": return "셉터";
                case "weapon.staff": return "지팡이";
                case "weapon.dagger": return "단검";
                case "weapon.claw": return "클로";
                case "weapon.talisman": return "부적";
                case "armour.helmet": return "투구";
                case "armour.chest": return "갑옷";
                case "armour.gloves": return "장갑";
                case "armour.boots": return "장화";
                case "armour.quiver": return "화살통";
                case "armour.shield": return "방패";
                case "armour.buckler": return "버클러";
                case "armour.focus": return "집중구";
                case "accessory.ring": return "반지";
                case "accessory.amulet": return "목걸이";
                case "accessory.belt": return "허리띠";
                case "jewel": return "주얼";
                case "flask.charm": return "호신부";
                case "flask.life": return "생명력 플라스크";
                case "flask.mana": return "마나 플라스크";
                case "map.tablet": return "서판";
                case "sanctum.relic": return "유물";
                default: return categoryOpt;
            }
        }

        private static string HttpGetText(string url, int timeoutMs)
        {
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.UserAgent = AppInfo.UserAgent;
            req.Accept = "application/json";
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.Timeout = timeoutMs;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        public static void PrewarmTradeCatalogsAsync()
        {
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    GetAvailableLeagues(true, true);
                    EnsureItemsCatalogLoaded(true, true);
                    EnsureStatsLoaded(true, true);
                }
                catch { }
            });
        }

        public static List<KeyValuePair<string, string>> GetAvailableLeagues(bool isKorean)
        {
            return GetAvailableLeagues(isKorean, false);
        }

        public static List<KeyValuePair<string, string>> GetAvailableLeagues(bool isKorean, bool allowNetwork)
        {
            List<KeyValuePair<string, string>> cached;
            bool needFetch;
            lock (_cacheLock)
            {
                cached = _liveLeagues;
                needFetch = !_leaguesAttempted;
                if (needFetch) _leaguesAttempted = true;
            }

            if (needFetch)
            {
                if (allowNetwork)
                {
                    cached = FetchLiveLeaguesSync(isKorean);
                }
                else
                {
                    System.Threading.ThreadPool.QueueUserWorkItem(delegate { FetchLiveLeaguesSync(isKorean); });
                }
            }

            if (cached != null && cached.Count > 0)
            {
                return new List<KeyValuePair<string, string>>(cached);
            }

            return new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("Conquerors of Wraeclast", "레이클라스트의 정복자들"),
                new KeyValuePair<string, string>("HC Conquerors of Wraeclast", "HC 정복자들"),
                new KeyValuePair<string, string>("Standard", "스탠다드"),
                new KeyValuePair<string, string>("Hardcore", "하드코어")
            };
        }

        private static List<KeyValuePair<string, string>> FetchLiveLeaguesSync(bool isKorean)
        {
            try
            {
                string raw = HttpGetText(GetTradeOrigin(isKorean) + "/api/trade2/data/leagues", 5000);
                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(raw);
                IEnumerable seq = (root != null && root.ContainsKey("result")) ? root["result"] as IEnumerable : null;
                List<KeyValuePair<string, string>> found = new List<KeyValuePair<string, string>>();
                if (seq != null)
                {
                    foreach (object o in seq)
                    {
                        Dictionary<string, object> d = o as Dictionary<string, object>;
                        if (d != null && d.ContainsKey("id"))
                        {
                            string id = Convert.ToString(d["id"]);
                            string txt = (d.ContainsKey("text") && d["text"] != null) ? Convert.ToString(d["text"]) : id;
                            if (!string.IsNullOrEmpty(id)) found.Add(new KeyValuePair<string, string>(id, txt));
                        }
                    }
                }
                if (found.Count > 0)
                {
                    lock (_cacheLock) { _liveLeagues = found; }
                    return found;
                }
            }
            catch { }
            return null;
        }

        public static string GetLeagueDisplayLabel(string leagueId)
        {
            if (string.IsNullOrWhiteSpace(leagueId)) return "리그 미지정";
            List<KeyValuePair<string, string>> list = GetAvailableLeagues(true, false);
            foreach (KeyValuePair<string, string> kv in list)
            {
                if (string.Equals(kv.Key, leagueId, StringComparison.OrdinalIgnoreCase))
                    return kv.Value;
            }
            return leagueId;
        }

        public static string ResolveValidLeague(string preferredLeague, bool isKorean)
        {
            string fallback = string.IsNullOrWhiteSpace(preferredLeague) ? "Standard" : preferredLeague.Trim();
            List<KeyValuePair<string, string>> list = GetAvailableLeagues(isKorean, true);
            if (list != null && list.Count > 0)
            {
                foreach (KeyValuePair<string, string> kv in list)
                {
                    if (string.Equals(kv.Key, fallback, StringComparison.OrdinalIgnoreCase)) return kv.Key;
                }
                return list[0].Key;
            }
            return fallback;
        }

        private static void EnsureItemsCatalogLoaded(bool isKorean, bool allowNetwork)
        {
            lock (_cacheLock)
            {
                if (isKorean && _itemsLoadedKr) return;
                if (!isKorean && _itemsLoadedEn) return;
                if (!allowNetwork) return;
                if (isKorean) _itemsLoadedKr = true; else _itemsLoadedEn = true;
            }

            try
            {
                string raw = HttpGetText(GetTradeOrigin(isKorean) + "/api/trade2/data/items", 8000);
                JavaScriptSerializer js = new JavaScriptSerializer();
                js.MaxJsonLength = 24 * 1024 * 1024;
                Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(raw);
                IEnumerable groups = (root != null && root.ContainsKey("result")) ? root["result"] as IEnumerable : null;

                HashSet<string> types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                HashSet<string> uniques = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (groups != null)
                {
                    foreach (object gObj in groups)
                    {
                        Dictionary<string, object> grp = gObj as Dictionary<string, object>;
                        IEnumerable entries = (grp != null && grp.ContainsKey("entries")) ? grp["entries"] as IEnumerable : null;
                        if (entries == null) continue;
                        foreach (object eObj in entries)
                        {
                            Dictionary<string, object> entry = eObj as Dictionary<string, object>;
                            if (entry == null) continue;
                            if (entry.ContainsKey("type") && entry["type"] != null)
                            {
                                string t = Convert.ToString(entry["type"]);
                                if (!string.IsNullOrEmpty(t)) types.Add(t);
                            }
                            if (entry.ContainsKey("name") && entry["name"] != null)
                            {
                                string n = Convert.ToString(entry["name"]);
                                if (!string.IsNullOrEmpty(n)) uniques.Add(n);
                            }
                        }
                    }
                }

                lock (_cacheLock)
                {
                    if (isKorean) { _validTypesKr = types; _validUniquesKr = uniques; }
                    else { _validTypesEn = types; _validUniquesEn = uniques; }
                }
            }
            catch { }
        }

        public static Dictionary<string, string> GetTradeStatMap(bool allowNetwork)
        {
            return GetTradeStatMap(true, allowNetwork);
        }

        public static Dictionary<string, string> GetTradeStatMap(bool isKorean, bool allowNetwork)
        {
            EnsureStatsLoaded(isKorean, allowNetwork);
            lock (_cacheLock)
            {
                Dictionary<string, string> m = isKorean ? _explicitStatMapKr : _explicitStatMapEn;
                return m ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
        }

        private static void EnsureStatsLoaded(bool isKorean, bool allowNetwork)
        {
            lock (_cacheLock)
            {
                if (isKorean && _statsLoadedKr) return;
                if (!isKorean && _statsLoadedEn) return;
                if (!allowNetwork) return;
                if (isKorean) _statsLoadedKr = true; else _statsLoadedEn = true;
            }

            try
            {
                string raw = HttpGetText(GetTradeOrigin(isKorean) + "/api/trade2/data/stats", 9000);
                JavaScriptSerializer js = new JavaScriptSerializer();
                js.MaxJsonLength = 32 * 1024 * 1024;
                Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(raw);
                IEnumerable groups = (root != null && root.ContainsKey("result")) ? root["result"] as IEnumerable : null;

                Dictionary<string, string> expMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, string> impMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                if (groups != null)
                {
                    foreach (object gObj in groups)
                    {
                        Dictionary<string, object> grp = gObj as Dictionary<string, object>;
                        if (grp == null) continue;
                        string gId = grp.ContainsKey("id") ? Convert.ToString(grp["id"]) : "";
                        bool isImpGroup = string.Equals(gId, "implicit", StringComparison.OrdinalIgnoreCase) ||
                                          string.Equals(gId, "enchant", StringComparison.OrdinalIgnoreCase);
                        bool isExpGroup = string.Equals(gId, "explicit", StringComparison.OrdinalIgnoreCase) ||
                                          string.Equals(gId, "fractured", StringComparison.OrdinalIgnoreCase) ||
                                          string.Equals(gId, "desecrated", StringComparison.OrdinalIgnoreCase);
                        if (!isImpGroup && !isExpGroup) continue;

                        IEnumerable entries = grp.ContainsKey("entries") ? grp["entries"] as IEnumerable : null;
                        if (entries == null) continue;
                        foreach (object eObj in entries)
                        {
                            Dictionary<string, object> entry = eObj as Dictionary<string, object>;
                            if (entry == null || !entry.ContainsKey("id") || !entry.ContainsKey("text")) continue;
                            string id = Convert.ToString(entry["id"]);
                            string text = Convert.ToString(entry["text"]);
                            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(text)) continue;

                            // Skip local weapon-only tags for generic fallback unless matched directly
                            string norm = NormalizeStatTemplate(text);
                            if (string.IsNullOrEmpty(norm)) continue;

                            Dictionary<string, string> target = isImpGroup ? impMap : expMap;
                            if (!target.ContainsKey(norm))
                            {
                                target[norm] = id;
                            }
                        }
                    }
                }

                lock (_cacheLock)
                {
                    if (isKorean) { _explicitStatMapKr = expMap; _implicitStatMapKr = impMap; }
                    else { _explicitStatMapEn = expMap; _implicitStatMapEn = impMap; }
                }
            }
            catch { }
        }

        public static string ResolveTradeStatId(ParsedMod mod, bool isKorean, bool allowNetwork)
        {
            if (mod == null) return null;
            EnsureStatsLoaded(isKorean, allowNetwork);

            Dictionary<string, string> expMap, impMap;
            lock (_cacheLock)
            {
                expMap = isKorean ? _explicitStatMapKr : _explicitStatMapEn;
                impMap = isKorean ? _implicitStatMapKr : _implicitStatMapEn;
            }

            if (!string.IsNullOrEmpty(mod.Text))
            {
                string norm = NormalizeStatTemplate(mod.Text);
                string id;
                if (mod.IsImplicit)
                {
                    if (impMap != null && impMap.TryGetValue(norm, out id)) return id;
                }
                else
                {
                    if (expMap != null && expMap.TryGetValue(norm, out id)) return id;
                    // Try matching "(특정)" / "(local)" variant if weapon mod
                    if (expMap != null && expMap.TryGetValue(norm + "(특정)", out id)) return id;
                    if (expMap != null && expMap.TryGetValue(norm + " (local)", out id)) return id;
                }
            }

            if (!mod.IsImplicit && !string.IsNullOrEmpty(mod.RuleId) && KnownRuleStatIds.ContainsKey(mod.RuleId))
            {
                return KnownRuleStatIds[mod.RuleId];
            }

            // Smart Korean/English single-res fallback
            if (!mod.IsImplicit && !string.IsNullOrEmpty(mod.Text))
            {
                string t = mod.Text;
                if (t.IndexOf("화염 저항", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("Fire Resistance", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "explicit.stat_3372524247";
                if (t.IndexOf("냉기 저항", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("Cold Resistance", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "explicit.stat_4220027924";
                if (t.IndexOf("번개 저항", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("Lightning Resistance", StringComparison.OrdinalIgnoreCase) >= 0)
                    return "explicit.stat_1671376347";
            }

            return null;
        }

        public static Dictionary<string, object> BuildTradeSearchPayload(ParsedItem item, bool allowLiveStatFetch)
        {
            return BuildTradeSearchPayload(item, allowLiveStatFetch, new TradeSearchOptions());
        }

        public static Dictionary<string, object> BuildTradeSearchPayload(ParsedItem item, bool allowLiveStatFetch, bool exactBase, bool instantBuyoutOnly)
        {
            TradeSearchOptions opts = new TradeSearchOptions
            {
                ExactBase = exactBase,
                InstantBuyoutOnly = instantBuyoutOnly
            };
            return BuildTradeSearchPayload(item, allowLiveStatFetch, opts);
        }

        public static Dictionary<string, object> BuildTradeSearchPayload(ParsedItem item, bool allowLiveStatFetch, TradeSearchOptions opts)
        {
            if (opts == null) opts = new TradeSearchOptions();
            bool exactBase = opts.ExactBase;
            bool instantBuyoutOnly = opts.InstantBuyoutOnly;

            bool isKr = IsKoreanItem(item);
            if (allowLiveStatFetch)
            {
                EnsureItemsCatalogLoaded(isKr, true);
                EnsureStatsLoaded(isKr, true);
            }

            HashSet<string> validTypes, validUniques;
            lock (_cacheLock)
            {
                validTypes = isKr ? _validTypesKr : _validTypesEn;
                validUniques = isKr ? _validUniquesKr : _validUniquesEn;
            }

            List<object> statFilters = new List<object>();
            HashSet<string> seenStatIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            HashSet<string> eleResUids = new HashSet<string>();
            bool usePseudoEleRes = false;

            if (opts.UsePseudoManualControl)
            {
                if (opts.UsePseudoEleRes && opts.MinPseudoEleRes > 0)
                {
                    Dictionary<string, object> pf = new Dictionary<string, object>();
                    pf["id"] = "pseudo.pseudo_total_elemental_resistance";
                    pf["value"] = new Dictionary<string, object> { { "min", Math.Floor(opts.MinPseudoEleRes) } };
                    statFilters.Add(pf);
                    seenStatIds.Add("pseudo.pseudo_total_elemental_resistance");
                    usePseudoEleRes = true;
                }
                if (opts.UsePseudoLife && opts.MinPseudoLife > 0)
                {
                    Dictionary<string, object> pf = new Dictionary<string, object>();
                    pf["id"] = "pseudo.pseudo_total_life";
                    pf["value"] = new Dictionary<string, object> { { "min", Math.Floor(opts.MinPseudoLife) } };
                    statFilters.Add(pf);
                    seenStatIds.Add("pseudo.pseudo_total_life");
                }
            }
            else
            {
                // Group Fire / Cold / Lightning / All-Res into PoE2's official pseudo_total_elemental_resistance
                // when 2+ elemental resists are active on a rare/magic item (vastly better real market matches!)
                double totalEleRes = 0;
                int eleResCount = 0;
                if (item.Rarity != "Unique")
                {
                    foreach (ParsedMod m in item.Mods)
                    {
                        if (!m.Enabled || !m.HasNumericValue || m.MinValue <= 0) continue;
                        string t = m.Text ?? "";
                        if (m.RuleId == "all_res" || t.IndexOf("모든 원소 저항", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("all Elemental Resistances", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            totalEleRes += m.MinValue * 3.0;
                            eleResCount++;
                            eleResUids.Add(m.Uid);
                        }
                        else if (t.IndexOf("화염 저항", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("Fire Resistance", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 t.IndexOf("냉기 저항", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("Cold Resistance", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 t.IndexOf("번개 저항", StringComparison.OrdinalIgnoreCase) >= 0 || t.IndexOf("Lightning Resistance", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            totalEleRes += m.MinValue;
                            eleResCount++;
                            eleResUids.Add(m.Uid);
                        }
                    }
                }
                usePseudoEleRes = (eleResCount >= 2 && totalEleRes >= 20);
                if (usePseudoEleRes)
                {
                    Dictionary<string, object> pf = new Dictionary<string, object>();
                    pf["id"] = "pseudo.pseudo_total_elemental_resistance";
                    pf["value"] = new Dictionary<string, object> { { "min", Math.Floor(totalEleRes * 0.9) } };
                    statFilters.Add(pf);
                    seenStatIds.Add("pseudo.pseudo_total_elemental_resistance");
                }
            }

            bool isWeaponHighDps = (!opts.UsePseudoManualControl && item.Rarity != "Unique" && item.Dps >= 200);
            foreach (ParsedMod m in item.Mods)
            {
                if (!m.Enabled) continue;
                if (!opts.UsePseudoManualControl && usePseudoEleRes && eleResUids.Contains(m.Uid)) continue;
                if (isWeaponHighDps && (m.RuleId == "phys_pct" || m.RuleId == "flat_dmg" || m.RuleId == "attack_cast_speed" || m.RuleId == "attack_speed")) continue;

                string statId = ResolveTradeStatId(m, isKr, allowLiveStatFetch);
                if (string.IsNullOrEmpty(statId) || seenStatIds.Contains(statId)) continue;
                seenStatIds.Add(statId);

                Dictionary<string, object> f = new Dictionary<string, object>();
                f["id"] = statId;
                Dictionary<string, object> val = new Dictionary<string, object>();
                if (m.HasNumericValue && m.MinValue > 0)
                {
                    val["min"] = Math.Round(m.MinValue * 10.0) / 10.0;
                }
                if (m.HasNumericValue && m.MaxValue.HasValue && m.MaxValue.Value > 0)
                {
                    val["max"] = Math.Round(m.MaxValue.Value * 10.0) / 10.0;
                }
                if (val.Count > 0) f["value"] = val;
                statFilters.Add(f);
            }

            Dictionary<string, object> statGroup = new Dictionary<string, object>();
            statGroup["type"] = "and";
            statGroup["filters"] = statFilters;

            Dictionary<string, object> query = new Dictionary<string, object>();
            query["status"] = new Dictionary<string, object> { { "option", instantBuyoutOnly ? "securable" : "available" } };
            query["stats"] = new object[] { statGroup };

            Dictionary<string, object> typeFilters = new Dictionary<string, object>();
            string cleanBase = CleanItemBaseName(item.BaseType);
            string cleanName = (item.Name ?? "").Trim();
            string catOpt = ResolveCategoryOption(item);

            if (item.Rarity == "Unique")
            {
                bool nameValid = (validUniques == null || validUniques.Count == 0 || validUniques.Contains(cleanName));
                bool typeValid = (validTypes == null || validTypes.Count == 0 || validTypes.Contains(cleanBase));
                if (nameValid && !string.IsNullOrEmpty(cleanName))
                {
                    query["name"] = cleanName;
                }
                if (typeValid && !string.IsNullOrEmpty(cleanBase) && !string.Equals(cleanBase, cleanName, StringComparison.OrdinalIgnoreCase))
                {
                    query["type"] = cleanBase;
                }
                if (!string.Equals(opts.RarityOverride, "any", StringComparison.OrdinalIgnoreCase))
                {
                    typeFilters["rarity"] = new Dictionary<string, object> { { "option", "unique" } };
                }
            }
            else if (item.Rarity == "Currency" || item.Rarity == "Normal")
            {
                if (!string.IsNullOrEmpty(cleanBase) && (validTypes == null || validTypes.Count == 0 || validTypes.Contains(cleanBase)))
                {
                    query["type"] = cleanBase;
                }
            }
            else
            {
                // Rare / Magic equipment: prefer slot category unless exactBase is checked!
                string matchedBase = null;
                if (!string.IsNullOrEmpty(cleanBase))
                {
                    if (validTypes == null || validTypes.Count == 0 || validTypes.Contains(cleanBase))
                    {
                        matchedBase = cleanBase;
                    }
                    else if (item.Rarity == "Magic" && validTypes != null)
                    {
                        // Korean/English Magic items combine prefix+base+suffix on one line (e.g. "황제의 대검 - 거신") -> match longest valid base!
                        string best = null;
                        foreach (string vt in validTypes)
                        {
                            if (!string.IsNullOrEmpty(vt) && vt.Length >= 2 && cleanBase.IndexOf(vt, StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                if (best == null || vt.Length > best.Length) best = vt;
                            }
                        }
                        matchedBase = best;
                    }
                }

                if (exactBase && !string.IsNullOrEmpty(matchedBase))
                {
                    query["type"] = matchedBase;
                }
                else if (!string.IsNullOrEmpty(catOpt))
                {
                    typeFilters["category"] = new Dictionary<string, object> { { "option", catOpt } };
                }
                else if (!string.IsNullOrEmpty(matchedBase))
                {
                    query["type"] = matchedBase;
                }

                string rarityOpt = !string.IsNullOrEmpty(opts.RarityOverride) ? opts.RarityOverride : "nonunique";
                if (!string.Equals(rarityOpt, "any", StringComparison.OrdinalIgnoreCase))
                {
                    typeFilters["rarity"] = new Dictionary<string, object> { { "option", rarityOpt } };
                }
            }

            // Item Level & Quality filters
            if (opts.MinIlvl.HasValue || opts.MaxIlvl.HasValue)
            {
                Dictionary<string, object> ilvlDict = new Dictionary<string, object>();
                if (opts.MinIlvl.HasValue && opts.MinIlvl.Value > 0) ilvlDict["min"] = opts.MinIlvl.Value;
                if (opts.MaxIlvl.HasValue && opts.MaxIlvl.Value > 0) ilvlDict["max"] = opts.MaxIlvl.Value;
                if (ilvlDict.Count > 0) typeFilters["ilvl"] = ilvlDict;
            }
            else if (!opts.UsePseudoManualControl && item.Rarity != "Unique" && item.Rarity != "Currency" && item.ItemLevel >= 80 && statFilters.Count == 0)
            {
                typeFilters["ilvl"] = new Dictionary<string, object> { { "min", item.ItemLevel } };
            }

            if (opts.MinQuality.HasValue && opts.MinQuality.Value > 0)
            {
                typeFilters["quality"] = new Dictionary<string, object> { { "min", opts.MinQuality.Value } };
            }

            Dictionary<string, object> filters = new Dictionary<string, object>();
            if (typeFilters.Count > 0)
            {
                filters["type_filters"] = new Dictionary<string, object> { { "filters", typeFilters } };
            }

            // Equipment base stats filters (Armour / Evasion / ES / DPS / Rune Sockets)
            Dictionary<string, object> eqFilters = new Dictionary<string, object>();
            if (opts.MinArmour.HasValue && opts.MinArmour.Value > 0)
                eqFilters["ar"] = new Dictionary<string, object> { { "min", opts.MinArmour.Value } };
            if (opts.MinEvasion.HasValue && opts.MinEvasion.Value > 0)
                eqFilters["ev"] = new Dictionary<string, object> { { "min", opts.MinEvasion.Value } };
            if (opts.MinEnergyShield.HasValue && opts.MinEnergyShield.Value > 0)
                eqFilters["es"] = new Dictionary<string, object> { { "min", opts.MinEnergyShield.Value } };
            if (opts.MinDps.HasValue && opts.MinDps.Value > 0)
                eqFilters["dps"] = new Dictionary<string, object> { { "min", opts.MinDps.Value } };
            else if (!opts.UsePseudoManualControl && item.Rarity != "Unique" && item.Dps >= 200 && catOpt != null && catOpt.StartsWith("weapon."))
                eqFilters["dps"] = new Dictionary<string, object> { { "min", Math.Floor(item.Dps * 0.9) } };
            if (opts.MinRuneSockets.HasValue && opts.MinRuneSockets.Value > 0)
                eqFilters["rune_sockets"] = new Dictionary<string, object> { { "min", opts.MinRuneSockets.Value } };

            if (eqFilters.Count > 0)
            {
                filters["equipment_filters"] = new Dictionary<string, object> { { "filters", eqFilters } };
            }

            // State / Misc filters (Corrupted, Fractured, Desecrated, Mirrored)
            Dictionary<string, object> miscFilters = new Dictionary<string, object>();
            if (opts.Corrupted.HasValue)
                miscFilters["corrupted"] = new Dictionary<string, object> { { "option", opts.Corrupted.Value ? "true" : "false" } };
            if (opts.Fractured.HasValue)
                miscFilters["fractured_item"] = new Dictionary<string, object> { { "option", opts.Fractured.Value ? "true" : "false" } };
            if (opts.Desecrated.HasValue)
                miscFilters["desecrated"] = new Dictionary<string, object> { { "option", opts.Desecrated.Value ? "true" : "false" } };
            if (opts.Mirrored.HasValue)
                miscFilters["mirrored"] = new Dictionary<string, object> { { "option", opts.Mirrored.Value ? "true" : "false" } };
            if (miscFilters.Count > 0)
            {
                filters["misc_filters"] = new Dictionary<string, object> { { "filters", miscFilters } };
            }

            // Optional Currency Filter (omitted = PoE2 official default "Exalted Orb Equivalent" including Chaos/Exalted/Divine/Annul)
            if (!string.IsNullOrEmpty(opts.CurrencyFilter))
            {
                filters["trade_filters"] = new Dictionary<string, object>
                {
                    {
                        "filters",
                        new Dictionary<string, object>
                        {
                            { "price", new Dictionary<string, object> { { "option", opts.CurrencyFilter } } }
                        }
                    }
                };
            }

            if (filters.Count > 0)
            {
                query["filters"] = filters;
            }

            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["query"] = query;
            payload["sort"] = new Dictionary<string, object> { { "price", "asc" } };
            return payload;
        }

        public static Dictionary<string, object> QueryOfficialTradeApi(string league, object payloadObj)
        {
            return QueryOfficialTradeApi(league, payloadObj, null, true);
        }

        public static Dictionary<string, object> QueryOfficialTradeApi(string league, object payloadObj, CurrenciesData currencies, bool preferKorean)
        {
            Dictionary<string, object> result = new Dictionary<string, object>();
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                JavaScriptSerializer js = new JavaScriptSerializer();
                js.MaxJsonLength = 16 * 1024 * 1024;
                string jsonBody = js.Serialize(payloadObj);

                bool isKr = preferKorean || ContainsKorean(jsonBody);
                string origin = GetTradeOrigin(isKr);
                string resolvedLeague = ResolveValidLeague(league, isKr);

                // 60-second response cache to protect GGG rate limits and make repeat Ctrl+D instant
                string cacheKey = origin + "|" + resolvedLeague + "|" + jsonBody;
                lock (_cacheLock)
                {
                    KeyValuePair<DateTime, Dictionary<string, object>> cached;
                    if (_searchCache.TryGetValue(cacheKey, out cached) && (DateTime.UtcNow - cached.Key).TotalSeconds < 60)
                    {
                        return cached.Value;
                    }
                }

                string searchRespRaw = null;
                string apiErrDetail = null;
                int httpCode = 0;

                if (!TryPostSearch(origin, resolvedLeague, jsonBody, out searchRespRaw, out httpCode, out apiErrDetail))
                {
                    // Automatic graceful retry on HTTP 400 with relaxed filters (removes type/ilvl/price quirks)
                    if (httpCode == 400)
                    {
                        string relaxedBody = BuildRelaxedFallbackJson(payloadObj, js);
                        if (!string.IsNullOrEmpty(relaxedBody))
                        {
                            TryPostSearch(origin, resolvedLeague, relaxedBody, out searchRespRaw, out httpCode, out apiErrDetail);
                        }
                    }
                }

                if (string.IsNullOrEmpty(searchRespRaw))
                {
                    result["ok"] = false;
                    result["httpCode"] = httpCode;
                    result["tradeUrl"] = origin + "/trade2/search/poe2/" + Uri.EscapeDataString(resolvedLeague);
                    if (httpCode == 429)
                    {
                        result["message"] = "공식 거래소 단기 요청 제한(429) — 잠시 후 다시 조회해 주세요 (로컬 참고가 표시 중).";
                    }
                    else
                    {
                        result["message"] = string.IsNullOrEmpty(apiErrDetail)
                            ? string.Format("공식 거래소 응답 실패 (HTTP {0}) — 로컬 참고가를 표시합니다.", httpCode)
                            : string.Format("공식 거래소 오류 ({0}) — 조건을 완화해 다시 시도해 주세요.", apiErrDetail);
                    }
                    return result;
                }

                Dictionary<string, object> searchData = js.Deserialize<Dictionary<string, object>>(searchRespRaw);
                if (searchData == null || !searchData.ContainsKey("id") || !searchData.ContainsKey("result"))
                {
                    result["ok"] = false;
                    result["message"] = "공식 거래소 응답 형식이 비어 있습니다.";
                    return result;
                }

                string queryId = Convert.ToString(searchData["id"]);
                int total = searchData.ContainsKey("total") ? Convert.ToInt32(searchData["total"]) : 0;
                bool autoRelaxed = false;

                // Smart Auto-Relaxation (max 1 extra call to stay well inside GGG rate limits!)
                if (total == 0)
                {
                    string softJson = BuildSoftRelaxedJson(payloadObj, js, 0.85, 3);
                    if (!string.IsNullOrEmpty(softJson))
                    {
                        System.Threading.Thread.Sleep(250);
                        string softResp;
                        int softCode;
                        string softErr;
                        if (TryPostSearch(origin, resolvedLeague, softJson, out softResp, out softCode, out softErr) && !string.IsNullOrEmpty(softResp))
                        {
                            Dictionary<string, object> softData = js.Deserialize<Dictionary<string, object>>(softResp);
                            int softTotal = (softData != null && softData.ContainsKey("total")) ? Convert.ToInt32(softData["total"]) : 0;
                            if (softTotal > 0 && softData.ContainsKey("id") && softData.ContainsKey("result"))
                            {
                                searchData = softData;
                                queryId = Convert.ToString(softData["id"]);
                                total = softTotal;
                                autoRelaxed = true;
                            }
                        }
                    }
                }

                string tradeUrl = origin + "/trade2/search/poe2/" + Uri.EscapeDataString(resolvedLeague) + "/" + Uri.EscapeDataString(queryId);
                result["tradeUrl"] = tradeUrl;
                result["queryId"] = queryId;
                result["total"] = total;
                result["league"] = resolvedLeague;
                result["origin"] = origin;
                result["autoRelaxed"] = autoRelaxed;
                result["originLabel"] = isKr
                    ? (autoRelaxed ? "한국 거래소 (유사 -15%)" : "한국 공식 거래소")
                    : (autoRelaxed ? "공식 거래소 (유사 -15%)" : "글로벌 공식 거래소");

                List<string> allIds = new List<string>();
                IEnumerable resSeq = searchData["result"] as IEnumerable;
                if (resSeq != null && !(searchData["result"] is string))
                {
                    foreach (object idObj in resSeq)
                    {
                        allIds.Add(Convert.ToString(idObj));
                        if (allIds.Count >= 100) break;
                    }
                }
                result["allIds"] = allIds;

                if (allIds.Count == 0)
                {
                    result["ok"] = true;
                    result["listings"] = new List<Dictionary<string, object>>();
                    result["exPrices"] = new List<double>();
                    result["fetchedCount"] = 0;
                    result["message"] = "현재 체크된 옵션과 일치하는 온라인 매물이 0건입니다 — 옵션을 1~2개 해제하거나 수치를 낮춰보세요.";
                    return result;
                }

                List<string> firstBatch = new List<string>();
                for (int bi = 0; bi < allIds.Count && bi < 10; bi++) firstBatch.Add(allIds[bi]);

                List<double> exPrices;
                List<Dictionary<string, object>> listings = FetchListingBatchInternal(origin, queryId, firstBatch, currencies, isKr, out exPrices);
                double divRate = (currencies != null && currencies.divineToExalted > 0) ? currencies.divineToExalted : 200.0;

                result["fetchedCount"] = firstBatch.Count;
                result["exPrices"] = new List<double>(exPrices);

                // Compute stable real market median & range (filtering single lowball price-fixer outlier!)
                if (exPrices.Count > 0)
                {
                    List<double> sortedPrices = new List<double>(exPrices);
                    sortedPrices.Sort();
                    double rawMedian = sortedPrices[sortedPrices.Count / 2];
                    if (sortedPrices.Count >= 4 && sortedPrices[0] < rawMedian * 0.45)
                    {
                        sortedPrices.RemoveAt(0);
                    }
                    double medianEx = sortedPrices[sortedPrices.Count / 2];
                    double lowEx = sortedPrices[Math.Max(0, sortedPrices.Count / 4)];
                    double highEx = sortedPrices[Math.Min(sortedPrices.Count - 1, (sortedPrices.Count * 3) / 4)];

                    string pMain, pSub, pLow, pLowSub, pHigh, pHighSub;
                    FormatCurrency(medianEx, divRate, out pMain, out pSub);
                    FormatCurrency(lowEx, divRate, out pLow, out pLowSub);
                    FormatCurrency(highEx, divRate, out pHigh, out pHighSub);

                    result["medianEx"] = Math.Round(medianEx, 1);
                    result["lowEx"] = Math.Round(lowEx, 1);
                    result["highEx"] = Math.Round(highEx, 1);
                    result["primaryText"] = pMain;
                    result["secondaryText"] = pSub;
                    result["rangeText"] = string.Format("실거래 가격대: {0} ~ {1} (총 {2:N0}건)", pLow, pHigh, total);
                }

                result["ok"] = true;
                result["listings"] = listings;
                lock (_cacheLock)
                {
                    if (_searchCache.Count > 60) _searchCache.Clear();
                    _searchCache[cacheKey] = new KeyValuePair<DateTime, Dictionary<string, object>>(DateTime.UtcNow, result);
                }
                return result;
            }
            catch (Exception ex)
            {
                result["ok"] = false;
                result["message"] = "공식 거래소 연결 실패 (" + ex.Message + ") — 로컬 참고가를 표시합니다.";
                return result;
            }
        }

        private static readonly Regex PoeMarkupPairRx = new Regex(@"\[[^|\]]+\|([^\]]+)\]", RegexOptions.Compiled);
        private static readonly Regex PoeMarkupSingleRx = new Regex(@"\[([^\]]+)\]", RegexOptions.Compiled);

        private static string CleanPoEMarkup(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = PoeMarkupPairRx.Replace(raw, "$1");
            s = PoeMarkupSingleRx.Replace(s, "$1");
            return s.Trim();
        }

        private static List<string> ReadStringList(Dictionary<string, object> dict, string key)
        {
            List<string> list = new List<string>();
            if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return list;
            IEnumerable seq = dict[key] as IEnumerable;
            if (seq == null || dict[key] is string) return list;
            foreach (object o in seq)
            {
                if (o == null) continue;
                string s = CleanPoEMarkup(Convert.ToString(o));
                if (!string.IsNullOrEmpty(s)) list.Add(s);
            }
            return list;
        }

        public static List<Dictionary<string, object>> FetchListingBatch(string origin, string queryId, List<string> ids, CurrenciesData currencies, bool isKr)
        {
            List<double> ignored;
            return FetchListingBatchInternal(origin, queryId, ids, currencies, isKr, out ignored);
        }

        private static List<Dictionary<string, object>> FetchListingBatchInternal(string origin, string queryId, List<string> idList, CurrenciesData currencies, bool isKr, out List<double> exPrices)
        {
            List<Dictionary<string, object>> listings = new List<Dictionary<string, object>>();
            exPrices = new List<double>();
            if (idList == null || idList.Count == 0 || string.IsNullOrEmpty(origin) || string.IsNullOrEmpty(queryId))
                return listings;

            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = 16 * 1024 * 1024;

            string fetchUrl = origin + "/api/trade2/fetch/" + string.Join(",", idList.ToArray()) + "?query=" + Uri.EscapeDataString(queryId) + "&realm=poe2";
            string fetchRaw = HttpGetText(fetchUrl, 8000);
            Dictionary<string, object> fetchData = js.Deserialize<Dictionary<string, object>>(fetchRaw);
            IEnumerable entries = (fetchData != null && fetchData.ContainsKey("result")) ? fetchData["result"] as IEnumerable : null;

            if (entries == null) return listings;

            foreach (object eObj in entries)
            {
                Dictionary<string, object> entry = eObj as Dictionary<string, object>;
                if (entry == null || !entry.ContainsKey("listing")) continue;
                Dictionary<string, object> listing = entry["listing"] as Dictionary<string, object>;
                Dictionary<string, object> price = listing != null && listing.ContainsKey("price") ? listing["price"] as Dictionary<string, object> : null;
                Dictionary<string, object> acct = listing != null && listing.ContainsKey("account") ? listing["account"] as Dictionary<string, object> : null;
                Dictionary<string, object> itemObj = entry.ContainsKey("item") ? entry["item"] as Dictionary<string, object> : null;

                double amount = 0;
                string curId = "";
                string priceStr = "가격 미표기";
                double exVal = 0;

                if (price != null && price.ContainsKey("amount") && price["amount"] != null)
                {
                    amount = Convert.ToDouble(price["amount"], CultureInfo.InvariantCulture);
                    curId = price.ContainsKey("currency") ? Convert.ToString(price["currency"]) : "";
                    priceStr = string.Format(CultureInfo.InvariantCulture, "{0} {1}", amount, FormatShortCurrencyName(curId));
                    exVal = ConvertCurrencyToExalted(amount, curId, currencies);
                    if (exVal > 0) exPrices.Add(exVal);
                }

                string itemName = itemObj != null && itemObj.ContainsKey("name") ? CleanPoEMarkup(Convert.ToString(itemObj["name"])) : "";
                string typeLine = itemObj != null && itemObj.ContainsKey("typeLine") ? CleanPoEMarkup(Convert.ToString(itemObj["typeLine"])) : "일치 매물";
                int ilvl = 0;
                if (itemObj != null && itemObj.ContainsKey("ilvl") && itemObj["ilvl"] != null)
                {
                    int.TryParse(Convert.ToString(itemObj["ilvl"]), out ilvl);
                }
                int frameType = 2;
                if (itemObj != null && itemObj.ContainsKey("frameType") && itemObj["frameType"] != null)
                {
                    int.TryParse(Convert.ToString(itemObj["frameType"]), out frameType);
                }
                string rarityStr = frameType == 3 ? "Unique" : (frameType == 2 ? "Rare" : (frameType == 1 ? "Magic" : (frameType == 5 ? "Currency" : "Normal")));
                bool corrupted = itemObj != null && itemObj.ContainsKey("corrupted") && itemObj["corrupted"] != null && Convert.ToBoolean(itemObj["corrupted"]);
                bool fractured = itemObj != null && itemObj.ContainsKey("fractured") && itemObj["fractured"] != null && Convert.ToBoolean(itemObj["fractured"]);

                int runeSockets = 0;
                if (itemObj != null && itemObj.ContainsKey("sockets") && itemObj["sockets"] is IEnumerable && !(itemObj["sockets"] is string))
                {
                    foreach (object so in (IEnumerable)itemObj["sockets"]) runeSockets++;
                }

                List<string> propLines = new List<string>();
                if (itemObj != null && itemObj.ContainsKey("properties") && itemObj["properties"] is IEnumerable && !(itemObj["properties"] is string))
                {
                    foreach (object po in (IEnumerable)itemObj["properties"])
                    {
                        Dictionary<string, object> pd = po as Dictionary<string, object>;
                        if (pd == null || !pd.ContainsKey("name")) continue;
                        string pname = CleanPoEMarkup(Convert.ToString(pd["name"]));
                        List<string> vals = new List<string>();
                        if (pd.ContainsKey("values") && pd["values"] is IEnumerable && !(pd["values"] is string))
                        {
                            foreach (object vo in (IEnumerable)pd["values"])
                            {
                                IEnumerable pair = vo as IEnumerable;
                                if (pair != null && !(vo is string))
                                {
                                    foreach (object pv in pair)
                                    {
                                        string vs = CleanPoEMarkup(Convert.ToString(pv));
                                        if (!string.IsNullOrEmpty(vs)) vals.Add(vs);
                                        break;
                                    }
                                }
                            }
                        }
                        if (vals.Count > 0) propLines.Add(pname + " " + string.Join(", ", vals.ToArray()));
                        else if (!string.IsNullOrEmpty(pname)) propLines.Add(pname);
                    }
                }

                List<string> reqLines = new List<string>();
                if (itemObj != null && itemObj.ContainsKey("requirements") && itemObj["requirements"] is IEnumerable && !(itemObj["requirements"] is string))
                {
                    foreach (object ro in (IEnumerable)itemObj["requirements"])
                    {
                        Dictionary<string, object> rd = ro as Dictionary<string, object>;
                        if (rd == null || !rd.ContainsKey("name")) continue;
                        string rname = CleanPoEMarkup(Convert.ToString(rd["name"]));
                        string rval = "";
                        if (rd.ContainsKey("values") && rd["values"] is IEnumerable && !(rd["values"] is string))
                        {
                            foreach (object vo in (IEnumerable)rd["values"])
                            {
                                IEnumerable pair = vo as IEnumerable;
                                if (pair != null && !(vo is string))
                                {
                                    foreach (object pv in pair) { rval = CleanPoEMarkup(Convert.ToString(pv)); break; }
                                }
                                break;
                            }
                        }
                        if (!string.IsNullOrEmpty(rname) && !string.IsNullOrEmpty(rval)) reqLines.Add(rname + " " + rval);
                    }
                }

                int feeVal = 0;
                if (listing != null && listing.ContainsKey("fee") && listing["fee"] != null)
                {
                    int.TryParse(Convert.ToString(listing["fee"]), out feeVal);
                }
                bool isInstant = feeVal > 0;
                string indexedIso = listing != null && listing.ContainsKey("indexed") ? Convert.ToString(listing["indexed"]) : "";
                string note = itemObj != null && itemObj.ContainsKey("note") ? Convert.ToString(itemObj["note"]) : "";
                string whisper = listing != null && listing.ContainsKey("whisper") ? Convert.ToString(listing["whisper"]) : "";

                Dictionary<string, object> row = new Dictionary<string, object>();
                row["priceText"] = priceStr;
                row["currencyId"] = curId;
                row["priceAmount"] = amount;
                row["priceEx"] = Math.Round(exVal, 1);
                row["isInstant"] = isInstant;
                row["fee"] = feeVal;
                row["priceSub"] = isInstant ? "즉시" : "직거래";
                row["summary"] = typeLine + (ilvl > 0 ? (" · ilvl " + ilvl) : "");
                row["listedAt"] = FormatRelativeTimeCompact(indexedIso);
                row["seller"] = acct != null && acct.ContainsKey("name") ? Convert.ToString(acct["name"]) : "Unknown";
                row["itemName"] = itemName;
                row["itemType"] = typeLine;
                row["rarity"] = rarityStr;
                row["ilvl"] = ilvl;
                row["corrupted"] = corrupted;
                row["fractured"] = fractured;
                row["runeSockets"] = runeSockets;
                row["properties"] = propLines;
                row["requirements"] = reqLines;
                row["enchantMods"] = ReadStringList(itemObj, "enchantMods");
                row["runeMods"] = ReadStringList(itemObj, "runeMods");
                row["implicitMods"] = ReadStringList(itemObj, "implicitMods");
                row["fracturedMods"] = ReadStringList(itemObj, "fracturedMods");
                row["desecratedMods"] = ReadStringList(itemObj, "desecratedMods");
                row["explicitMods"] = ReadStringList(itemObj, "explicitMods");
                row["note"] = note;
                row["whisper"] = whisper;
                listings.Add(row);
            }

            return listings;
        }

        private static string FormatRelativeTimeCompact(string iso)
        {
            if (string.IsNullOrEmpty(iso)) return "-";
            DateTime dt;
            if (DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out dt))
            {
                TimeSpan diff = DateTime.UtcNow - dt;
                if (diff.TotalMinutes < 1) return "방금";
                if (diff.TotalMinutes < 60) return ((int)diff.TotalMinutes) + "분";
                if (diff.TotalHours < 24) return ((int)diff.TotalHours) + "시간";
                return ((int)diff.TotalDays) + "일";
            }
            return "-";
        }

        private static bool TryPostSearch(string origin, string league, string jsonBody, out string responseRaw, out int httpCode, out string errDetail)
        {
            responseRaw = null;
            httpCode = 0;
            errDetail = null;
            try
            {
                string url = origin + "/api/trade2/search/poe2/" + Uri.EscapeDataString(league);
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "POST";
                req.ContentType = "application/json; charset=utf-8";
                req.Accept = "application/json";
                req.UserAgent = AppInfo.UserAgent;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                req.Timeout = 8000;

                byte[] bytes = Encoding.UTF8.GetBytes(jsonBody);
                req.ContentLength = bytes.Length;
                using (Stream st = req.GetRequestStream())
                {
                    st.Write(bytes, 0, bytes.Length);
                }

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    httpCode = (int)resp.StatusCode;
                    responseRaw = sr.ReadToEnd();
                    return true;
                }
            }
            catch (WebException wex)
            {
                HttpWebResponse er = wex.Response as HttpWebResponse;
                if (er != null)
                {
                    httpCode = (int)er.StatusCode;
                    try
                    {
                        using (StreamReader sr = new StreamReader(er.GetResponseStream(), Encoding.UTF8))
                        {
                            string errBody = sr.ReadToEnd();
                            JavaScriptSerializer js = new JavaScriptSerializer();
                            Dictionary<string, object> parsed = js.Deserialize<Dictionary<string, object>>(errBody);
                            if (parsed != null && parsed.ContainsKey("error"))
                            {
                                Dictionary<string, object> eObj = parsed["error"] as Dictionary<string, object>;
                                if (eObj != null && eObj.ContainsKey("message"))
                                    errDetail = "HTTP " + httpCode + ": " + Convert.ToString(eObj["message"]);
                            }
                            if (string.IsNullOrEmpty(errDetail)) errDetail = "HTTP " + httpCode;
                        }
                    }
                    catch { errDetail = "HTTP " + httpCode; }
                }
                else
                {
                    errDetail = wex.Message;
                }
                return false;
            }
        }

        private static string BuildSoftRelaxedJson(object payloadObj, JavaScriptSerializer js, double factor, int maxStats)
        {
            try
            {
                string raw = js.Serialize(payloadObj);
                Dictionary<string, object> clone = js.Deserialize<Dictionary<string, object>>(raw);
                if (clone == null || !clone.ContainsKey("query")) return null;
                Dictionary<string, object> q = clone["query"] as Dictionary<string, object>;
                if (q == null) return null;

                bool changed = false;
                if (q.ContainsKey("stats") && q["stats"] is IEnumerable)
                {
                    foreach (object gObj in (IEnumerable)q["stats"])
                    {
                        Dictionary<string, object> g = gObj as Dictionary<string, object>;
                        if (g == null || !g.ContainsKey("filters") || !(g["filters"] is IEnumerable)) continue;
                        List<object> kept = new List<object>();
                        foreach (object fObj in (IEnumerable)g["filters"])
                        {
                            if (maxStats > 0 && kept.Count >= maxStats)
                            {
                                changed = true;
                                break;
                            }
                            Dictionary<string, object> f = fObj as Dictionary<string, object>;
                            if (f != null && f.ContainsKey("value"))
                            {
                                Dictionary<string, object> val = f["value"] as Dictionary<string, object>;
                                if (val != null && val.ContainsKey("min") && val["min"] != null)
                                {
                                    double cur = Convert.ToDouble(val["min"], CultureInfo.InvariantCulture);
                                    if (cur > 2)
                                    {
                                        val["min"] = Math.Floor(cur * factor);
                                        changed = true;
                                    }
                                }
                            }
                            kept.Add(fObj);
                        }
                        g["filters"] = kept;
                    }
                }
                if (q.ContainsKey("filters"))
                {
                    Dictionary<string, object> filters = q["filters"] as Dictionary<string, object>;
                    if (filters != null && filters.ContainsKey("equipment_filters"))
                    {
                        Dictionary<string, object> eqWrap = filters["equipment_filters"] as Dictionary<string, object>;
                        Dictionary<string, object> eqF = (eqWrap != null && eqWrap.ContainsKey("filters")) ? eqWrap["filters"] as Dictionary<string, object> : null;
                        if (eqF != null && eqF.ContainsKey("dps"))
                        {
                            Dictionary<string, object> dps = eqF["dps"] as Dictionary<string, object>;
                            if (dps != null && dps.ContainsKey("min") && dps["min"] != null)
                            {
                                dps["min"] = Math.Floor(Convert.ToDouble(dps["min"], CultureInfo.InvariantCulture) * factor);
                                changed = true;
                            }
                        }
                    }
                }
                return changed ? js.Serialize(clone) : null;
            }
            catch { return null; }
        }

        private static string BuildRelaxedFallbackJson(object payloadObj, JavaScriptSerializer js)
        {
            try
            {
                string raw = js.Serialize(payloadObj);
                Dictionary<string, object> clone = js.Deserialize<Dictionary<string, object>>(raw);
                if (clone == null || !clone.ContainsKey("query")) return null;
                Dictionary<string, object> q = clone["query"] as Dictionary<string, object>;
                if (q == null) return null;

                // Strip potentially strict fields (type/filters) and keep stats + status
                q.Remove("type");
                q.Remove("filters");
                if (!q.ContainsKey("status") || q["status"] == null)
                {
                    q["status"] = new Dictionary<string, object> { { "option", "securable" } };
                }
                return js.Serialize(clone);
            }
            catch { return null; }
        }

        private static string FormatRelativeTime(string iso)
        {
            if (string.IsNullOrEmpty(iso)) return "-";
            DateTime dt;
            if (DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out dt))
            {
                TimeSpan diff = DateTime.UtcNow - dt;
                if (diff.TotalMinutes < 1) return "방금 전";
                if (diff.TotalMinutes < 60) return ((int)diff.TotalMinutes) + "분 전";
                if (diff.TotalHours < 24) return ((int)diff.TotalHours) + "시간 전";
                return ((int)diff.TotalDays) + "일 전";
            }
            return "-";
        }
    }
}

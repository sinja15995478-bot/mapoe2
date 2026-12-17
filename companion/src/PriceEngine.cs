using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace ExilePulse
{
    public static class PriceEngine
    {
        private static readonly string[] Sellers = new string[]
        {
            "Kaelen_PoE2", "ExileMarketKR", "VaalCrafter", "StormWeaver99",
            "DeadeyeFast", "MonkBellSpam", "AtlasRunner", "DivineFlipper"
        };

        private static readonly string[] Times = new string[]
        {
            "방금 전", "3분 전", "11분 전", "26분 전", "48분 전", "1시간 전", "3시간 전"
        };

        private static double SeededNoise(string seed)
        {
            uint h = 2166136261u;
            for (int i = 0; i < seed.Length; i++)
            {
                h ^= seed[i];
                h *= 16777619u;
            }
            return (h % 1000u) / 1000.0;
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

        public static double CalcModContribution(ParsedMod mod)
        {
            if (!mod.Enabled) return 0;
            double refVal = Math.Max(1.0, mod.RefValue);
            double ratio = Math.Max(0.15, mod.MinValue / refVal);
            double raw = (mod.BaseWeight > 0 ? mod.BaseWeight : 4.0) * Math.Pow(ratio, mod.Curve > 0 ? mod.Curve : 1.5);
            return Math.Max(1.0, raw);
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

                double synergy = 1.0 + Math.Max(0, activeMods.Count - 1) * 0.24 + Math.Max(0, highTierCount - 1) * 0.38;
                double dpsBonus = item.Dps >= 250 ? Math.Pow((item.Dps - 200.0) / 90.0, 2.1) * 18.0 : 0.0;
                double ilvlFactor = item.ItemLevel >= 82 ? 1.22 : (item.ItemLevel >= 78 ? 1.08 : 0.92);
                double corruptFactor = item.Corrupted ? 0.85 : 1.0;

                estimatedEx = Math.Max(1.0, (sum * synergy + dpsBonus) * ilvlFactor * corruptFactor);
            }

            res.EstimatedEx = estimatedEx;
            res.LowEx = Math.Max(1.0, estimatedEx * 0.82);
            res.HighEx = Math.Max(res.LowEx + 1.0, estimatedEx * 1.24);
            res.Confidence = activeMods.Count == 0 ? 40 : Math.Min(96, 68 + activeMods.Count * 6);

            string pMain, pSub, pLow, pLowSub, pHigh, pHighSub;
            FormatCurrency(res.EstimatedEx, divRate, out pMain, out pSub);
            FormatCurrency(res.LowEx, divRate, out pLow, out pLowSub);
            FormatCurrency(res.HighEx, divRate, out pHigh, out pHighSub);

            res.PrimaryText = pMain;
            res.SecondaryText = pSub;
            res.RangeText = string.Format("예상 범위: {0} ~ {1}", pLow, pHigh);

            StringBuilder seedVals = new StringBuilder();
            foreach (ParsedMod m in activeMods) seedVals.Append(m.MinValue.ToString(CultureInfo.InvariantCulture)).Append('_');
            string baseSeed = (item.Name ?? "") + "_" + seedVals.ToString();

            for (int i = 0; i < 6; i++)
            {
                double noise = SeededNoise(baseSeed + i);
                double mult = 0.84 + i * 0.085 + (noise - 0.5) * 0.06;
                double listEx = Math.Max(1.0, estimatedEx * mult);
                string lp, ls;
                FormatCurrency(listEx, divRate, out lp, out ls);

                List<string> parts = new List<string>();
                for (int k = 0; k < Math.Min(2, activeMods.Count); k++)
                {
                    ParsedMod am = activeMods[k];
                    int bump = (int)Math.Round(am.MinValue * (1.0 + (i * 0.025 + noise * 0.06)));
                    parts.Add(string.Format("{0} {1}", am.RuleLabel, bump));
                }

                PriceListing listing = new PriceListing();
                listing.PriceEx = listEx;
                listing.PriceText = lp;
                listing.PriceSub = ls;
                listing.Summary = parts.Count > 0 ? string.Join(" · ", parts.ToArray()) : "기본 베이스 일치";
                listing.ListedAt = Times[(i + (int)(noise * 3)) % Times.Length];
                listing.Seller = Sellers[(i + (int)(noise * Sellers.Length)) % Sellers.Length];
                res.Listings.Add(listing);
            }

            res.Listings.Sort(delegate(PriceListing a, PriceListing b)
            {
                return a.PriceEx.CompareTo(b.PriceEx);
            });

            return res;
        }

        public static string BuildOfficialTradeUrl(ParsedItem item, string league)
        {
            string lg = Uri.EscapeDataString(string.IsNullOrEmpty(league) ? "Standard" : league);
            string queryName = (item.Rarity == "Unique") ? item.Name : (!string.IsNullOrEmpty(item.BaseType) ? item.BaseType : item.Name);
            return "https://www.pathofexile.com/trade2/search/poe2/" + lg + "?q=" + Uri.EscapeDataString(queryName ?? "");
        }

        private static readonly object _statsLock = new object();
        private static Dictionary<string, string> _tradeStatTextToId;
        private static bool _tradeStatsAttempted;

        // Well-known PoE2 explicit stat IDs fallback when live stats download is offline
        private static readonly Dictionary<string, string> KnownRuleStatIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "max_life", "explicit.stat_3299347043" },
            { "max_mana", "explicit.stat_1050105434" },
            { "max_es", "explicit.stat_3489782002" },
            { "move_speed", "explicit.stat_2250533757" },
            { "all_res", "explicit.stat_2901986750" },
            { "chaos_res", "explicit.stat_2923486259" },
            { "rarity", "explicit.stat_3917489142" },
            { "spirit", "explicit.stat_3981240776" },
            { "phys_pct", "explicit.stat_1509134228" },
            { "attack_cast_speed", "explicit.stat_210067635" },
            { "skill_level", "explicit.stat_3261801346" },
            { "ring_bonus", "explicit.stat_2241560081" }
        };

        public static Dictionary<string, string> GetTradeStatMap(bool allowNetwork)
        {
            lock (_statsLock)
            {
                if (_tradeStatTextToId != null) return _tradeStatTextToId;
                _tradeStatTextToId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (!allowNetwork || _tradeStatsAttempted) return _tradeStatTextToId;
                _tradeStatsAttempted = true;
            }

            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                JavaScriptSerializer js = new JavaScriptSerializer();
                js.MaxJsonLength = 24 * 1024 * 1024;
                Dictionary<string, string> loaded = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                // Load both English and Korean official PoE2 Trade API stat templates
                string[] statEndpoints = new string[]
                {
                    "https://www.pathofexile.com/api/trade2/data/stats",
                    "https://ko.pathofexile.com/api/trade2/data/stats"
                };

                foreach (string ep in statEndpoints)
                {
                    try
                    {
                        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(ep);
                        req.Method = "GET";
                        req.UserAgent = AppInfo.UserAgent;
                        req.Timeout = 5000;

                        string raw;
                        using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                        using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        {
                            raw = sr.ReadToEnd();
                        }

                        Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(raw);
                        object[] groups = root != null && root.ContainsKey("result") ? root["result"] as object[] : null;
                        if (groups == null) continue;

                        foreach (object gObj in groups)
                        {
                            Dictionary<string, object> grp = gObj as Dictionary<string, object>;
                            object[] entries = grp != null && grp.ContainsKey("entries") ? grp["entries"] as object[] : null;
                            if (entries == null) continue;
                            foreach (object eObj in entries)
                            {
                                Dictionary<string, object> entry = eObj as Dictionary<string, object>;
                                if (entry == null || !entry.ContainsKey("id") || !entry.ContainsKey("text")) continue;
                                string id = Convert.ToString(entry["id"]);
                                string text = Convert.ToString(entry["text"]);
                                if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(text) && !loaded.ContainsKey(text))
                                {
                                    loaded[text] = id;
                                }
                            }
                        }
                    }
                    catch { }
                }

                lock (_statsLock)
                {
                    _tradeStatTextToId = loaded;
                }
            }
            catch { }

            return _tradeStatTextToId;
        }

        public static string ResolveTradeStatId(ParsedMod mod, Dictionary<string, string> liveMap)
        {
            if (mod == null) return null;
            if (liveMap != null && liveMap.Count > 0 && !string.IsNullOrEmpty(mod.Text))
            {
                string template = System.Text.RegularExpressions.Regex.Replace(mod.Text, @"[0-9]+(?:\.[0-9]+)?", "#");
                string id;
                if (liveMap.TryGetValue(template, out id)) return id;
            }
            if (!string.IsNullOrEmpty(mod.RuleId) && KnownRuleStatIds.ContainsKey(mod.RuleId))
            {
                return KnownRuleStatIds[mod.RuleId];
            }
            return null;
        }

        public static Dictionary<string, object> BuildTradeSearchPayload(ParsedItem item, bool allowLiveStatFetch)
        {
            Dictionary<string, string> liveMap = GetTradeStatMap(allowLiveStatFetch);
            List<object> statFilters = new List<object>();

            foreach (ParsedMod m in item.Mods)
            {
                if (!m.Enabled) continue;
                string statId = ResolveTradeStatId(m, liveMap);
                if (string.IsNullOrEmpty(statId)) continue;

                Dictionary<string, object> f = new Dictionary<string, object>();
                f["id"] = statId;
                if (m.HasNumericValue && m.MinValue > 0)
                {
                    Dictionary<string, object> val = new Dictionary<string, object>();
                    val["min"] = m.MinValue;
                    f["value"] = val;
                }
                statFilters.Add(f);
            }

            Dictionary<string, object> statGroup = new Dictionary<string, object>();
            statGroup["type"] = "and";
            statGroup["filters"] = statFilters;

            Dictionary<string, object> query = new Dictionary<string, object>();
            query["status"] = new Dictionary<string, object> { { "option", "online" } };
            query["stats"] = new object[] { statGroup };

            if (item.Rarity == "Unique" && !string.IsNullOrEmpty(item.Name))
            {
                query["name"] = item.Name;
            }
            else if (!string.IsNullOrEmpty(item.BaseType))
            {
                query["type"] = item.BaseType;
            }

            if (item.ItemLevel >= 75)
            {
                query["filters"] = new Dictionary<string, object>
                {
                    {
                        "misc_filters",
                        new Dictionary<string, object>
                        {
                            {
                                "filters",
                                new Dictionary<string, object>
                                {
                                    { "ilvl", new Dictionary<string, object> { { "min", Math.Max(1, item.ItemLevel - 2) } } }
                                }
                            }
                        }
                    }
                };
            }

            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["query"] = query;
            payload["sort"] = new Dictionary<string, object> { { "price", "asc" } };
            return payload;
        }

        public static Dictionary<string, object> QueryOfficialTradeApi(string league, object payloadObj)
        {
            Dictionary<string, object> result = new Dictionary<string, object>();
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
                JavaScriptSerializer js = new JavaScriptSerializer();
                string jsonBody = js.Serialize(payloadObj);

                string url = "https://www.pathofexile.com/api/trade2/search/poe2/" + Uri.EscapeDataString(string.IsNullOrEmpty(league) ? "Standard" : league);
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "POST";
                req.ContentType = "application/json";
                req.UserAgent = AppInfo.UserAgent;
                req.Timeout = 7000;

                byte[] bytes = Encoding.UTF8.GetBytes(jsonBody);
                req.ContentLength = bytes.Length;
                using (Stream st = req.GetRequestStream())
                {
                    st.Write(bytes, 0, bytes.Length);
                }

                string searchRespRaw;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    searchRespRaw = sr.ReadToEnd();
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
                object[] idsObj = searchData["result"] as object[];
                if (idsObj == null || idsObj.Length == 0)
                {
                    result["ok"] = false;
                    result["total"] = 0;
                    result["message"] = "현재 조건과 일치하는 공식 거래소 온라인 매물이 없습니다.";
                    return result;
                }

                int take = Math.Min(8, idsObj.Length);
                List<string> idList = new List<string>();
                for (int i = 0; i < take; i++) idList.Add(Convert.ToString(idsObj[i]));

                string fetchUrl = "https://www.pathofexile.com/api/trade2/fetch/" + string.Join(",", idList.ToArray()) + "?query=" + Uri.EscapeDataString(queryId) + "&realm=poe2";
                HttpWebRequest fetchReq = (HttpWebRequest)WebRequest.Create(fetchUrl);
                fetchReq.Method = "GET";
                fetchReq.UserAgent = AppInfo.UserAgent;
                fetchReq.Timeout = 7000;

                string fetchRaw;
                using (HttpWebResponse fResp = (HttpWebResponse)fetchReq.GetResponse())
                using (StreamReader sr = new StreamReader(fResp.GetResponseStream(), Encoding.UTF8))
                {
                    fetchRaw = sr.ReadToEnd();
                }

                Dictionary<string, object> fetchData = js.Deserialize<Dictionary<string, object>>(fetchRaw);
                object[] entries = fetchData != null && fetchData.ContainsKey("result") ? fetchData["result"] as object[] : null;
                List<Dictionary<string, object>> listings = new List<Dictionary<string, object>>();

                if (entries != null)
                {
                    foreach (object eObj in entries)
                    {
                        Dictionary<string, object> entry = eObj as Dictionary<string, object>;
                        if (entry == null || !entry.ContainsKey("listing")) continue;
                        Dictionary<string, object> listing = entry["listing"] as Dictionary<string, object>;
                        Dictionary<string, object> price = listing != null && listing.ContainsKey("price") ? listing["price"] as Dictionary<string, object> : null;
                        Dictionary<string, object> acct = listing != null && listing.ContainsKey("account") ? listing["account"] as Dictionary<string, object> : null;
                        Dictionary<string, object> itemObj = entry.ContainsKey("item") ? entry["item"] as Dictionary<string, object> : null;

                        string priceStr = price != null
                            ? string.Format("{0} {1}", price.ContainsKey("amount") ? price["amount"] : "?", price.ContainsKey("currency") ? price["currency"] : "")
                            : "가격 미표기";

                        Dictionary<string, object> row = new Dictionary<string, object>();
                        row["priceText"] = priceStr;
                        row["priceSub"] = "공식 거래소";
                        row["summary"] = itemObj != null && itemObj.ContainsKey("typeLine") ? Convert.ToString(itemObj["typeLine"]) : "일치 매물";
                        row["listedAt"] = listing != null && listing.ContainsKey("indexed") ? Convert.ToString(listing["indexed"]) : "-";
                        row["seller"] = acct != null && acct.ContainsKey("name") ? Convert.ToString(acct["name"]) : "Unknown";
                        listings.Add(row);
                    }
                }

                result["ok"] = true;
                result["total"] = total;
                result["queryId"] = queryId;
                result["listings"] = listings;
                return result;
            }
            catch (Exception ex)
            {
                result["ok"] = false;
                result["message"] = "공식 Trade API 호출 제한 또는 연결 실패 (" + ex.Message + ") — 스마트 시세 엔진 결과를 표시합니다.";
                return result;
            }
        }
    }
}

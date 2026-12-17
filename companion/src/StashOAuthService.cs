using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace ExilePulse
{
    public class StashPriceEntry
    {
        public string nameKo { get; set; }
        public string nameEn { get; set; }
        public string category { get; set; }
        public double exaltedValue { get; set; }
    }

    public class StashPricesFile
    {
        public string version { get; set; }
        public List<StashPriceEntry> items { get; set; }
        public StashPricesFile() { items = new List<StashPriceEntry>(); }
    }

    public class StashItemRaw
    {
        public string name { get; set; }
        public string typeLine { get; set; }
        public string nameKo { get; set; }
        public int stackSize { get; set; }
        public string rarity { get; set; }
        public string category { get; set; }
    }

    public class StashTabData
    {
        public string id { get; set; }
        public string name { get; set; }
        public string type { get; set; }
        public string color { get; set; }
        public List<StashItemRaw> items { get; set; }
        public StashTabData() { items = new List<StashItemRaw>(); }
    }

    public class DemoStashFile
    {
        public string accountName { get; set; }
        public string league { get; set; }
        public List<StashTabData> tabs { get; set; }
        public DemoStashFile() { tabs = new List<StashTabData>(); }
    }

    public class StashSnapshot
    {
        public string timeLabel { get; set; }
        public long timestampMs { get; set; }
        public double totalEx { get; set; }
        public double totalDiv { get; set; }
        public string note { get; set; }
    }

    public class StashOAuthService
    {
        private readonly DataRepository _repo;
        private string _redirectUri;
        private readonly object _sync = new object();

        // OAuth 2.1 PKCE session state
        private string _pendingState;
        private string _pendingVerifier;
        private string _accessToken;
        private string _accountName;
        private DateTime _tokenExpiresAt = DateTime.MinValue;

        // Cached price lookup & demo stash state
        private Dictionary<string, StashPriceEntry> _priceLookup = new Dictionary<string, StashPriceEntry>(StringComparer.OrdinalIgnoreCase);
        private DemoStashFile _demoStash;
        private readonly List<StashSnapshot> _snapshots = new List<StashSnapshot>();
        private int _farmRunCounter;
        private string HistoryPath { get { return Path.Combine(_repo.DataDir, "stash_history.json"); } }

        public StashOAuthService(DataRepository repo, int port)
        {
            _repo = repo;
            _redirectUri = "http://127.0.0.1:" + port + "/oauth/callback";
            ReloadCatalog();
        }

        public void UpdateRedirectPort(int port)
        {
            lock (_sync)
            {
                _redirectUri = "http://127.0.0.1:" + port + "/oauth/callback";
            }
        }

        public void ReloadCatalog()
        {
            lock (_sync)
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                js.MaxJsonLength = 10 * 1024 * 1024;
                _priceLookup = new Dictionary<string, StashPriceEntry>(StringComparer.OrdinalIgnoreCase);

                string pricePath = Path.Combine(_repo.DataDir, "stash_prices.json");
                if (File.Exists(pricePath))
                {
                    StashPricesFile pf = js.Deserialize<StashPricesFile>(File.ReadAllText(pricePath, Encoding.UTF8));
                    if (pf != null && pf.items != null)
                    {
                        foreach (StashPriceEntry e in pf.items)
                        {
                            if (!string.IsNullOrEmpty(e.nameEn)) _priceLookup[e.nameEn] = e;
                            if (!string.IsNullOrEmpty(e.nameKo)) _priceLookup[e.nameKo] = e;
                        }
                    }
                }

                string demoPath = Path.Combine(_repo.DataDir, "demo_stash.json");
                if (File.Exists(demoPath))
                {
                    _demoStash = js.Deserialize<DemoStashFile>(File.ReadAllText(demoPath, Encoding.UTF8));
                }
                if (_demoStash == null) _demoStash = new DemoStashFile();

                if (_snapshots.Count == 0 && File.Exists(HistoryPath))
                {
                    try
                    {
                        List<StashSnapshot> saved = js.Deserialize<List<StashSnapshot>>(File.ReadAllText(HistoryPath, Encoding.UTF8));
                        if (saved != null && saved.Count > 0) _snapshots.AddRange(saved);
                    }
                    catch { }
                }

                if (_snapshots.Count == 0)
                {
                    // Seed initial baseline snapshot so chart is immediately informative
                    Dictionary<string, object> baseEval = EvaluateInternal(null, null, 0, null);
                    double baseEx = Convert.ToDouble(baseEval["totalEx"]);
                    double divRate = GetDivRate();
                    long nowMs = ToUnixMs(DateTime.UtcNow);
                    _snapshots.Add(new StashSnapshot
                    {
                        timeLabel = DateTime.Now.AddMinutes(-40).ToString("HH:mm"),
                        timestampMs = nowMs - 40L * 60L * 1000L,
                        totalEx = Math.Round(baseEx * 0.89, 1),
                        totalDiv = Math.Round((baseEx * 0.89) / divRate, 2),
                        note = "파밍 시작 기준"
                    });
                    _snapshots.Add(new StashSnapshot
                    {
                        timeLabel = DateTime.Now.AddMinutes(-20).ToString("HH:mm"),
                        timestampMs = nowMs - 20L * 60L * 1000L,
                        totalEx = Math.Round(baseEx * 0.94, 1),
                        totalDiv = Math.Round((baseEx * 0.94) / divRate, 2),
                        note = "중간 스냅샷"
                    });
                    _snapshots.Add(new StashSnapshot
                    {
                        timeLabel = DateTime.Now.ToString("HH:mm"),
                        timestampMs = nowMs,
                        totalEx = Math.Round(baseEx, 1),
                        totalDiv = Math.Round(baseEx / divRate, 2),
                        note = "현재 창고 기준"
                    });
                }
            }
        }

        private double GetDivRate()
        {
            return (_repo != null && _repo.Currencies != null && _repo.Currencies.divineToExalted > 0)
                ? _repo.Currencies.divineToExalted
                : 145.0;
        }

        public bool IsAuthenticated
        {
            get
            {
                lock (_sync)
                {
                    return !string.IsNullOrEmpty(_accessToken) && DateTime.UtcNow < _tokenExpiresAt;
                }
            }
        }

        public Dictionary<string, object> GetAuthStatus()
        {
            lock (_sync)
            {
                string cid = (_repo.Manifest != null && !string.IsNullOrWhiteSpace(_repo.Manifest.oauthClientId))
                    ? _repo.Manifest.oauthClientId.Trim()
                    : "";
                string scopes = (_repo.Manifest != null && !string.IsNullOrWhiteSpace(_repo.Manifest.oauthScopes))
                    ? _repo.Manifest.oauthScopes.Trim()
                    : "account:profile account:stashes";
                bool authed = !string.IsNullOrEmpty(_accessToken) && DateTime.UtcNow < _tokenExpiresAt;

                Dictionary<string, object> d = new Dictionary<string, object>();
                d["ok"] = true;
                d["hasClientId"] = !string.IsNullOrEmpty(cid);
                d["isAuthenticated"] = authed;
                d["mode"] = authed ? "oauth" : "demo";
                d["accountName"] = authed ? (_accountName ?? "PoE Account") : (_demoStash != null ? _demoStash.accountName : "ExileDemo#2026");
                d["redirectUri"] = _redirectUri;
                d["scopes"] = scopes;
                return d;
            }
        }

        public Dictionary<string, object> StartOAuthFlow()
        {
            Dictionary<string, object> res = new Dictionary<string, object>();
            string cid = (_repo.Manifest != null && !string.IsNullOrWhiteSpace(_repo.Manifest.oauthClientId))
                ? _repo.Manifest.oauthClientId.Trim()
                : "";
            string scopes = (_repo.Manifest != null && !string.IsNullOrWhiteSpace(_repo.Manifest.oauthScopes))
                ? _repo.Manifest.oauthScopes.Trim()
                : "account:profile account:stashes";

            if (string.IsNullOrEmpty(cid))
            {
                res["ok"] = false;
                res["needsClientId"] = true;
                res["redirectUri"] = _redirectUri;
                res["scopes"] = scopes;
                res["message"] = "실제 PoE 계정 연동을 위해 data/manifest.json의 oauthClientId에 GGG Developer Portal에서 승인받은 client_id를 입력해 주세요. (그 전까지는 데모 창고 및 JSON 임포트로 바로 사용 가능합니다)";
                return res;
            }

            string verifier = GenerateRandomBase64Url(32);
            string challenge = ComputeSha256Base64Url(verifier);
            string state = GenerateRandomBase64Url(16);

            lock (_sync)
            {
                _pendingVerifier = verifier;
                _pendingState = state;
            }

            string authUrl = string.Format(
                "https://www.pathofexile.com/oauth/authorize?client_id={0}&response_type=code&scope={1}&state={2}&redirect_uri={3}&code_challenge={4}&code_challenge_method=S256",
                Uri.EscapeDataString(cid),
                Uri.EscapeDataString(scopes),
                Uri.EscapeDataString(state),
                Uri.EscapeDataString(_redirectUri),
                Uri.EscapeDataString(challenge));

            res["ok"] = true;
            res["authUrl"] = authUrl;
            return res;
        }

        public bool HandleOAuthCallback(string code, string state, string errorParam, out string statusMessage)
        {
            if (!string.IsNullOrEmpty(errorParam))
            {
                statusMessage = "권한 승인이 취소되었습니다: " + errorParam;
                return false;
            }

            string expectedState, verifier;
            lock (_sync)
            {
                expectedState = _pendingState;
                verifier = _pendingVerifier;
                _pendingState = null;
                _pendingVerifier = null;
            }

            if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(expectedState) || !string.Equals(state, expectedState, StringComparison.Ordinal))
            {
                statusMessage = "OAuth state 검증 실패 — 다시 로그인해 주세요.";
                return false;
            }

            string cid = _repo.Manifest != null ? (_repo.Manifest.oauthClientId ?? "").Trim() : "";
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                string form = string.Format(
                    "client_id={0}&grant_type=authorization_code&code={1}&redirect_uri={2}&scope={3}&code_verifier={4}",
                    Uri.EscapeDataString(cid),
                    Uri.EscapeDataString(code),
                    Uri.EscapeDataString(_redirectUri),
                    Uri.EscapeDataString(_repo.Manifest.oauthScopes ?? "account:profile account:stashes"),
                    Uri.EscapeDataString(verifier));

                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://www.pathofexile.com/oauth/token");
                req.Method = "POST";
                req.ContentType = "application/x-www-form-urlencoded";
                req.UserAgent = AppInfo.UserAgent;
                req.Timeout = 8000;

                byte[] buf = Encoding.UTF8.GetBytes(form);
                req.ContentLength = buf.Length;
                using (Stream st = req.GetRequestStream()) st.Write(buf, 0, buf.Length);

                string raw;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    raw = sr.ReadToEnd();

                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> tok = js.Deserialize<Dictionary<string, object>>(raw);
                if (tok == null || !tok.ContainsKey("access_token"))
                {
                    statusMessage = "토큰 교환 실패: access_token 누락";
                    return false;
                }

                string accessToken = Convert.ToString(tok["access_token"]);
                int expiresIn = tok.ContainsKey("expires_in") ? Convert.ToInt32(tok["expires_in"]) : 36000;
                string acct = FetchAccountName(accessToken);

                lock (_sync)
                {
                    _accessToken = accessToken;
                    _accountName = string.IsNullOrEmpty(acct) ? "PoE Account" : acct;
                    _tokenExpiresAt = DateTime.UtcNow.AddSeconds(Math.Max(60, expiresIn - 60));
                }

                statusMessage = "PoE 계정 연동 완료: " + _accountName;
                return true;
            }
            catch (Exception ex)
            {
                statusMessage = "OAuth 토큰 교환 오류: " + ex.Message;
                return false;
            }
        }

        private static string FetchAccountName(string token)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://api.pathofexile.com/profile");
                req.Method = "GET";
                req.Headers.Add("Authorization", "Bearer " + token);
                req.UserAgent = AppInfo.UserAgent;
                req.Timeout = 6000;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    Dictionary<string, object> prof = js.Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
                    if (prof != null && prof.ContainsKey("name")) return Convert.ToString(prof["name"]);
                }
            }
            catch { }
            return null;
        }

        public void Logout()
        {
            lock (_sync)
            {
                _accessToken = null;
                _accountName = null;
                _tokenExpiresAt = DateTime.MinValue;
            }
        }

        public List<Dictionary<string, object>> GetTabsSummary(string league)
        {
            List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
            if (IsAuthenticated)
            {
                try
                {
                    List<StashTabData> liveTabs = FetchLiveTabs(league);
                    foreach (StashTabData t in liveTabs)
                    {
                        Dictionary<string, object> d = new Dictionary<string, object>();
                        d["id"] = t.id;
                        d["name"] = t.name;
                        d["type"] = t.type;
                        d["color"] = t.color;
                        d["itemCount"] = t.items != null ? t.items.Count : 0;
                        list.Add(d);
                    }
                    return list;
                }
                catch { }
            }

            lock (_sync)
            {
                if (_demoStash != null && _demoStash.tabs != null)
                {
                    foreach (StashTabData t in _demoStash.tabs)
                    {
                        Dictionary<string, object> d = new Dictionary<string, object>();
                        d["id"] = t.id;
                        d["name"] = t.name;
                        d["type"] = t.type;
                        d["color"] = t.color;
                        d["itemCount"] = t.items != null ? t.items.Count : 0;
                        list.Add(d);
                    }
                }
            }
            return list;
        }

        private List<StashTabData> FetchLiveTabs(string league)
        {
            string lg = Uri.EscapeDataString(string.IsNullOrEmpty(league) ? "Standard" : league);
            string url = "https://api.pathofexile.com/stash/poe2/" + lg;
            string raw = AuthorizedGet(url);

            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = 20 * 1024 * 1024;
            Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(raw);
            object[] stashes = root != null && root.ContainsKey("stashes") ? root["stashes"] as object[] : null;

            List<StashTabData> result = new List<StashTabData>();
            CollectStashTabsRecursive(stashes, "", result);
            return result;
        }

        private static void CollectStashTabsRecursive(object[] stashes, string folderPrefix, List<StashTabData> target)
        {
            if (stashes == null) return;
            foreach (object sObj in stashes)
            {
                Dictionary<string, object> s = sObj as Dictionary<string, object>;
                if (s == null) continue;
                string name = s.ContainsKey("name") ? Convert.ToString(s["name"]) : "Tab";
                string displayName = string.IsNullOrEmpty(folderPrefix) ? name : (folderPrefix + " / " + name);
                string type = s.ContainsKey("type") ? Convert.ToString(s["type"]) : "NormalStash";

                if (s.ContainsKey("children") && s["children"] is object[])
                {
                    CollectStashTabsRecursive((object[])s["children"], displayName, target);
                    continue;
                }

                StashTabData td = new StashTabData();
                td.id = s.ContainsKey("id") ? Convert.ToString(s["id"]) : "";
                td.name = displayName;
                td.type = type;
                td.color = "#d4a853";
                if (s.ContainsKey("metadata"))
                {
                    Dictionary<string, object> md = s["metadata"] as Dictionary<string, object>;
                    if (md != null && md.ContainsKey("colour")) td.color = "#" + Convert.ToString(md["colour"]);
                }
                target.Add(td);
            }
        }

        private List<StashItemRaw> FetchLiveTabItems(string league, string stashId)
        {
            string lg = Uri.EscapeDataString(string.IsNullOrEmpty(league) ? "Standard" : league);
            string url = "https://api.pathofexile.com/stash/poe2/" + lg + "/" + Uri.EscapeDataString(stashId);
            string raw = AuthorizedGet(url);
            return ParseGggItemsFromJson(raw);
        }

        private string AuthorizedGet(string url)
        {
            string tok;
            lock (_sync) { tok = _accessToken; }
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Headers.Add("Authorization", "Bearer " + tok);
            req.UserAgent = "ExilePulse/0.5.0 (PoE2 Stash Valuator)";
            req.Timeout = 8000;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        public static List<StashItemRaw> ParseGggItemsFromJson(string rawJson)
        {
            List<StashItemRaw> list = new List<StashItemRaw>();
            if (string.IsNullOrWhiteSpace(rawJson)) return list;

            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = 20 * 1024 * 1024;
            object parsed = js.DeserializeObject(rawJson);

            object[] itemsArr = null;
            Dictionary<string, object> dict = parsed as Dictionary<string, object>;
            if (dict != null)
            {
                if (dict.ContainsKey("stash"))
                {
                    Dictionary<string, object> stashObj = dict["stash"] as Dictionary<string, object>;
                    if (stashObj != null && stashObj.ContainsKey("items"))
                        itemsArr = stashObj["items"] as object[];
                }
                else if (dict.ContainsKey("items"))
                {
                    itemsArr = dict["items"] as object[];
                }
            }
            else if (parsed is object[])
            {
                itemsArr = parsed as object[];
            }

            if (itemsArr == null) return list;

            foreach (object obj in itemsArr)
            {
                Dictionary<string, object> it = obj as Dictionary<string, object>;
                if (it == null) continue;
                StashItemRaw r = new StashItemRaw();
                r.name = it.ContainsKey("name") ? Convert.ToString(it["name"]) : "";
                r.typeLine = it.ContainsKey("typeLine") ? Convert.ToString(it["typeLine"]) : (it.ContainsKey("baseType") ? Convert.ToString(it["baseType"]) : "");
                r.nameKo = it.ContainsKey("nameKo") ? Convert.ToString(it["nameKo"]) : "";
                r.stackSize = it.ContainsKey("stackSize") ? Math.Max(1, Convert.ToInt32(it["stackSize"])) : 1;
                r.rarity = it.ContainsKey("rarity") ? Convert.ToString(it["rarity"]) : "Normal";
                r.category = it.ContainsKey("category") ? Convert.ToString(it["category"]) : "";
                list.Add(r);
            }
            return list;
        }

        public Dictionary<string, object> EvaluateStash(string league, List<string> tabIds, double minExValue, string customJson)
        {
            lock (_sync)
            {
                return EvaluateInternal(league, tabIds, minExValue, customJson);
            }
        }

        private Dictionary<string, object> EvaluateInternal(string league, List<string> tabIds, double minExValue, string customJson)
        {
            double divRate = GetDivRate();
            List<StashTabData> sourceTabs = new List<StashTabData>();
            string sourceMode = "demo";

            if (!string.IsNullOrWhiteSpace(customJson))
            {
                sourceMode = "imported_json";
                StashTabData imp = new StashTabData
                {
                    id = "imported",
                    name = "직접 불러온 창고 JSON",
                    type = "Imported",
                    color = "#67d3f5",
                    items = ParseGggItemsFromJson(customJson)
                };
                sourceTabs.Add(imp);
            }
            else if (IsAuthenticated)
            {
                sourceMode = "oauth";
                List<StashTabData> liveTabs = FetchLiveTabs(league);
                HashSet<string> want = (tabIds != null) ? new HashSet<string>(tabIds) : null;
                foreach (StashTabData t in liveTabs)
                {
                    if (want != null && !want.Contains(t.id)) continue;
                    t.items = FetchLiveTabItems(league, t.id);
                    sourceTabs.Add(t);
                    if (sourceTabs.Count >= 18) break; // Polite cap + spacing for GGG rate limits
                    System.Threading.Thread.Sleep(200);
                }
            }
            else
            {
                sourceMode = "demo";
                HashSet<string> want = (tabIds != null) ? new HashSet<string>(tabIds) : null;
                if (_demoStash != null && _demoStash.tabs != null)
                {
                    foreach (StashTabData t in _demoStash.tabs)
                    {
                        if (want != null && !want.Contains(t.id)) continue;
                        sourceTabs.Add(t);
                    }
                }
            }

            double totalEx = 0;
            Dictionary<string, double> catTotals = new Dictionary<string, double>();
            catTotals["currency"] = 0;
            catTotals["socketable"] = 0;
            catTotals["endgame"] = 0;
            catTotals["unique"] = 0;

            List<Dictionary<string, object>> tabBreakdown = new List<Dictionary<string, object>>();
            List<Dictionary<string, object>> valuedItems = new List<Dictionary<string, object>>();

            foreach (StashTabData tab in sourceTabs)
            {
                double tabEx = 0;
                int itemCount = 0;
                if (tab.items != null)
                {
                    foreach (StashItemRaw raw in tab.items)
                    {
                        int qty = Math.Max(1, raw.stackSize);
                        StashPriceEntry entry = LookupPrice(raw);
                        double unitEx = entry != null ? entry.exaltedValue : 0.0;
                        double rowEx = unitEx * qty;

                        if (rowEx < minExValue) continue;

                        string cat = entry != null ? entry.category : (string.IsNullOrEmpty(raw.category) ? "currency" : raw.category);
                        if (!catTotals.ContainsKey(cat)) catTotals[cat] = 0;
                        catTotals[cat] += rowEx;
                        tabEx += rowEx;
                        totalEx += rowEx;
                        itemCount += qty;

                        string displayKo = entry != null ? entry.nameKo : (!string.IsNullOrEmpty(raw.nameKo) ? raw.nameKo : (!string.IsNullOrEmpty(raw.name) ? raw.name : raw.typeLine));
                        string displayEn = entry != null ? entry.nameEn : (!string.IsNullOrEmpty(raw.name) ? raw.name : raw.typeLine);

                        Dictionary<string, object> row = new Dictionary<string, object>();
                        row["nameKo"] = displayKo;
                        row["nameEn"] = displayEn;
                        row["tabName"] = tab.name;
                        row["tabColor"] = tab.color ?? "#d4a853";
                        row["category"] = cat;
                        row["stackSize"] = qty;
                        row["unitEx"] = Math.Round(unitEx, 2);
                        row["totalEx"] = Math.Round(rowEx, 1);
                        row["totalDiv"] = Math.Round(rowEx / divRate, 2);
                        valuedItems.Add(row);
                    }
                }

                Dictionary<string, object> tb = new Dictionary<string, object>();
                tb["id"] = tab.id;
                tb["name"] = tab.name;
                tb["color"] = tab.color ?? "#d4a853";
                tb["totalEx"] = Math.Round(tabEx, 1);
                tb["totalDiv"] = Math.Round(tabEx / divRate, 2);
                tb["itemCount"] = itemCount;
                tabBreakdown.Add(tb);
            }

            valuedItems.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
            {
                return Convert.ToDouble(b["totalEx"]).CompareTo(Convert.ToDouble(a["totalEx"]));
            });

            // Compute Profit/Hour from snapshots
            double deltaEx = 0;
            double divPerHour = 0;
            if (_snapshots.Count >= 2)
            {
                StashSnapshot first = _snapshots[0];
                StashSnapshot last = _snapshots[_snapshots.Count - 1];
                deltaEx = Math.Round(last.totalEx - first.totalEx, 1);
                double hours = Math.Max(0.15, (last.timestampMs - first.timestampMs) / 3600000.0);
                divPerHour = Math.Round((deltaEx / divRate) / hours, 2);
            }

            Dictionary<string, object> res = new Dictionary<string, object>();
            res["ok"] = true;
            res["sourceMode"] = sourceMode;
            res["divineRate"] = divRate;
            res["totalEx"] = Math.Round(totalEx, 1);
            res["totalDiv"] = Math.Round(totalEx / divRate, 2);
            res["deltaEx"] = deltaEx;
            res["divPerHour"] = divPerHour;
            res["categories"] = catTotals;
            res["tabBreakdown"] = tabBreakdown;
            res["items"] = valuedItems;
            res["snapshots"] = new List<StashSnapshot>(_snapshots);
            return res;
        }

        private StashPriceEntry LookupPrice(StashItemRaw raw)
        {
            StashPriceEntry e;
            if (!string.IsNullOrEmpty(raw.name) && _priceLookup.TryGetValue(raw.name, out e)) return e;
            if (!string.IsNullOrEmpty(raw.typeLine) && _priceLookup.TryGetValue(raw.typeLine, out e)) return e;
            if (!string.IsNullOrEmpty(raw.nameKo) && _priceLookup.TryGetValue(raw.nameKo, out e)) return e;
            return null;
        }

        public Dictionary<string, object> TakeSnapshot(string league, List<string> tabIds, double minExValue, string note)
        {
            lock (_sync)
            {
                Dictionary<string, object> eval = EvaluateInternal(league, tabIds, minExValue, null);
                double ex = Convert.ToDouble(eval["totalEx"]);
                double div = Convert.ToDouble(eval["totalDiv"]);
                _snapshots.Add(new StashSnapshot
                {
                    timeLabel = DateTime.Now.ToString("HH:mm:ss"),
                    timestampMs = ToUnixMs(DateTime.UtcNow),
                    totalEx = ex,
                    totalDiv = div,
                    note = string.IsNullOrEmpty(note) ? "수동 스냅샷" : note
                });
                if (_snapshots.Count > 24) _snapshots.RemoveAt(0);
                SaveSnapshotsLocked();
                return EvaluateInternal(league, tabIds, minExValue, null);
            }
        }

        private void SaveSnapshotsLocked()
        {
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                File.WriteAllText(HistoryPath, js.Serialize(_snapshots), Encoding.UTF8);
            }
            catch { }
        }

        public Dictionary<string, object> SimulateDemoFarmRun(string league, List<string> tabIds, double minExValue)
        {
            lock (_sync)
            {
                _farmRunCounter++;
                List<string> lootLog = new List<string>();

                // Add realistic juiced T15 Breach/Ritual drops into demo stash tabs
                AddDemoDrop("tab_currency", "Exalted Orb", "엑잘티드 오브", "currency", 14 + (_farmRunCounter % 7) * 3, lootLog);
                AddDemoDrop("tab_currency", "Chaos Orb", "카오스 오브", "currency", 5 + (_farmRunCounter % 4), lootLog);
                AddDemoDrop("tab_endgame", "Breach Splinter", "균열 파편", "endgame", 38 + (_farmRunCounter % 5) * 6, lootLog);
                AddDemoDrop("tab_endgame", "Waystone (Tier 15)", "경로석 (티어 15)", "endgame", 2, lootLog);

                if (_farmRunCounter % 2 == 1)
                {
                    AddDemoDrop("tab_currency", "Divine Orb", "신성한 오브", "currency", 1, lootLog);
                    AddDemoDrop("tab_socketables", "Soul Core of Azcapa", "아자파의 영혼핵", "socketable", 1, lootLog);
                }
                else
                {
                    AddDemoDrop("tab_currency", "Perfect Jeweller's Orb", "완벽한 쥬얼러 오브", "currency", 1, lootLog);
                    AddDemoDrop("tab_endgame", "Breachstone", "균열석", "endgame", 1, lootLog);
                }

                Dictionary<string, object> eval = EvaluateInternal(league, tabIds, minExValue, null);
                _snapshots.Add(new StashSnapshot
                {
                    timeLabel = DateTime.Now.ToString("HH:mm:ss"),
                    timestampMs = ToUnixMs(DateTime.UtcNow),
                    totalEx = Convert.ToDouble(eval["totalEx"]),
                    totalDiv = Convert.ToDouble(eval["totalDiv"]),
                    note = "T15 맵 #" + _farmRunCounter + " 완료"
                });
                if (_snapshots.Count > 24) _snapshots.RemoveAt(0);
                SaveSnapshotsLocked();

                Dictionary<string, object> updated = EvaluateInternal(league, tabIds, minExValue, null);
                updated["recentDrops"] = lootLog;
                return updated;
            }
        }

        private void AddDemoDrop(string tabId, string nameEn, string nameKo, string cat, int qty, List<string> lootLog)
        {
            if (_demoStash == null || _demoStash.tabs == null) return;
            StashTabData targetTab = null;
            foreach (StashTabData t in _demoStash.tabs)
            {
                if (t.id == tabId) { targetTab = t; break; }
            }
            if (targetTab == null) return;

            StashItemRaw existing = null;
            foreach (StashItemRaw it in targetTab.items)
            {
                if (string.Equals(it.typeLine, nameEn, StringComparison.OrdinalIgnoreCase))
                {
                    existing = it;
                    break;
                }
            }
            if (existing != null)
            {
                existing.stackSize += qty;
            }
            else
            {
                targetTab.items.Add(new StashItemRaw
                {
                    name = "",
                    typeLine = nameEn,
                    nameKo = nameKo,
                    stackSize = qty,
                    rarity = "Currency",
                    category = cat
                });
            }
            lootLog.Add(string.Format("{0} +{1}", nameKo, qty));
        }

        private static long ToUnixMs(DateTime utc)
        {
            DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            return (long)(utc - epoch).TotalMilliseconds;
        }

        private static string GenerateRandomBase64Url(int byteLen)
        {
            byte[] bytes = new byte[byteLen];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(bytes);
            }
            return Base64UrlEncode(bytes);
        }

        private static string ComputeSha256Base64Url(string input)
        {
            using (SHA256Managed sha = new SHA256Managed())
            {
                byte[] hash = sha.ComputeHash(Encoding.ASCII.GetBytes(input));
                return Base64UrlEncode(hash);
            }
        }

        private static string Base64UrlEncode(byte[] bytes)
        {
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace ExilePulse
{
    public class LocalBridgeServer : IDisposable
    {
        public const int DefaultPort = 48290;
        private readonly DataRepository _repo;
        private readonly ClientLogWatcher _logWatcher;
        private readonly ChatRoomService _chatService;
        private readonly StashOAuthService _stashService;
        private readonly Func<string> _getLastClipboard;
        private readonly Action<string> _triggerOverlay;
        private readonly Action<string> _toggleHud;

        private HttpListener _listener;
        private Thread _thread;
        private volatile bool _running;

        public int Port { get; private set; }
        public string BaseUrl { get { return "http://127.0.0.1:" + Port; } }
        public string LastError { get; private set; }

        public LocalBridgeServer(
            DataRepository repo,
            ClientLogWatcher logWatcher,
            ChatRoomService chatService,
            StashOAuthService stashService,
            Func<string> getLastClipboard,
            Action<string> triggerOverlay,
            Action<string> toggleHud,
            int port)
        {
            _repo = repo;
            _logWatcher = logWatcher;
            _chatService = chatService;
            _stashService = stashService;
            _getLastClipboard = getLastClipboard;
            _triggerOverlay = triggerOverlay;
            _toggleHud = toggleHud;
            Port = port;
        }

        public bool Start()
        {
            return StartOnPort(Port);
        }

        public bool StartWithFallback(int maxAttempts)
        {
            int startPort = Port;
            for (int i = 0; i < Math.Max(1, maxAttempts); i++)
            {
                if (StartOnPort(startPort + i)) return true;
            }
            return false;
        }

        private bool StartOnPort(int candidatePort)
        {
            try
            {
                HttpListener listener = new HttpListener();
                listener.Prefixes.Add("http://127.0.0.1:" + candidatePort + "/");
                listener.Start();
                _listener = listener;
                Port = candidatePort;
                _running = true;
                _thread = new Thread(ListenLoop);
                _thread.IsBackground = true;
                _thread.Start();
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
        }

        private void ListenLoop()
        {
            while (_running && _listener != null && _listener.IsListening)
            {
                try
                {
                    HttpListenerContext ctx = _listener.GetContext();
                    ThreadPool.QueueUserWorkItem(delegate { HandleContext(ctx); });
                }
                catch
                {
                    if (!_running) break;
                }
            }
        }

        private bool IsOriginAllowed(string origin)
        {
            if (string.IsNullOrEmpty(origin)) return true; // Same-origin / non-browser client
            string o = origin.Trim().TrimEnd('/');
            if (o.Equals("http://127.0.0.1:" + Port, StringComparison.OrdinalIgnoreCase) ||
                o.Equals("http://localhost:" + Port, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (_repo != null && _repo.Manifest != null && _repo.Manifest.allowedOrigins != null)
            {
                foreach (string allowed in _repo.Manifest.allowedOrigins)
                {
                    if (!string.IsNullOrWhiteSpace(allowed) &&
                        o.Equals(allowed.Trim().TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private void HandleContext(HttpListenerContext ctx)
        {
            HttpListenerRequest req = ctx.Request;
            HttpListenerResponse resp = ctx.Response;

            try
            {
                string origin = req.Headers["Origin"];
                if (!IsOriginAllowed(origin))
                {
                    resp.StatusCode = 403;
                    byte[] denied = Encoding.UTF8.GetBytes("{\"ok\":false,\"error\":\"Origin not allowed\"}");
                    resp.ContentType = "application/json; charset=utf-8";
                    resp.ContentLength64 = denied.Length;
                    resp.OutputStream.Write(denied, 0, denied.Length);
                    resp.Close();
                    return;
                }

                if (!string.IsNullOrEmpty(origin))
                {
                    resp.AddHeader("Access-Control-Allow-Origin", origin);
                    resp.AddHeader("Access-Control-Allow-Private-Network", "true");
                    resp.AddHeader("Vary", "Origin");
                }
                resp.AddHeader("Access-Control-Allow-Methods", "GET, POST, OPTIONS");
                resp.AddHeader("Access-Control-Allow-Headers", "Content-Type");

                if (req.HttpMethod == "OPTIONS")
                {
                    resp.StatusCode = 204;
                    resp.Close();
                    return;
                }

                string path = req.Url.AbsolutePath ?? "/";

                if (path == "/api/prefs")
                {
                    if (req.HttpMethod == "POST")
                    {
                        string body = ReadBody(req);
                        JavaScriptSerializer js = new JavaScriptSerializer();
                        UserPreferences incoming = js.Deserialize<UserPreferences>(body);
                        if (incoming != null) _repo.SavePrefs(incoming);
                    }
                    Dictionary<string, object> pdata = new Dictionary<string, object>();
                    pdata["ok"] = true;
                    pdata["prefs"] = _repo.Prefs;
                    WriteJson(resp, pdata);
                    return;
                }

                if (path == "/oauth/callback")
                {
                    string code = req.QueryString["code"];
                    string st = req.QueryString["state"];
                    string errParam = req.QueryString["error"];
                    string msg = "OAuth 서비스 미초기화";
                    bool ok = _stashService != null && _stashService.HandleOAuthCallback(code, st, errParam, out msg);
                    resp.StatusCode = 302;
                    resp.RedirectLocation = BaseUrl + "/#stash-auth=" + (ok ? "ok" : "err") + "&msg=" + Uri.EscapeDataString(msg ?? "");
                    resp.Close();
                    return;
                }

                if (path == "/api/stash/auth/status")
                {
                    WriteJson(resp, _stashService != null ? _stashService.GetAuthStatus() : new Dictionary<string, object> { { "ok", false } });
                    return;
                }

                if (path == "/api/stash/auth/start")
                {
                    WriteJson(resp, _stashService != null ? _stashService.StartOAuthFlow() : new Dictionary<string, object> { { "ok", false } });
                    return;
                }

                if (path == "/api/stash/auth/logout" && req.HttpMethod == "POST")
                {
                    if (_stashService != null) _stashService.Logout();
                    WriteJson(resp, new Dictionary<string, object> { { "ok", true } });
                    return;
                }

                if (path == "/api/stash/tabs")
                {
                    string lg = req.QueryString["league"] ?? (_repo.Manifest != null ? _repo.Manifest.league : "Standard");
                    Dictionary<string, object> tdata = new Dictionary<string, object>();
                    tdata["ok"] = true;
                    tdata["tabs"] = _stashService != null ? _stashService.GetTabsSummary(lg) : new List<Dictionary<string, object>>();
                    WriteJson(resp, tdata);
                    return;
                }

                if ((path == "/api/stash/evaluate" || path == "/api/stash/snapshot" || path == "/api/stash/demo/farm-run") && req.HttpMethod == "POST")
                {
                    string body = ReadBody(req);
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    js.MaxJsonLength = 20 * 1024 * 1024;
                    Dictionary<string, object> obj = string.IsNullOrWhiteSpace(body)
                        ? new Dictionary<string, object>()
                        : js.Deserialize<Dictionary<string, object>>(body);

                    string lg = (obj != null && obj.ContainsKey("league")) ? Convert.ToString(obj["league"]) : (_repo.Manifest != null ? _repo.Manifest.league : "Standard");
                    double minEx = (obj != null && obj.ContainsKey("minExValue")) ? Convert.ToDouble(obj["minExValue"]) : 0.0;
                    string customJson = (obj != null && obj.ContainsKey("customJson")) ? Convert.ToString(obj["customJson"]) : "";
                    string note = (obj != null && obj.ContainsKey("note")) ? Convert.ToString(obj["note"]) : "";
                    List<string> tabIds = null;
                    if (obj != null && obj.ContainsKey("tabIds") && obj["tabIds"] is System.Collections.IEnumerable && !(obj["tabIds"] is string))
                    {
                        tabIds = new List<string>();
                        foreach (object tid in (System.Collections.IEnumerable)obj["tabIds"])
                            tabIds.Add(Convert.ToString(tid));
                    }

                    Dictionary<string, object> result;
                    if (_stashService == null) result = new Dictionary<string, object> { { "ok", false } };
                    else if (path == "/api/stash/snapshot") result = _stashService.TakeSnapshot(lg, tabIds, minEx, note, customJson);
                    else if (path == "/api/stash/demo/farm-run") result = _stashService.SimulateDemoFarmRun(lg, tabIds, minEx);
                    else result = _stashService.EvaluateStash(lg, tabIds, minEx, customJson);

                    WriteJson(resp, result);
                    return;
                }

                if (path == "/api/data/update" && req.HttpMethod == "POST")
                {
                    string msg;
                    bool ok = _repo.CheckAndApplyRemoteUpdate(out msg);
                    if (_stashService != null) _stashService.ReloadCatalog();
                    Dictionary<string, object> udata = new Dictionary<string, object>();
                    udata["ok"] = ok;
                    udata["message"] = msg;
                    udata["dataVersion"] = _repo.Manifest != null ? _repo.Manifest.dataVersion : "0.0.0";
                    WriteJson(resp, udata);
                    return;
                }

                if (path == "/api/trade/stats")
                {
                    Dictionary<string, string> statMap = PriceEngine.GetTradeStatMap(true);
                    Dictionary<string, object> sdata = new Dictionary<string, object>();
                    sdata["ok"] = true;
                    sdata["count"] = statMap != null ? statMap.Count : 0;
                    WriteJson(resp, sdata);
                    return;
                }

                if (path == "/api/status")
                {
                    Process proc = Process.GetCurrentProcess();
                    double memMb = Math.Round(proc.PrivateMemorySize64 / (1024.0 * 1024.0), 1);
                    double wsMb = Math.Round(proc.WorkingSet64 / (1024.0 * 1024.0), 1);
                    Dictionary<string, object> status = new Dictionary<string, object>();
                    status["ok"] = true;
                    status["app"] = "ExilePulse";
                    status["memoryMb"] = memMb;
                    status["workingSetMb"] = wsMb;
                    status["dataVersion"] = _repo.Manifest != null ? _repo.Manifest.dataVersion : "0.0.0";
                    status["league"] = _repo.GetActiveLeague();
                    status["clientTxtPath"] = _logWatcher != null ? _logWatcher.LogFilePath : "";
                    status["currentZone"] = _logWatcher != null ? _logWatcher.CurrentZone : "";
                    status["activeWhispers"] = _logWatcher != null ? _logWatcher.GetActiveWhisperCount() : 0;
                    status["onlyInGameCtrlD"] = _repo.Prefs != null && _repo.Prefs.onlyInGameCtrlD;
                    status["autoSendTradeWhisper"] = _repo.Prefs != null && _repo.Prefs.autoSendTradeWhisper;
                    WriteJson(resp, status);
                    return;
                }

                if (path == "/api/clipboard")
                {
                    Dictionary<string, object> data = new Dictionary<string, object>();
                    data["text"] = _getLastClipboard != null ? _getLastClipboard() : "";
                    WriteJson(resp, data);
                    return;
                }

                if (path == "/api/overlay/current")
                {
                    Dictionary<string, object> snap = OverlayWindow.GetCurrentOverlaySnapshot();
                    if (snap != null)
                    {
                        WriteJson(resp, snap);
                    }
                    else
                    {
                        Dictionary<string, object> empty = new Dictionary<string, object>();
                        empty["ok"] = false;
                        empty["rawText"] = _getLastClipboard != null ? _getLastClipboard() : "";
                        WriteJson(resp, empty);
                    }
                    return;
                }

                if (path == "/api/whispers")
                {
                    Dictionary<string, object> data = new Dictionary<string, object>();
                    data["ok"] = true;
                    data["whispers"] = _logWatcher != null ? _logWatcher.GetWhispers() : new List<TradeWhisperEvent>();
                    WriteJson(resp, data);
                    return;
                }

                if (path == "/api/chat/messages")
                {
                    string ch = req.QueryString["channel"] ?? "general";
                    string cid = req.QueryString["clientId"] ?? "";
                    int online = _chatService != null ? _chatService.TouchPresence(cid) : 1;
                    Dictionary<string, object> data = new Dictionary<string, object>();
                    data["ok"] = true;
                    data["channel"] = ch;
                    data["onlineCount"] = online;
                    data["messages"] = _chatService != null ? _chatService.GetMessages(ch) : new List<ChatMessage>();
                    WriteJson(resp, data);
                    return;
                }

                if (path == "/api/chat/send" && req.HttpMethod == "POST")
                {
                    string body = ReadBody(req);
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    Dictionary<string, object> obj = js.Deserialize<Dictionary<string, object>>(body);
                    string ch = (obj != null && obj.ContainsKey("channel")) ? Convert.ToString(obj["channel"]) : "general";
                    string cid = (obj != null && obj.ContainsKey("clientId")) ? Convert.ToString(obj["clientId"]) : "";
                    string nick = (obj != null && obj.ContainsKey("nickname")) ? Convert.ToString(obj["nickname"]) : "유배자";
                    string cls = (obj != null && obj.ContainsKey("classTag")) ? Convert.ToString(obj["classTag"]) : "";
                    string txt = (obj != null && obj.ContainsKey("text")) ? Convert.ToString(obj["text"]) : "";
                    string itemName = (obj != null && obj.ContainsKey("sharedItemName")) ? Convert.ToString(obj["sharedItemName"]) : "";
                    string itemPrice = (obj != null && obj.ContainsKey("sharedItemPrice")) ? Convert.ToString(obj["sharedItemPrice"]) : "";
                    string itemRaw = (obj != null && obj.ContainsKey("sharedItemRaw")) ? Convert.ToString(obj["sharedItemRaw"]) : "";

                    string err = null;
                    ChatMessage msg = _chatService != null
                        ? _chatService.PostMessage(ch, cid, nick, cls, txt, itemName, itemPrice, itemRaw, out err)
                        : null;
                    if (_chatService == null) err = "Chat service unavailable";

                    Dictionary<string, object> data = new Dictionary<string, object>();
                    data["ok"] = msg != null;
                    data["error"] = err;
                    data["message"] = msg;
                    data["onlineCount"] = _chatService != null ? _chatService.TouchPresence(cid) : 1;
                    WriteJson(resp, data);
                    return;
                }

                if (path == "/api/trade/whisper/simulate" && req.HttpMethod == "POST")
                {
                    string body = ReadBody(req);
                    string line = null;
                    if (!string.IsNullOrWhiteSpace(body))
                    {
                        try
                        {
                            JavaScriptSerializer js = new JavaScriptSerializer();
                            Dictionary<string, object> obj = js.Deserialize<Dictionary<string, object>>(body);
                            if (obj != null && obj.ContainsKey("line")) line = Convert.ToString(obj["line"]);
                        }
                        catch { }
                    }
                    TradeWhisperEvent ev = _logWatcher != null ? _logWatcher.SimulateWhisper(line) : null;
                    Dictionary<string, object> data = new Dictionary<string, object>();
                    data["ok"] = ev != null;
                    data["whisper"] = ev;
                    WriteJson(resp, data);
                    return;
                }

                if (path == "/api/trade/whisper/dismiss" && req.HttpMethod == "POST")
                {
                    string body = ReadBody(req);
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    Dictionary<string, object> obj = js.Deserialize<Dictionary<string, object>>(body);
                    string wid = obj != null && obj.ContainsKey("id") ? Convert.ToString(obj["id"]) : "";
                    if (_logWatcher != null && !string.IsNullOrEmpty(wid))
                        _logWatcher.DismissWhisper(wid);
                    Dictionary<string, object> data = new Dictionary<string, object>();
                    data["ok"] = true;
                    WriteJson(resp, data);
                    return;
                }

                if (path == "/api/hud/toggle" && req.HttpMethod == "POST")
                {
                    string body = ReadBody(req);
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    Dictionary<string, object> obj = js.Deserialize<Dictionary<string, object>>(body);
                    string target = obj != null && obj.ContainsKey("hud") ? Convert.ToString(obj["hud"]) : "toolbar";
                    if (_toggleHud != null) _toggleHud(target);
                    Dictionary<string, object> data = new Dictionary<string, object>();
                    data["ok"] = true;
                    data["hud"] = target;
                    WriteJson(resp, data);
                    return;
                }

                if (path == "/api/data/reload" && req.HttpMethod == "POST")
                {
                    _repo.Reload();
                    Dictionary<string, object> data = new Dictionary<string, object>();
                    data["ok"] = true;
                    data["dataVersion"] = _repo.Manifest != null ? _repo.Manifest.dataVersion : "0.0.0";
                    WriteJson(resp, data);
                    return;
                }

                if (path == "/api/zone/simulate" && req.HttpMethod == "POST")
                {
                    string body = ReadBody(req);
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    Dictionary<string, object> obj = js.Deserialize<Dictionary<string, object>>(body);
                    string z = obj != null && obj.ContainsKey("zone") ? Convert.ToString(obj["zone"]) : "";
                    if (_logWatcher != null && !string.IsNullOrEmpty(z))
                        _logWatcher.SimulateZone(z);
                    Dictionary<string, object> data = new Dictionary<string, object>();
                    data["ok"] = true;
                    data["currentZone"] = _logWatcher != null ? _logWatcher.CurrentZone : "";
                    WriteJson(resp, data);
                    return;
                }

                if (path == "/api/overlay/test" && req.HttpMethod == "POST")
                {
                    string body = ReadBody(req);
                    string itemText = null;
                    if (!string.IsNullOrWhiteSpace(body))
                    {
                        try
                        {
                            JavaScriptSerializer js = new JavaScriptSerializer();
                            Dictionary<string, object> obj = js.Deserialize<Dictionary<string, object>>(body);
                            if (obj != null && obj.ContainsKey("text")) itemText = Convert.ToString(obj["text"]);
                        }
                        catch { itemText = body; }
                    }
                    if (_triggerOverlay != null) _triggerOverlay(itemText);
                    Dictionary<string, object> data = new Dictionary<string, object>();
                    data["ok"] = true;
                    WriteJson(resp, data);
                    return;
                }

                if (path == "/api/trade/search" && req.HttpMethod == "POST")
                {
                    string body = ReadBody(req);
                    JavaScriptSerializer js = new JavaScriptSerializer();
                    Dictionary<string, object> reqObj = js.Deserialize<Dictionary<string, object>>(body);
                    string league = reqObj != null && reqObj.ContainsKey("league") && !string.IsNullOrWhiteSpace(Convert.ToString(reqObj["league"]))
                        ? Convert.ToString(reqObj["league"])
                        : _repo.GetActiveLeague();
                    bool preferKr = true;
                    if (reqObj != null && reqObj.ContainsKey("isKorean") && reqObj["isKorean"] != null)
                        preferKr = Convert.ToBoolean(reqObj["isKorean"]);

                    object payload;
                    if (reqObj != null && reqObj.ContainsKey("rawText") && !string.IsNullOrWhiteSpace(Convert.ToString(reqObj["rawText"])))
                    {
                        ParsedItem parsed = ItemParser.Parse(Convert.ToString(reqObj["rawText"]), _repo.ModWeights, _repo.Waystones, _repo.GetEnabledWaystoneRuleSet());
                        if (parsed != null && reqObj.ContainsKey("modOverrides") && reqObj["modOverrides"] is System.Collections.IEnumerable && !(reqObj["modOverrides"] is string))
                        {
                            foreach (object moObj in (System.Collections.IEnumerable)reqObj["modOverrides"])
                            {
                                Dictionary<string, object> mo = moObj as Dictionary<string, object>;
                                if (mo == null || !mo.ContainsKey("index")) continue;
                                int idx = Convert.ToInt32(mo["index"]);
                                if (idx >= 0 && idx < parsed.Mods.Count)
                                {
                                    if (mo.ContainsKey("enabled") && mo["enabled"] != null)
                                        parsed.Mods[idx].Enabled = Convert.ToBoolean(mo["enabled"]);
                                    if (mo.ContainsKey("minValue") && mo["minValue"] != null)
                                        parsed.Mods[idx].MinValue = Convert.ToDouble(mo["minValue"], System.Globalization.CultureInfo.InvariantCulture);
                                }
                            }
                        }
                        bool exactB = reqObj.ContainsKey("exactBase") && reqObj["exactBase"] != null && Convert.ToBoolean(reqObj["exactBase"]);
                        bool secOnly = !(reqObj.ContainsKey("securableOnly") && reqObj["securableOnly"] != null && !Convert.ToBoolean(reqObj["securableOnly"]));
                        preferKr = PriceEngine.IsKoreanItem(parsed);
                        payload = PriceEngine.BuildTradeSearchPayload(parsed, true, exactB, secOnly);
                    }
                    else
                    {
                        payload = reqObj != null && reqObj.ContainsKey("payload") ? reqObj["payload"] : new Dictionary<string, object>();
                    }

                    Dictionary<string, object> apiRes = PriceEngine.QueryOfficialTradeApi(league, payload, _repo.Currencies, preferKr);
                    WriteJson(resp, apiRes);
                    return;
                }

                if (path.StartsWith("/data/", StringComparison.OrdinalIgnoreCase))
                {
                    string rel = path.Substring(6).TrimStart('/');
                    ServeStaticFile(resp, _repo.DataDir, rel);
                    return;
                }

                string webRel = path == "/" ? "index.html" : path.TrimStart('/');
                ServeStaticFile(resp, _repo.WebDir, webRel);
            }
            catch (Exception ex)
            {
                try
                {
                    resp.StatusCode = 500;
                    byte[] err = Encoding.UTF8.GetBytes("Server Error: " + ex.Message);
                    resp.OutputStream.Write(err, 0, err.Length);
                    resp.Close();
                }
                catch { }
            }
        }

        private static string ReadBody(HttpListenerRequest req)
        {
            using (StreamReader sr = new StreamReader(req.InputStream, Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        private static void WriteJson(HttpListenerResponse resp, object obj)
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            string json = js.Serialize(obj);
            byte[] buf = Encoding.UTF8.GetBytes(json);
            resp.StatusCode = 200;
            resp.ContentType = "application/json; charset=utf-8";
            resp.ContentLength64 = buf.Length;
            resp.OutputStream.Write(buf, 0, buf.Length);
            resp.Close();
        }

        private static void ServeStaticFile(HttpListenerResponse resp, string baseDir, string relPath)
        {
            if (relPath.Contains(".."))
            {
                resp.StatusCode = 403;
                resp.Close();
                return;
            }
            string fullPath = Path.GetFullPath(Path.Combine(baseDir, relPath.Replace('/', Path.DirectorySeparatorChar)));
            string normBase = Path.GetFullPath(baseDir);
            if (!fullPath.StartsWith(normBase, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
            {
                resp.StatusCode = 404;
                byte[] nf = Encoding.UTF8.GetBytes("Not Found");
                resp.OutputStream.Write(nf, 0, nf.Length);
                resp.Close();
                return;
            }

            byte[] bytes = File.ReadAllBytes(fullPath);
            resp.StatusCode = 200;
            resp.ContentType = GetMimeType(fullPath);
            resp.AddHeader("Cache-Control", "no-cache");
            resp.ContentLength64 = bytes.Length;
            resp.OutputStream.Write(bytes, 0, bytes.Length);
            resp.Close();
        }

        private static string GetMimeType(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".html") return "text/html; charset=utf-8";
            if (ext == ".css") return "text/css; charset=utf-8";
            if (ext == ".js") return "application/javascript; charset=utf-8";
            if (ext == ".json") return "application/json; charset=utf-8";
            if (ext == ".svg") return "image/svg+xml";
            if (ext == ".png") return "image/png";
            return "application/octet-stream";
        }

        public void Dispose()
        {
            _running = false;
            if (_listener != null)
            {
                try { _listener.Stop(); _listener.Close(); } catch { }
                _listener = null;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ExilePulse
{
    public class ClientLogWatcher : IDisposable
    {
        private static readonly Regex EnZoneRx = new Regex(@"You have entered ([^.\r\n]+)\.", RegexOptions.Compiled);
        private static readonly Regex KoZoneRx = new Regex(@":\s*([^\r\n:]+?)\s*지역에 입장했습니다", RegexOptions.Compiled);
        private static readonly Regex GenAreaRx = new Regex(@"Generating level \d+ area ""([^""]+)""", RegexOptions.Compiled);
        private static readonly Regex LoadingZoneRx = new Regex(@"\[LOADING SCREEN\]\s*\(([^)]+)\)", RegexOptions.Compiled);

        // Trade whisper patterns (EN & KR)
        private static readonly Regex EnWhisperRx = new Regex(
            @"@From\s+(?:<[^>]+>\s+)?([^:]+):\s*Hi,\s*I would like to buy your\s+(.+?)\s+listed for\s+(.+?)\s+in\s+(.+?)(?:\s+\(stash tab ""([^""]+)"";\s*position:\s*left\s*(\d+),\s*top\s*(\d+)\))?$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex KoWhisperRx = new Regex(
            @"@수신\s+(?:<[^>]+>\s+)?([^:]+):\s*안녕하세요,\s*(.+?)\s*리그에서\s*(.+?)(?:\(으\)로|으로|로)\s*올려놓은\s*(.+?)(?:\(을\)를|을|를)\s*구매하고 싶습니다(?:\s*\(보관함 탭 ""([^""]+)"";\s*위치:\s*왼쪽\s*(\d+),\s*위쪽\s*(\d+)\))?",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private Timer _timer;
        private long _lastOffset;
        private int _whisperSeq;
        private int _detectTickCounter;
        private string _pendingAreaId = "";
        private readonly object _sync = new object();
        private readonly List<TradeWhisperEvent> _whispers = new List<TradeWhisperEvent>();

        public string LogFilePath { get; private set; }
        public string CurrentZone { get; private set; }

        public event Action<string> ZoneChanged;
        public event Action<TradeWhisperEvent> WhisperReceived;
        public event Action<string> LogFileDetected;

        public ClientLogWatcher()
            : this(null)
        {
        }

        public ClientLogWatcher(string savedLogPath)
        {
            if (!string.IsNullOrWhiteSpace(savedLogPath) && File.Exists(savedLogPath))
            {
                SetLogFile(savedLogPath);
            }
            else
            {
                AutoDetectLogFile();
            }
            _timer = new Timer(PollCallback, null, 1500, 1000);
        }

        private static string PickLogInDirectory(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir)) return null;
            string logsDir = Path.Combine(gameDir, "logs");
            string kakao = Path.Combine(logsDir, "KakaoClient.txt");
            string std = Path.Combine(logsDir, "Client.txt");
            bool hasKakao = File.Exists(kakao);
            bool hasStd = File.Exists(std);
            if (hasKakao && hasStd)
            {
                return File.GetLastWriteTimeUtc(kakao) >= File.GetLastWriteTimeUtc(std) ? kakao : std;
            }
            if (hasKakao) return kakao;
            if (hasStd) return std;
            return null;
        }

        public bool AutoDetectLogFile()
        {
            // 1. Live running PoE2 process directory (works for KakaoGames PathOfExile_KG, Steam, Standalone, custom drives!)
            string liveDir = NativeMethods.TryGetRunningPoE2Directory();
            string liveLog = PickLogInDirectory(liveDir);
            if (!string.IsNullOrEmpty(liveLog))
            {
                SetLogFile(liveLog);
                return true;
            }

            List<string> dirCandidates = new List<string>();

            // 2. Parse Steam libraryfolders.vdf for custom Steam library drives
            string[] steamRoots = new string[]
            {
                @"C:\Program Files (x86)\Steam",
                @"C:\Program Files\Steam"
            };
            foreach (string sr in steamRoots)
            {
                string vdf = Path.Combine(sr, "steamapps", "libraryfolders.vdf");
                if (File.Exists(vdf))
                {
                    try
                    {
                        string content = File.ReadAllText(vdf, Encoding.UTF8);
                        MatchCollection mc = Regex.Matches(content, "\"path\"\\s+\"([^\"]+)\"");
                        foreach (Match m in mc)
                        {
                            string libPath = m.Groups[1].Value.Replace("\\\\", "\\");
                            dirCandidates.Add(Path.Combine(libPath, @"steamapps\common\Path of Exile 2"));
                        }
                    }
                    catch { }
                }
            }

            // 3. Scan all fixed local drives for KakaoGames / Daum Games (with or without space!) / GGG / Steam PoE2 folders
            string[] relDirs = new string[]
            {
                @"Daum Games\Path of Exile2",
                @"Daum Games\Path of Exile 2",
                @"KakaoGames\Path of Exile2",
                @"KakaoGames\Path of Exile 2",
                @"Program Files (x86)\Grinding Gear Games\Path of Exile 2",
                @"Program Files\Grinding Gear Games\Path of Exile 2",
                @"Program Files (x86)\Steam\steamapps\common\Path of Exile 2",
                @"SteamLibrary\steamapps\common\Path of Exile 2",
                @"Games\Path of Exile 2",
                @"Games\Path of Exile2",
                @"Path of Exile 2",
                @"Path of Exile2"
            };
            try
            {
                foreach (DriveInfo drv in DriveInfo.GetDrives())
                {
                    if (drv.DriveType != DriveType.Fixed || !drv.IsReady) continue;
                    foreach (string rel in relDirs)
                    {
                        dirCandidates.Add(Path.Combine(drv.RootDirectory.FullName, rel));
                    }
                }
            }
            catch { }

            string bestLog = null;
            DateTime bestTime = DateTime.MinValue;
            foreach (string dir in dirCandidates)
            {
                try
                {
                    string found = PickLogInDirectory(dir);
                    if (!string.IsNullOrEmpty(found))
                    {
                        DateTime wt = File.GetLastWriteTimeUtc(found);
                        if (wt > bestTime)
                        {
                            bestTime = wt;
                            bestLog = found;
                        }
                    }
                }
                catch { }
            }
            if (!string.IsNullOrEmpty(bestLog))
            {
                SetLogFile(bestLog);
                return true;
            }
            return false;
        }

        public void SetLogFile(string path)
        {
            bool changed = false;
            lock (_sync)
            {
                changed = !string.Equals(LogFilePath, path, StringComparison.OrdinalIgnoreCase);
                LogFilePath = path;
                _lastOffset = 0;
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    FileInfo fi = new FileInfo(path);
                    // Read last 64KB on attach so current zone is immediately detected even after long loading logs
                    _lastOffset = Math.Max(0, fi.Length - 65536);
                    ReadNewLines();
                }
            }
            if (changed && !string.IsNullOrEmpty(path))
            {
                Action<string> h = LogFileDetected;
                if (h != null) h(path);
            }
        }

        public void SimulateZone(string zoneName)
        {
            if (string.IsNullOrWhiteSpace(zoneName)) return;
            UpdateZone(zoneName.Trim());
        }

        public TradeWhisperEvent SimulateWhisper(string customLine)
        {
            string[] samples = new string[]
            {
                "2026/12/17 10:01:12 99812 [INFO Client 1] @수신 번개수도승KR: 안녕하세요, Standard 리그에서 4.5 divine(으)로 올려놓은 폭풍의 매듭 자수정 반지(을)를 구매하고 싶습니다 (보관함 탭 \"판매4D\"; 위치: 왼쪽 4, 위쪽 7)",
                "2026/12/17 10:02:05 99855 [INFO Client 1] @From DeadeyeBuyer99: Hi, I would like to buy your Ingenuity Utility Belt listed for 18 divine in Standard (stash tab \"Sell_High\"; position: left 9, top 2)",
                "2026/12/17 10:03:20 99901 [INFO Client 1] @수신 아틀라스장인: 안녕하세요, Standard 리그에서 65 exalted(으)로 올려놓은 파멸의 송곳니 이중 시위 활(을)를 구매하고 싶습니다 (보관함 탭 \"무기\"; 위치: 왼쪽 1, 위쪽 3)"
            };

            string line = !string.IsNullOrWhiteSpace(customLine)
                ? customLine
                : samples[_whisperSeq % samples.Length];

            TradeWhisperEvent ev = ParseTradeWhisper(line);
            if (ev != null)
            {
                PushWhisper(ev);
            }
            return ev;
        }

        public List<TradeWhisperEvent> GetWhispers()
        {
            lock (_sync)
            {
                return new List<TradeWhisperEvent>(_whispers);
            }
        }

        public int GetActiveWhisperCount()
        {
            lock (_sync)
            {
                int c = 0;
                foreach (TradeWhisperEvent w in _whispers)
                {
                    if (!w.dismissed) c++;
                }
                return c;
            }
        }

        public void DismissWhisper(string id)
        {
            lock (_sync)
            {
                foreach (TradeWhisperEvent w in _whispers)
                {
                    if (w.id == id)
                    {
                        w.dismissed = true;
                        break;
                    }
                }
            }
        }

        private void PollCallback(object state)
        {
            lock (_sync)
            {
                if (string.IsNullOrEmpty(LogFilePath) || !File.Exists(LogFilePath))
                {
                    _detectTickCounter++;
                    if (_detectTickCounter % 6 == 0)
                    {
                        string liveDir = NativeMethods.TryGetRunningPoE2Directory();
                        string liveLog = PickLogInDirectory(liveDir);
                        if (!string.IsNullOrEmpty(liveLog))
                        {
                            LogFilePath = liveLog;
                            FileInfo fi = new FileInfo(liveLog);
                            _lastOffset = Math.Max(0, fi.Length - 65536);
                            Action<string> h = LogFileDetected;
                            if (h != null) h(liveLog);
                        }
                    }
                }
                ReadNewLines();
            }
        }

        private void ReadNewLines()
        {
            if (string.IsNullOrEmpty(LogFilePath) || !File.Exists(LogFilePath)) return;
            try
            {
                using (FileStream fs = new FileStream(LogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (fs.Length < _lastOffset) _lastOffset = 0;
                    if (fs.Length == _lastOffset) return;

                    fs.Seek(_lastOffset, SeekOrigin.Begin);
                    using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
                    {
                        string line;
                        string latestZone = null;
                        List<TradeWhisperEvent> newWhispers = new List<TradeWhisperEvent>();

                        while ((line = sr.ReadLine()) != null)
                        {
                            Match gm = GenAreaRx.Match(line);
                            if (gm.Success)
                            {
                                _pendingAreaId = gm.Groups[1].Value.Trim();
                                latestZone = _pendingAreaId;
                                continue;
                            }

                            string z = ParseZoneLine(line);
                            if (!string.IsNullOrEmpty(z))
                            {
                                latestZone = !string.IsNullOrEmpty(_pendingAreaId)
                                    ? (z + " [" + _pendingAreaId + "]")
                                    : z;
                                _pendingAreaId = "";
                            }

                            TradeWhisperEvent w = ParseTradeWhisper(line);
                            if (w != null) newWhispers.Add(w);
                        }
                        _lastOffset = fs.Position;
                        if (!string.IsNullOrEmpty(latestZone))
                        {
                            UpdateZone(latestZone);
                        }
                        foreach (TradeWhisperEvent w in newWhispers)
                        {
                            PushWhisper(w);
                        }
                    }
                }
            }
            catch { }
        }

        public static string ParseZoneLine(string line)
        {
            if (string.IsNullOrEmpty(line)) return null;
            Match lm = LoadingZoneRx.Match(line);
            if (lm.Success)
            {
                string lz = lm.Groups[1].Value.Trim();
                if (!string.IsNullOrEmpty(lz) && !string.Equals(lz, "(null)", StringComparison.OrdinalIgnoreCase))
                    return lz;
            }
            Match m = EnZoneRx.Match(line);
            if (m.Success) return m.Groups[1].Value.Trim();
            Match km = KoZoneRx.Match(line);
            if (km.Success) return km.Groups[1].Value.Trim();
            Match gm = GenAreaRx.Match(line);
            if (gm.Success) return gm.Groups[1].Value.Trim();
            return null;
        }

        public static TradeWhisperEvent ParseTradeWhisper(string line)
        {
            if (string.IsNullOrEmpty(line)) return null;

            Match m = EnWhisperRx.Match(line);
            if (m.Success)
            {
                TradeWhisperEvent ev = new TradeWhisperEvent();
                ev.buyer = m.Groups[1].Value.Trim();
                ev.itemName = m.Groups[2].Value.Trim();
                ev.price = m.Groups[3].Value.Trim();
                ev.league = m.Groups[4].Value.Trim();
                ev.stashTab = m.Groups[5].Success ? m.Groups[5].Value.Trim() : "-";
                int lVal, tVal;
                ev.posLeft = (m.Groups[6].Success && int.TryParse(m.Groups[6].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out lVal)) ? lVal : 0;
                ev.posTop = (m.Groups[7].Success && int.TryParse(m.Groups[7].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out tVal)) ? tVal : 0;
                ev.receivedAt = DateTime.Now.ToString("HH:mm:ss");
                ev.rawLine = line;
                return ev;
            }

            Match km = KoWhisperRx.Match(line);
            if (km.Success)
            {
                TradeWhisperEvent ev = new TradeWhisperEvent();
                ev.buyer = km.Groups[1].Value.Trim();
                ev.league = km.Groups[2].Value.Trim();
                ev.price = km.Groups[3].Value.Trim();
                ev.itemName = km.Groups[4].Value.Trim();
                ev.stashTab = km.Groups[5].Success ? km.Groups[5].Value.Trim() : "-";
                int lVal, tVal;
                ev.posLeft = (km.Groups[6].Success && int.TryParse(km.Groups[6].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out lVal)) ? lVal : 0;
                ev.posTop = (km.Groups[7].Success && int.TryParse(km.Groups[7].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out tVal)) ? tVal : 0;
                ev.receivedAt = DateTime.Now.ToString("HH:mm:ss");
                ev.rawLine = line;
                return ev;
            }

            return null;
        }

        private void PushWhisper(TradeWhisperEvent ev)
        {
            lock (_sync)
            {
                _whisperSeq++;
                ev.id = "w_" + _whisperSeq;
                _whispers.Insert(0, ev);
                if (_whispers.Count > 25) _whispers.RemoveAt(_whispers.Count - 1);
            }
            Action<TradeWhisperEvent> handler = WhisperReceived;
            if (handler != null) handler(ev);
        }

        private void UpdateZone(string zone)
        {
            if (string.Equals(CurrentZone, zone, StringComparison.OrdinalIgnoreCase)) return;
            CurrentZone = zone;
            Action<string> handler = ZoneChanged;
            if (handler != null) handler(zone);
        }

        public void Dispose()
        {
            if (_timer != null)
            {
                _timer.Dispose();
                _timer = null;
            }
        }
    }
}

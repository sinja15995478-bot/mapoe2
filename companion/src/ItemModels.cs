using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace ExilePulse
{
    public class ManifestData
    {
        public string appName { get; set; }
        public string game { get; set; }
        public string dataVersion { get; set; }
        public string league { get; set; }
        public string tradeRealm { get; set; }
        public string oauthClientId { get; set; }
        public string oauthScopes { get; set; }
        public string remoteBaseUrl { get; set; }
        public string publicWebUrl { get; set; }
        public string downloadUrl { get; set; }
        public string chatServerUrl { get; set; }
        public List<string> allowedOrigins { get; set; }
        public string updatedAt { get; set; }

        public ManifestData()
        {
            allowedOrigins = new List<string>();
        }
    }

    public class SavedWindowRect
    {
        public double left { get; set; }
        public double top { get; set; }
        public double width { get; set; }
        public double height { get; set; }
    }

    public class UserPreferences
    {
        public bool onlyInGameCtrlD { get; set; }
        public bool autoSendTradeWhisper { get; set; }
        public string selectedLeague { get; set; }
        public string clientTxtPath { get; set; }
        public List<string> enabledWaystoneRuleIds { get; set; }
        public List<string> mutedUsers { get; set; }
        public Dictionary<string, SavedWindowRect> windowLayouts { get; set; }

        public UserPreferences()
        {
            onlyInGameCtrlD = true;
            autoSendTradeWhisper = false;
            selectedLeague = "";
            clientTxtPath = "";
            enabledWaystoneRuleIds = new List<string>();
            mutedUsers = new List<string>();
            windowLayouts = new Dictionary<string, SavedWindowRect>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public class CurrencyRate
    {
        public string id { get; set; }
        public string nameKo { get; set; }
        public string nameEn { get; set; }
        public string shortName { get; set; }
        public double exaltedValue { get; set; }
    }

    public class UniqueBaseline
    {
        public string nameKo { get; set; }
        public double baseEx { get; set; }
        public string keyStat { get; set; }
        public double minKey { get; set; }
        public double maxKey { get; set; }
        public double exponent { get; set; }
    }

    public class CurrenciesData
    {
        public string baseCurrency { get; set; }
        public double divineToExalted { get; set; }
        public List<CurrencyRate> rates { get; set; }
        public Dictionary<string, UniqueBaseline> uniqueBaselines { get; set; }

        public CurrenciesData()
        {
            divineToExalted = 145.0;
            rates = new List<CurrencyRate>();
            uniqueBaselines = new Dictionary<string, UniqueBaseline>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public class ModRule
    {
        public string id { get; set; }
        public string label { get; set; }
        public string category { get; set; }
        public string affixType { get; set; }
        public List<double> tiers { get; set; }
        public bool autoSelect { get; set; }
        public List<string> patterns { get; set; }
        public double refValue { get; set; }
        public double maxCap { get; set; }
        public double baseWeight { get; set; }
        public double curve { get; set; }
        public string tradeStatId { get; set; }

        public ModRule()
        {
            patterns = new List<string>();
            tiers = new List<double>();
            affixType = "suffix";
            refValue = 50;
            maxCap = 200;
            baseWeight = 4;
            curve = 1.2;
        }
    }

    public class ModWeightsData
    {
        public string version { get; set; }
        public List<ModRule> rules { get; set; }

        public ModWeightsData()
        {
            rules = new List<ModRule>();
        }
    }

    public class WaystoneRule
    {
        public string id { get; set; }
        public string name { get; set; }
        public string severity { get; set; }
        public bool defaultEnabled { get; set; }
        public string reason { get; set; }
        public List<string> patterns { get; set; }

        public WaystoneRule()
        {
            patterns = new List<string>();
        }
    }

    public class WaystoneData
    {
        public string version { get; set; }
        public List<WaystoneRule> rules { get; set; }

        public WaystoneData()
        {
            rules = new List<WaystoneRule>();
        }
    }

    public class CheatItem
    {
        public string tag { get; set; }
        public string level { get; set; }
        public string text { get; set; }
    }

    public class CheatSection
    {
        public string id { get; set; }
        public string title { get; set; }
        public string badge { get; set; }
        public List<CheatItem> items { get; set; }

        public CheatSection()
        {
            items = new List<CheatItem>();
        }
    }

    public class CheatSheetData
    {
        public string version { get; set; }
        public List<CheatSection> sections { get; set; }

        public CheatSheetData()
        {
            sections = new List<CheatSection>();
        }
    }

    public class ActStep
    {
        public string id { get; set; }
        public string zoneKo { get; set; }
        public string zoneEn { get; set; }
        public List<string> logMatchers { get; set; }
        public string objective { get; set; }
        public string tip { get; set; }
        public string permanentBonus { get; set; }
        public bool isPermanent { get; set; }
        public int actNumber { get; set; }
        public string actTitle { get; set; }

        public ActStep()
        {
            logMatchers = new List<string>();
        }
    }

    public class ActGroup
    {
        public int actNumber { get; set; }
        public string title { get; set; }
        public List<ActStep> steps { get; set; }

        public ActGroup()
        {
            steps = new List<ActStep>();
        }
    }

    public class ActsData
    {
        public string version { get; set; }
        public List<ActGroup> acts { get; set; }

        public ActsData()
        {
            acts = new List<ActGroup>();
        }
    }

    public class StashSearchPreset
    {
        public string id { get; set; }
        public string label { get; set; }
        public string category { get; set; }
        public string regex { get; set; }
    }

    public class QuickCommandPreset
    {
        public string id { get; set; }
        public string label { get; set; }
        public string hotkey { get; set; }
        public string command { get; set; }
        public string color { get; set; }
    }

    public class OverlayPresetsData
    {
        public string version { get; set; }
        public List<StashSearchPreset> presets { get; set; }
        public List<QuickCommandPreset> commands { get; set; }

        public OverlayPresetsData()
        {
            presets = new List<StashSearchPreset>();
            commands = new List<QuickCommandPreset>();
        }
    }

    public class SampleItemData
    {
        public string id { get; set; }
        public string title { get; set; }
        public string text { get; set; }
    }

    public class TradeWhisperEvent
    {
        public string id { get; set; }
        public string buyer { get; set; }
        public string itemName { get; set; }
        public string price { get; set; }
        public string league { get; set; }
        public string stashTab { get; set; }
        public int posLeft { get; set; }
        public int posTop { get; set; }
        public string receivedAt { get; set; }
        public string rawLine { get; set; }
        public bool dismissed { get; set; }
    }

    public class ParsedMod
    {
        public string Uid { get; set; }
        public string Text { get; set; }
        public bool IsImplicit { get; set; }
        public bool IsFractured { get; set; }
        public bool IsDesecrated { get; set; }
        public bool IsRuneMod { get; set; }
        public string RuleId { get; set; }
        public string RuleLabel { get; set; }
        public string Category { get; set; }
        public string AffixType { get; set; }
        public string TierLabel { get; set; }
        public string DangerLevel { get; set; }
        public string DangerReason { get; set; }
        public string TradeStatId { get; set; }
        public double RefValue { get; set; }
        public double BaseWeight { get; set; }
        public double Curve { get; set; }
        public double OriginalValue { get; set; }
        public double MinValue { get; set; }
        public double? MaxValue { get; set; }
        public double RollMin { get; set; }
        public double RollMax { get; set; }
        public double SliderMin { get; set; }
        public double SliderMax { get; set; }
        public bool HasNumericValue { get; set; }
        public bool Enabled { get; set; }
    }

    public class ParsedItem
    {
        public string RawText { get; set; }
        public string ItemClass { get; set; }
        public string Rarity { get; set; }
        public string Name { get; set; }
        public string BaseType { get; set; }
        public int ItemLevel { get; set; }
        public int Quality { get; set; }
        public int StackSize { get; set; }
        public int RuneSockets { get; set; }
        public bool Corrupted { get; set; }
        public bool Fractured { get; set; }
        public bool Desecrated { get; set; }
        public bool Mirrored { get; set; }
        public int Dps { get; set; }
        public int PhysDps { get; set; }
        public double Aps { get; set; }
        public int EnergyShield { get; set; }
        public int Armour { get; set; }
        public int Evasion { get; set; }

        // Crafting slot analysis
        public int PrefixCount { get; set; }
        public int SuffixCount { get; set; }
        public string CraftingHint { get; set; }

        // Waystone danger analysis
        public bool IsWaystone { get; set; }
        public int WaystoneTier { get; set; }
        public int WaystoneDropPct { get; set; }
        public int FatalDangerCount { get; set; }
        public int WarnDangerCount { get; set; }

        public List<ParsedMod> Mods { get; set; }

        public ParsedItem()
        {
            Rarity = "Rare";
            StackSize = 1;
            Mods = new List<ParsedMod>();
        }
    }

    public class TradeSearchOptions
    {
        public TradeSearchOptions()
        {
            InstantBuyoutOnly = true;
        }

        public bool ExactBase { get; set; }
        public bool InstantBuyoutOnly { get; set; }
        public string CurrencyFilter { get; set; } // "", "exalted", "chaos", "divine"
        public string RarityOverride { get; set; } // "", "any", "nonunique", "unique", "rare"
        public int? MinIlvl { get; set; }
        public int? MaxIlvl { get; set; }
        public int? MinQuality { get; set; }
        public int? MinRuneSockets { get; set; }
        public int? MinArmour { get; set; }
        public int? MinEvasion { get; set; }
        public int? MinEnergyShield { get; set; }
        public int? MinDps { get; set; }
        public bool? Corrupted { get; set; }
        public bool? Fractured { get; set; }
        public bool? Desecrated { get; set; }
        public bool? Mirrored { get; set; }
        public bool UsePseudoManualControl { get; set; }
        public bool UsePseudoEleRes { get; set; }
        public double MinPseudoEleRes { get; set; }
        public bool UsePseudoLife { get; set; }
        public double MinPseudoLife { get; set; }
    }

    public class PriceListing
    {
        public double PriceEx { get; set; }
        public string PriceText { get; set; }
        public string PriceSub { get; set; }
        public string Summary { get; set; }
        public string ListedAt { get; set; }
        public string Seller { get; set; }
    }

    public class PriceEvaluation
    {
        public double EstimatedEx { get; set; }
        public double LowEx { get; set; }
        public double HighEx { get; set; }
        public string PrimaryText { get; set; }
        public string SecondaryText { get; set; }
        public string RangeText { get; set; }
        public int Confidence { get; set; }
        public Dictionary<string, double> ModContributions { get; set; }
        public List<PriceListing> Listings { get; set; }

        public PriceEvaluation()
        {
            ModContributions = new Dictionary<string, double>();
            Listings = new List<PriceListing>();
        }
    }

    public class DataRepository
    {
        public string RootDir { get; private set; }
        public string DataDir { get; private set; }
        public string WebDir { get; private set; }

        public ManifestData Manifest { get; private set; }
        public CurrenciesData Currencies { get; private set; }
        public ModWeightsData ModWeights { get; private set; }
        public WaystoneData Waystones { get; private set; }
        public CheatSheetData CheatSheet { get; private set; }
        public ActsData Acts { get; private set; }
        public List<ActStep> FlatActSteps { get; private set; }
        public List<SampleItemData> Samples { get; private set; }
        public OverlayPresetsData OverlayPresets { get; private set; }
        public Dictionary<string, double> CatalogPrices { get; private set; }
        public UserPreferences Prefs { get; private set; }

        private string PrefsPath { get { return Path.Combine(DataDir, "user_prefs.json"); } }

        public DataRepository(string rootDir)
        {
            RootDir = rootDir;
            DataDir = Path.Combine(rootDir, "data");
            WebDir = Path.Combine(rootDir, "web");
            FlatActSteps = new List<ActStep>();
            Samples = new List<SampleItemData>();
            Prefs = new UserPreferences();
            Reload();
        }

        public void Reload()
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = 10 * 1024 * 1024;

            Manifest = LoadJson<ManifestData>(js, Path.Combine(DataDir, "manifest.json")) ?? new ManifestData { dataVersion = "0.0.0", league = "Standard" };
            Currencies = LoadJson<CurrenciesData>(js, Path.Combine(DataDir, "currencies.json")) ?? new CurrenciesData();
            ModWeights = LoadJson<ModWeightsData>(js, Path.Combine(DataDir, "mod_weights.json")) ?? new ModWeightsData();
            Waystones = LoadJson<WaystoneData>(js, Path.Combine(DataDir, "waystone_mods.json")) ?? new WaystoneData();
            CheatSheet = LoadJson<CheatSheetData>(js, Path.Combine(DataDir, "cheatsheet_poe2.json")) ?? new CheatSheetData();
            Acts = LoadJson<ActsData>(js, Path.Combine(DataDir, "acts_poe2.json")) ?? new ActsData();
            Samples = LoadJson<List<SampleItemData>>(js, Path.Combine(DataDir, "sample_items.json")) ?? new List<SampleItemData>();
            OverlayPresets = LoadJson<OverlayPresetsData>(js, Path.Combine(DataDir, "overlay_presets.json")) ?? new OverlayPresetsData();

            CatalogPrices = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            if (Currencies != null && Currencies.rates != null)
            {
                foreach (CurrencyRate r in Currencies.rates)
                {
                    if (r.exaltedValue <= 0) continue;
                    if (!string.IsNullOrEmpty(r.nameKo)) CatalogPrices[r.nameKo.Trim()] = r.exaltedValue;
                    if (!string.IsNullOrEmpty(r.nameEn)) CatalogPrices[r.nameEn.Trim()] = r.exaltedValue;
                }
            }
            StashPricesFile spf = LoadJson<StashPricesFile>(js, Path.Combine(DataDir, "stash_prices.json"));
            if (spf != null && spf.items != null)
            {
                foreach (StashPriceEntry e in spf.items)
                {
                    if (e.exaltedValue <= 0) continue;
                    if (!string.IsNullOrEmpty(e.nameKo)) CatalogPrices[e.nameKo.Trim()] = e.exaltedValue;
                    if (!string.IsNullOrEmpty(e.nameEn)) CatalogPrices[e.nameEn.Trim()] = e.exaltedValue;
                }
            }

            UserPreferences loadedPrefs = LoadJson<UserPreferences>(js, PrefsPath);
            if (loadedPrefs != null)
            {
                if (loadedPrefs.enabledWaystoneRuleIds == null) loadedPrefs.enabledWaystoneRuleIds = new List<string>();
                if (loadedPrefs.mutedUsers == null) loadedPrefs.mutedUsers = new List<string>();
                if (loadedPrefs.windowLayouts == null) loadedPrefs.windowLayouts = new Dictionary<string, SavedWindowRect>(StringComparer.OrdinalIgnoreCase);
                Prefs = loadedPrefs;
            }
            else
            {
                Prefs = new UserPreferences();
                if (Waystones != null && Waystones.rules != null)
                {
                    foreach (WaystoneRule r in Waystones.rules)
                    {
                        if (r.defaultEnabled) Prefs.enabledWaystoneRuleIds.Add(r.id);
                    }
                }
            }

            FlatActSteps = new List<ActStep>();
            if (Acts != null && Acts.acts != null)
            {
                foreach (ActGroup g in Acts.acts)
                {
                    if (g.steps == null) continue;
                    foreach (ActStep s in g.steps)
                    {
                        s.actNumber = g.actNumber;
                        s.actTitle = g.title;
                        FlatActSteps.Add(s);
                    }
                }
            }
        }

        public void SavePrefs(UserPreferences updated)
        {
            if (updated == null) return;
            if (updated.enabledWaystoneRuleIds == null) updated.enabledWaystoneRuleIds = new List<string>();
            if (updated.mutedUsers == null) updated.mutedUsers = new List<string>();
            if (updated.windowLayouts == null) updated.windowLayouts = new Dictionary<string, SavedWindowRect>(StringComparer.OrdinalIgnoreCase);
            Prefs = updated;
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                string json = js.Serialize(Prefs);
                File.WriteAllText(PrefsPath, json, Encoding.UTF8);
            }
            catch { }
        }

        public string GetActiveLeague()
        {
            if (Prefs != null && !string.IsNullOrWhiteSpace(Prefs.selectedLeague))
                return Prefs.selectedLeague.Trim();
            if (Manifest != null && !string.IsNullOrWhiteSpace(Manifest.league))
                return Manifest.league.Trim();
            return "Standard";
        }

        public HashSet<string> GetEnabledWaystoneRuleSet()
        {
            if (Prefs == null || Prefs.enabledWaystoneRuleIds == null) return null;
            return new HashSet<string>(Prefs.enabledWaystoneRuleIds, StringComparer.OrdinalIgnoreCase);
        }

        public bool CheckAndApplyRemoteUpdate(out string message)
        {
            string baseUrl = (Manifest != null && !string.IsNullOrWhiteSpace(Manifest.remoteBaseUrl))
                ? Manifest.remoteBaseUrl.Trim().TrimEnd('/')
                : "";

            if (string.IsNullOrEmpty(baseUrl))
            {
                Reload();
                message = string.Format("로컬 최신 데이터 리로드 완료 (v{0} · 원격 자동 동기화는 manifest.json의 remoteBaseUrl 설정 시 활성화)",
                    Manifest != null ? Manifest.dataVersion : "0.0.0");
                return true;
            }

            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                JavaScriptSerializer js = new JavaScriptSerializer();
                using (WebClient wc = new WebClient())
                {
                    wc.Encoding = Encoding.UTF8;
                    wc.Headers.Add("User-Agent", AppInfo.UserAgent);
                    string remoteManifestRaw = wc.DownloadString(baseUrl + "/manifest.json?t=" + DateTime.UtcNow.Ticks);
                    ManifestData remoteM = js.Deserialize<ManifestData>(remoteManifestRaw);
                    if (remoteM == null || string.IsNullOrEmpty(remoteM.dataVersion))
                    {
                        message = "원격 manifest.json 형식이 올바르지 않습니다.";
                        return false;
                    }
                    if (!IsRemoteNewer(remoteM, Manifest))
                    {
                        message = "이미 최신 패치 데이터입니다 (v" + Manifest.dataVersion + ").";
                        return true;
                    }

                    string[] dataFiles = new string[]
                    {
                        "currencies.json", "stash_prices.json", "mod_weights.json",
                        "acts_poe2.json", "waystone_mods.json", "cheatsheet_poe2.json"
                    };
                    foreach (string f in dataFiles)
                    {
                        string content = wc.DownloadString(baseUrl + "/" + f + "?t=" + DateTime.UtcNow.Ticks);
                        string target = Path.Combine(DataDir, f);
                        string tmp = target + ".tmp";
                        File.WriteAllText(tmp, content, Encoding.UTF8);
                        if (File.Exists(target)) File.Delete(target);
                        File.Move(tmp, target);
                    }
                    File.WriteAllText(Path.Combine(DataDir, "manifest.json"), remoteManifestRaw, Encoding.UTF8);
                    Reload();
                    message = string.Format("원격 핫-업데이트 완료! v{0} 적용됨", Manifest.dataVersion);
                    return true;
                }
            }
            catch (Exception ex)
            {
                message = "원격 업데이트 확인 실패 (" + ex.Message + ") — 로컬 데이터를 유지합니다.";
                return false;
            }
        }

        private static bool IsRemoteNewer(ManifestData remote, ManifestData local)
        {
            if (remote == null || string.IsNullOrEmpty(remote.dataVersion)) return false;
            if (local == null || string.IsNullOrEmpty(local.dataVersion)) return true;

            int cmp = CompareVersionStrings(remote.dataVersion, local.dataVersion);
            if (cmp != 0) return cmp > 0;

            if (!string.IsNullOrEmpty(remote.updatedAt) && !string.IsNullOrEmpty(local.updatedAt))
            {
                return string.CompareOrdinal(remote.updatedAt, local.updatedAt) > 0;
            }
            return false;
        }

        private static int CompareVersionStrings(string a, string b)
        {
            string[] pa = a.Split(new char[] { '.', '-' }, StringSplitOptions.RemoveEmptyEntries);
            string[] pb = b.Split(new char[] { '.', '-' }, StringSplitOptions.RemoveEmptyEntries);
            int max = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < max; i++)
            {
                string sa = i < pa.Length ? pa[i] : "0";
                string sb = i < pb.Length ? pb[i] : "0";
                long na, nb;
                if (long.TryParse(sa, out na) && long.TryParse(sb, out nb))
                {
                    if (na != nb) return na.CompareTo(nb);
                }
                else
                {
                    int c = string.CompareOrdinal(sa, sb);
                    if (c != 0) return c;
                }
            }
            return 0;
        }

        private static T LoadJson<T>(JavaScriptSerializer js, string path) where T : class
        {
            if (!File.Exists(path)) return null;
            string raw = File.ReadAllText(path, Encoding.UTF8);
            return js.Deserialize<T>(raw);
        }
    }
}

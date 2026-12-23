using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace ExilePulse
{
    public class AppUpdateInfo
    {
        public bool UpdateAvailable { get; set; }
        public string LatestVersion { get; set; }
        public string TagName { get; set; }
        public string DownloadUrl { get; set; }
        public string ReleaseUrl { get; set; }
        public string ErrorMessage { get; set; }
    }

    public class StagedUpdate
    {
        public AppUpdateInfo Info { get; set; }
        public string WorkDir { get; set; }
        public string ExtractDir { get; set; }
        public string NewExePath { get; set; }
    }

    /// <summary>
    /// Checks GitHub Releases (latest tag) and safely downloads, extracts, swaps ExilePulse.exe + data/web,
    /// preserves user local settings, and restarts the updated binary cleanly.
    /// </summary>
    public static class SelfUpdater
    {
        public const string DefaultRepo = "sinja15995478-bot/mapoe2";

        public static string NormalizeVersion(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "0.0.0";
            string s = raw.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
            int dash = s.IndexOf('-');
            if (dash > 0) s = s.Substring(0, dash);
            return s.Trim();
        }

        public static bool IsNewerVersion(string remoteTag, string currentVersion)
        {
            string r = NormalizeVersion(remoteTag);
            string c = NormalizeVersion(currentVersion);
            string[] rp = r.Split('.');
            string[] cp = c.Split('.');
            int max = Math.Max(rp.Length, cp.Length);
            for (int i = 0; i < max; i++)
            {
                int rn = 0, cn = 0;
                if (i < rp.Length) int.TryParse(rp[i], out rn);
                if (i < cp.Length) int.TryParse(cp[i], out cn);
                if (rn != cn) return rn > cn;
            }
            return false;
        }

        public static AppUpdateInfo CheckLatestRelease(string currentVersion)
        {
            AppUpdateInfo info = new AppUpdateInfo();
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                string apiUrl = "https://api.github.com/repos/" + DefaultRepo + "/releases/latest";
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(apiUrl);
                req.Method = "GET";
                req.UserAgent = AppInfo.UserAgent;
                req.Accept = "application/vnd.github+json";
                req.Timeout = 7000;

                string raw;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    raw = sr.ReadToEnd();
                }

                JavaScriptSerializer js = new JavaScriptSerializer();
                Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(raw);
                if (root == null || !root.ContainsKey("tag_name"))
                {
                    info.ErrorMessage = "릴리즈 응답 형식이 올바르지 않습니다.";
                    return info;
                }

                string tag = Convert.ToString(root["tag_name"]);
                info.TagName = tag;
                info.LatestVersion = NormalizeVersion(tag);
                info.ReleaseUrl = root.ContainsKey("html_url") ? Convert.ToString(root["html_url"]) : ("https://github.com/" + DefaultRepo + "/releases/latest");
                info.DownloadUrl = "https://github.com/" + DefaultRepo + "/releases/latest/download/ExilePulse_Windows.zip";

                if (root.ContainsKey("assets") && root["assets"] is IEnumerable && !(root["assets"] is string))
                {
                    foreach (object aObj in (IEnumerable)root["assets"])
                    {
                        Dictionary<string, object> a = aObj as Dictionary<string, object>;
                        if (a == null) continue;
                        string name = a.ContainsKey("name") ? Convert.ToString(a["name"]) : "";
                        if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && a.ContainsKey("browser_download_url"))
                        {
                            info.DownloadUrl = Convert.ToString(a["browser_download_url"]);
                            break;
                        }
                    }
                }

                info.UpdateAvailable = IsNewerVersion(tag, currentVersion);
                return info;
            }
            catch (Exception ex)
            {
                info.ErrorMessage = ex.Message;
                return info;
            }
        }

        public static StagedUpdate DownloadAndStageUpdate(AppUpdateInfo info, out string error)
        {
            error = null;
            if (info == null || string.IsNullOrEmpty(info.DownloadUrl))
            {
                error = "다운로드 주소가 비어 있습니다.";
                return null;
            }

            try
            {
                string safeVer = NormalizeVersion(info.LatestVersion).Replace(".", "_");
                string workDir = Path.Combine(Path.GetTempPath(), "ExilePulse_Staged_" + safeVer);
                string zipPath = Path.Combine(workDir, "update.zip");
                string extractDir = Path.Combine(workDir, "extracted");
                string newExe = Path.Combine(extractDir, "ExilePulse.exe");

                // Reuse already-staged verified package if same version was pre-downloaded
                if (File.Exists(newExe) && new FileInfo(newExe).Length >= 50000)
                {
                    return new StagedUpdate
                    {
                        Info = info,
                        WorkDir = workDir,
                        ExtractDir = extractDir,
                        NewExePath = newExe
                    };
                }

                if (Directory.Exists(workDir))
                {
                    try { Directory.Delete(workDir, true); } catch { }
                }
                Directory.CreateDirectory(workDir);

                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
                using (WebClient wc = new WebClient())
                {
                    wc.Headers.Add("User-Agent", AppInfo.UserAgent);
                    wc.DownloadFile(info.DownloadUrl, zipPath);
                }

                FileInfo zfi = new FileInfo(zipPath);
                if (!zfi.Exists || zfi.Length < 40000)
                {
                    error = "다운로드한 업데이트 파일이 손상되었습니다.";
                    return null;
                }

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = string.Format(
                    "-NoProfile -ExecutionPolicy Bypass -Command \"Expand-Archive -Path '{0}' -DestinationPath '{1}' -Force\"",
                    zipPath.Replace("'", "''"),
                    extractDir.Replace("'", "''"));
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                using (Process ep = Process.Start(psi))
                {
                    ep.WaitForExit(25000);
                }

                if (!File.Exists(newExe) || new FileInfo(newExe).Length < 50000)
                {
                    error = "업데이트 패키지에서 ExilePulse.exe를 찾을 수 없습니다.";
                    return null;
                }

                return new StagedUpdate
                {
                    Info = info,
                    WorkDir = workDir,
                    ExtractDir = extractDir,
                    NewExePath = newExe
                };
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        public static bool LaunchStagedUpdater(StagedUpdate staged, string projectRootDir, out string error)
        {
            error = null;
            if (staged == null || string.IsNullOrEmpty(staged.NewExePath) || !File.Exists(staged.NewExePath))
            {
                error = "준비된 업데이트 패키지를 찾을 수 없습니다.";
                return false;
            }

            try
            {
                string currentExe = Process.GetCurrentProcess().MainModule.FileName;
                int pid = Process.GetCurrentProcess().Id;
                string dataTarget = Path.Combine(projectRootDir, "data");
                string webTarget = Path.Combine(projectRootDir, "web");
                string batPath = Path.Combine(staged.WorkDir, "apply_update.cmd");

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("@echo off");
                sb.AppendLine("chcp 65001 >nul");
                sb.AppendLine("set \"TARGET_PID=" + pid + "\"");
                sb.AppendLine("for /L %%i in (1,1,20) do (");
                sb.AppendLine("  tasklist /FI \"PID eq %TARGET_PID%\" 2>nul | find \"%TARGET_PID%\" >nul");
                sb.AppendLine("  if errorlevel 1 goto :ready");
                sb.AppendLine("  ping -n 2 127.0.0.1 >nul");
                sb.AppendLine(")");
                sb.AppendLine(":ready");
                sb.AppendLine("copy /Y \"" + staged.NewExePath + "\" \"" + currentExe + "\" >nul");
                sb.AppendLine("if exist \"" + Path.Combine(staged.ExtractDir, "data") + "\" (");
                sb.AppendLine("  if not exist \"" + dataTarget + "\" mkdir \"" + dataTarget + "\"");
                sb.AppendLine("  for %%F in (\"" + Path.Combine(staged.ExtractDir, "data") + "\\*.json\") do (");
                sb.AppendLine("    if /I not \"%%~nxF\"==\"user_prefs.json\" if /I not \"%%~nxF\"==\"user_notes.json\" if /I not \"%%~nxF\"==\"stash_history.json\" copy /Y \"%%F\" \"" + dataTarget + "\\%%~nxF\" >nul");
                sb.AppendLine("  )");
                sb.AppendLine(")");
                sb.AppendLine("if exist \"" + Path.Combine(staged.ExtractDir, "web") + "\" (");
                sb.AppendLine("  xcopy /E /I /Y \"" + Path.Combine(staged.ExtractDir, "web") + "\" \"" + webTarget + "\" >nul");
                sb.AppendLine(")");
                sb.AppendLine("start \"\" \"" + currentExe + "\"");
                sb.AppendLine("ping -n 3 127.0.0.1 >nul");
                sb.AppendLine("rmdir /S /Q \"" + staged.WorkDir + "\" >nul 2>&1");

                File.WriteAllText(batPath, sb.ToString(), new UTF8Encoding(false));

                ProcessStartInfo runBat = new ProcessStartInfo();
                runBat.FileName = "cmd.exe";
                runBat.Arguments = "/c \"" + batPath + "\"";
                runBat.CreateNoWindow = true;
                runBat.UseShellExecute = false;
                runBat.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(runBat);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static bool DownloadAndLaunchUpdater(AppUpdateInfo info, string projectRootDir, out string error)
        {
            StagedUpdate staged = DownloadAndStageUpdate(info, out error);
            if (staged == null) return false;
            return LaunchStagedUpdater(staged, projectRootDir, out error);
        }
    }
}

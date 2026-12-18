using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Threading;

namespace ExilePulse
{
    /// <summary>
    /// Persists and restores each HUD window's position (and size for resizable windows) in data/user_prefs.json,
    /// with multi-monitor virtual screen safety clamping so windows never open off-screen.
    /// </summary>
    public static class WindowLayoutHelper
    {
        public static void Attach(Window win, DataRepository repo, string key, bool saveSize)
        {
            if (win == null || repo == null || string.IsNullOrEmpty(key)) return;

            RestoreLayout(win, repo, key, saveSize);

            DispatcherTimer saveTimer = new DispatcherTimer();
            saveTimer.Interval = TimeSpan.FromMilliseconds(450);
            saveTimer.Tick += delegate
            {
                saveTimer.Stop();
                SaveLayout(win, repo, key, saveSize);
            };

            Action scheduleSave = delegate
            {
                if (!win.IsVisible) return;
                if (double.IsNaN(win.Left) || double.IsNaN(win.Top)) return;
                saveTimer.Stop();
                saveTimer.Start();
            };

            win.LocationChanged += delegate { scheduleSave(); };
            if (saveSize)
            {
                win.SizeChanged += delegate { scheduleSave(); };
            }
        }

        public static void RestoreLayout(Window win, DataRepository repo, string key, bool restoreSize)
        {
            if (win == null || repo == null || repo.Prefs == null || repo.Prefs.windowLayouts == null) return;
            SavedWindowRect r;
            if (!repo.Prefs.windowLayouts.TryGetValue(key, out r) || r == null) return;

            if (restoreSize && r.width >= 180 && r.height >= 120)
            {
                win.Width = r.width;
                win.Height = r.height;
            }

            // Clamp against virtual desktop bounds so unplugged secondary monitors never hide a HUD!
            double vLeft = SystemParameters.VirtualScreenLeft;
            double vTop = SystemParameters.VirtualScreenTop;
            double vRight = vLeft + SystemParameters.VirtualScreenWidth;
            double vBottom = vTop + SystemParameters.VirtualScreenHeight;

            double w = (!double.IsNaN(win.Width) && win.Width > 0) ? win.Width : 300;
            double h = (!double.IsNaN(win.Height) && win.Height > 0) ? win.Height : 120;

            double left = r.left;
            double top = r.top;

            if (left + 60 > vRight) left = Math.Max(vLeft + 16, vRight - w - 16);
            if (left + w - 60 < vLeft) left = vLeft + 16;
            if (top + 40 > vBottom) top = Math.Max(vTop + 16, vBottom - h - 16);
            if (top < vTop) top = vTop + 16;

            win.Left = left;
            win.Top = top;
        }

        private static void SaveLayout(Window win, DataRepository repo, string key, bool saveSize)
        {
            if (repo.Prefs == null) return;
            if (repo.Prefs.windowLayouts == null)
                repo.Prefs.windowLayouts = new Dictionary<string, SavedWindowRect>(StringComparer.OrdinalIgnoreCase);

            SavedWindowRect rect = new SavedWindowRect();
            rect.left = Math.Round(win.Left, 1);
            rect.top = Math.Round(win.Top, 1);
            if (saveSize && win.ActualWidth >= 180 && win.ActualHeight >= 120)
            {
                rect.width = Math.Round(win.ActualWidth, 1);
                rect.height = Math.Round(win.ActualHeight, 1);
            }
            repo.Prefs.windowLayouts[key] = rect;
            repo.SavePrefs(repo.Prefs);
        }

        public static void ClearAllLayouts(DataRepository repo)
        {
            if (repo == null || repo.Prefs == null) return;
            repo.Prefs.windowLayouts = new Dictionary<string, SavedWindowRect>(StringComparer.OrdinalIgnoreCase);
            repo.SavePrefs(repo.Prefs);
        }
    }
}

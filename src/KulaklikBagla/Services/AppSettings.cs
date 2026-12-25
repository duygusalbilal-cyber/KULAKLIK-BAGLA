using System;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace KulaklikBagla.Services
{
    /// <summary>Kullanıcı tercihleri: %LocalAppData%\KulaklikBagla\ayarlar.json</summary>
    public sealed class AppSettings
    {
        public bool AutoConnect { get; set; }
        public bool Tray { get; set; } = true;
        public bool LowBattery { get; set; } = true;
        public int LowLevel { get; set; } = 20;
        public bool TrayHintShown { get; set; }

        private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KulaklikBagla", "ayarlar.json");

        public static AppSettings Load()
        {
            try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings(); } catch { }
            return new AppSettings();
        }

        public void Save()
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(FilePath)); File.WriteAllText(FilePath, JsonSerializer.Serialize(this)); } catch { }
        }

        // ---- Windows ile açılma (yalnızca bu kullanıcı, yönetici izni gerekmez) ----
        public const string BackgroundArg = "--arka-planda";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunName = "KulaklikBagla";

        private static string Command => "\"" + (Environment.ProcessPath ?? "") + "\" " + BackgroundArg;

        public static bool StartsWithWindows
        {
            get
            {
                try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k?.GetValue(RunName) is string; } catch { return false; }
            }
        }

        public static bool SetStartWithWindows(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue(RunName, Command); else k.DeleteValue(RunName, false);
                }
                return true;
            }
            catch { return false; }
        }

        /// <summary>exe başka klasöre taşındıysa kayıtlı yolu tazeler.</summary>
        public static void RefreshStartPath()
        {
            if (StartsWithWindows) SetStartWithWindows(true);
        }
    }
}

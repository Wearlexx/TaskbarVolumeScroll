using System;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TaskbarVolumeScroll
{
    public class AppSettings
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "TaskbarVolumeScroll";

        public int VolumeStep { get; set; }
        public bool Enabled { get; set; }
        public bool MasterVolumeOnEmptyTaskbar { get; set; }
        public bool ShowSliderOnHover { get; set; }
        public bool EnableThirdPartyDocks { get; set; }

        public AppSettings()
        {
            VolumeStep = 5;
            Enabled = true;
            MasterVolumeOnEmptyTaskbar = false;
            ShowSliderOnHover = true;
            EnableThirdPartyDocks = true;
        }

        public static string GetConfigPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(Path.Combine(appData, "TaskbarVolumeScroll"), "settings.ini");
        }

        public static AppSettings Load()
        {
            AppSettings s = new AppSettings();
            string path = GetConfigPath();
            if (!File.Exists(path))
            {
                return s;
            }

            try
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith("#") || line.StartsWith(";"))
                    {
                        continue;
                    }

                    int eq = line.IndexOf('=');
                    if (eq <= 0)
                    {
                        continue;
                    }

                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();

                    if (string.Equals(key, "VolumeStep", StringComparison.OrdinalIgnoreCase))
                    {
                        int step;
                        if (int.TryParse(val, out step) && step >= 1 && step <= 25)
                        {
                            s.VolumeStep = step;
                        }
                    }
                    else if (string.Equals(key, "Enabled", StringComparison.OrdinalIgnoreCase))
                    {
                        bool b;
                        if (bool.TryParse(val, out b))
                        {
                            s.Enabled = b;
                        }
                    }
                    else if (string.Equals(key, "MasterVolumeOnEmptyTaskbar", StringComparison.OrdinalIgnoreCase))
                    {
                        bool b;
                        if (bool.TryParse(val, out b))
                        {
                            s.MasterVolumeOnEmptyTaskbar = b;
                        }
                    }
                    else if (string.Equals(key, "ShowSliderOnHover", StringComparison.OrdinalIgnoreCase))
                    {
                        bool b;
                        if (bool.TryParse(val, out b))
                        {
                            s.ShowSliderOnHover = b;
                        }
                    }
                    else if (string.Equals(key, "EnableThirdPartyDocks", StringComparison.OrdinalIgnoreCase))
                    {
                        bool b;
                        if (bool.TryParse(val, out b))
                        {
                            s.EnableThirdPartyDocks = b;
                        }
                    }
                }
            }
            catch
            {
            }

            return s;
        }

        public void Save()
        {
            try
            {
                string path = GetConfigPath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("VolumeStep=" + VolumeStep);
                sb.AppendLine("Enabled=" + Enabled);
                sb.AppendLine("MasterVolumeOnEmptyTaskbar=" + MasterVolumeOnEmptyTaskbar);
                sb.AppendLine("ShowSliderOnHover=" + ShowSliderOnHover);
                sb.AppendLine("EnableThirdPartyDocks=" + EnableThirdPartyDocks);
                File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            }
            catch
            {
            }
        }

        public static bool GetAutoStart()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null)
                    {
                        return false;
                    }
                    object val = key.GetValue(RunValueName);
                    return val != null && !string.IsNullOrEmpty(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        public static void SetAutoStart(bool enable)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key == null)
                    {
                        return;
                    }
                    if (enable)
                    {
                        key.SetValue(RunValueName, "\"" + Application.ExecutablePath + "\"");
                    }
                    else
                    {
                        key.DeleteValue(RunValueName, false);
                    }
                }
            }
            catch
            {
            }
        }
    }
}

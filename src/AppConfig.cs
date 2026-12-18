using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using Microsoft.Win32;

namespace YamahaFlyout
{
    internal sealed class AppConfig
    {
        private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "YamahaFlyout";

        public string DeviceIp { get; set; }
        public string DeviceName { get; set; }
        public string Protocol { get; set; } // "auto", "musiccast", "xml"
        public string LastPromotedExePath { get; set; }
        public int SafeMaxVolume { get; set; } // 0 = use receiver max_volume

        public AppConfig()
        {
            DeviceIp = "";
            DeviceName = "";
            Protocol = "auto";
            LastPromotedExePath = "";
            SafeMaxVolume = 0;
        }

        public static string ConfigDirectory
        {
            get
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                return Path.Combine(appData, "YamahaFlyout");
            }
        }

        public static string ConfigPath
        {
            get { return Path.Combine(ConfigDirectory, "config.json"); }
        }

        public static AppConfig Load()
        {
            var cfg = new AppConfig();
            try
            {
                if (File.Exists(ConfigPath))
                {
                    string raw = File.ReadAllText(ConfigPath, Encoding.UTF8);
                    Dictionary<string, object> obj = MiniJson.ParseObject(raw);
                    if (obj != null)
                    {
                        string ip = MiniJson.GetString(obj, "deviceIp", "");
                        cfg.DeviceIp = IsPrivateLanIpv4(ip) ? ip.Trim() : "";
                        cfg.DeviceName = MiniJson.GetString(obj, "deviceName", "");
                        cfg.Protocol = MiniJson.GetString(obj, "protocol", "auto");
                        if (string.IsNullOrEmpty(cfg.Protocol)) cfg.Protocol = "auto";
                        cfg.LastPromotedExePath = MiniJson.GetString(obj, "lastPromotedExePath", "");
                        cfg.SafeMaxVolume = MiniJson.GetInt(obj, "safeMaxVolume", 0);
                    }
                }
            }
            catch { }

            return cfg;
        }

        public void Save()
        {
            try
            {
                if (!Directory.Exists(ConfigDirectory))
                {
                    Directory.CreateDirectory(ConfigDirectory);
                }

                var sb = new StringBuilder(192);
                sb.Append("{");
                sb.Append("\"deviceIp\":\"").Append(MiniJson.EscapeString(DeviceIp ?? "")).Append("\",");
                sb.Append("\"deviceName\":\"").Append(MiniJson.EscapeString(DeviceName ?? "")).Append("\",");
                sb.Append("\"protocol\":\"").Append(MiniJson.EscapeString(Protocol ?? "auto")).Append("\",");
                sb.Append("\"lastPromotedExePath\":\"").Append(MiniJson.EscapeString(LastPromotedExePath ?? "")).Append("\",");
                sb.Append("\"safeMaxVolume\":").Append(SafeMaxVolume.ToString(CultureInfo.InvariantCulture));
                sb.Append("}");

                string tmpPath = ConfigPath + ".tmp";
                File.WriteAllText(tmpPath, sb.ToString(), Encoding.UTF8);
                if (File.Exists(ConfigPath)) File.Delete(ConfigPath);
                File.Move(tmpPath, ConfigPath);
            }
            catch { }
        }

        public static bool IsPrivateLanIpv4(string ipText)
        {
            if (string.IsNullOrEmpty(ipText)) return false;
            IPAddress addr;
            if (!IPAddress.TryParse(ipText.Trim(), out addr)) return false;
            if (addr.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;

            byte[] b = addr.GetAddressBytes();
            if (b[0] == 10) return true;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
            if (b[0] == 192 && b[1] == 168) return true;
            return false;
        }

        public static bool IsAutoStartEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, false))
                {
                    if (key == null) return false;
                    string val = key.GetValue(RunValueName) as string;
                    return !string.IsNullOrEmpty(val);
                }
            }
            catch
            {
                return false;
            }
        }

        public static void SetAutoStart(bool enable, string exePath)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, true))
                {
                    if (key == null) return;
                    if (enable)
                    {
                        key.SetValue(RunValueName, "\"" + exePath + "\"", RegistryValueKind.String);
                    }
                    else
                    {
                        key.DeleteValue(RunValueName, false);
                    }
                }
            }
            catch { }
        }
    }
}

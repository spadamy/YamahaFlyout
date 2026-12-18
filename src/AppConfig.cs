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
        public int DevicePort { get; set; }
        public string DeviceName { get; set; }
        public string Protocol { get; set; } // "auto", "musiccast", "yamaha_xml", "denon_avr", "upnp"
        public string UpnpRenderControlUrl { get; set; }
        public string UpnpAvTransportUrl { get; set; }
        public string LastPromotedExePath { get; set; }
        public int SafeMaxVolume { get; set; } // 0 = use receiver max volume

        public AppConfig()
        {
            DeviceIp = "";
            DevicePort = 80;
            DeviceName = "";
            Protocol = "auto";
            UpnpRenderControlUrl = "";
            UpnpAvTransportUrl = "";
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

                        int port = MiniJson.GetInt(obj, "devicePort", 80);
                        cfg.DevicePort = (port >= 1 && port <= 65535) ? port : 80;

                        cfg.DeviceName = MiniJson.GetString(obj, "deviceName", "");
                        cfg.Protocol = NormalizeProtocol(MiniJson.GetString(obj, "protocol", "auto"));
                        cfg.UpnpRenderControlUrl = SanitizeLocalPath(MiniJson.GetString(obj, "upnpRenderControlUrl", ""));
                        cfg.UpnpAvTransportUrl = SanitizeLocalPath(MiniJson.GetString(obj, "upnpAvTransportUrl", ""));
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

                var sb = new StringBuilder(320);
                sb.Append("{");
                sb.Append("\"deviceIp\":\"").Append(MiniJson.EscapeString(DeviceIp ?? "")).Append("\",");
                sb.Append("\"devicePort\":").Append((DevicePort >= 1 && DevicePort <= 65535 ? DevicePort : 80).ToString(CultureInfo.InvariantCulture)).Append(",");
                sb.Append("\"deviceName\":\"").Append(MiniJson.EscapeString(DeviceName ?? "")).Append("\",");
                sb.Append("\"protocol\":\"").Append(MiniJson.EscapeString(Protocol ?? "auto")).Append("\",");
                sb.Append("\"upnpRenderControlUrl\":\"").Append(MiniJson.EscapeString(UpnpRenderControlUrl ?? "")).Append("\",");
                sb.Append("\"upnpAvTransportUrl\":\"").Append(MiniJson.EscapeString(UpnpAvTransportUrl ?? "")).Append("\",");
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

        public static string NormalizeProtocol(string proto)
        {
            string p = (proto ?? "").Trim().ToLowerInvariant();
            if (p == "xml") return "yamaha_xml";
            if (p == "musiccast" || p == "yamaha_xml" || p == "denon_avr" || p == "upnp") return p;
            return "auto";
        }

        public static string SanitizeLocalPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            string p = path.Trim();
            if (p.Contains("..") || p.Contains("\r") || p.Contains("\n") || p.IndexOf("://", StringComparison.Ordinal) >= 0)
            {
                return "";
            }
            if (!p.StartsWith("/", StringComparison.Ordinal)) p = "/" + p;
            return p;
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
            catch { return false; }
        }

        public static void SetAutoStart(bool enable, string exePath)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, true))
                {
                    if (key == null) return;
                    if (enable)
                        key.SetValue(RunValueName, "\"" + exePath + "\"", RegistryValueKind.String);
                    else
                        key.DeleteValue(RunValueName, false);
                }
            }
            catch { }
        }
    }
}

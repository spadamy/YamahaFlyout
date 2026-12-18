using System;
using System.IO;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using Microsoft.Win32;

namespace YamahaFlyout
{
    [DataContract]
    internal sealed class AppConfig
    {
        private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "YamahaFlyout";

        [DataMember(Name = "deviceIp")]
        public string DeviceIp { get; set; }

        [DataMember(Name = "deviceName")]
        public string DeviceName { get; set; }

        [DataMember(Name = "protocol")]
        public string Protocol { get; set; } // "auto", "musiccast", "xml"

        [DataMember(Name = "lastPromotedExePath")]
        public string LastPromotedExePath { get; set; }

        [DataMember(Name = "safeMaxVolume")]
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
            try
            {
                if (File.Exists(ConfigPath))
                {
                    byte[] bytes = File.ReadAllBytes(ConfigPath);
                    using (var ms = new MemoryStream(bytes))
                    {
                        var ser = new DataContractJsonSerializer(typeof(AppConfig));
                        var cfg = ser.ReadObject(ms) as AppConfig;
                        if (cfg != null)
                        {
                            if (!string.IsNullOrEmpty(cfg.DeviceIp) && !IsPrivateLanIpv4(cfg.DeviceIp))
                            {
                                cfg.DeviceIp = "";
                            }
                            if (string.IsNullOrEmpty(cfg.Protocol))
                            {
                                cfg.Protocol = "auto";
                            }
                            return cfg;
                        }
                    }
                }
            }
            catch { }

            return new AppConfig();
        }

        public void Save()
        {
            try
            {
                if (!Directory.Exists(ConfigDirectory))
                {
                    Directory.CreateDirectory(ConfigDirectory);
                }

                string tmpPath = ConfigPath + ".tmp";
                using (var ms = new MemoryStream())
                {
                    var ser = new DataContractJsonSerializer(typeof(AppConfig));
                    ser.WriteObject(ms, this);
                    File.WriteAllBytes(tmpPath, ms.ToArray());
                }

                if (File.Exists(ConfigPath))
                {
                    File.Delete(ConfigPath);
                }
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

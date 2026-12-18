using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace YamahaFlyout
{
    internal sealed class AudioDevice
    {
        public string IpAddress { get; set; }
        public int Port { get; set; }
        public string DisplayName { get; set; }
        public string Protocol { get; set; } // "musiccast", "yamaha_xml", "denon_avr", "upnp"
        public string UpnpRenderControlUrl { get; set; }
        public string UpnpAvTransportUrl { get; set; }

        public AudioDevice()
        {
            IpAddress = "";
            Port = 80;
            DisplayName = "Audio";
            Protocol = "upnp";
            UpnpRenderControlUrl = "";
            UpnpAvTransportUrl = "";
        }

        public string ProtocolLabel
        {
            get
            {
                switch (Protocol)
                {
                    case "musiccast": return "MusicCast";
                    case "yamaha_xml": return "Yamaha XML";
                    case "denon_avr": return "Denon/Marantz";
                    case "upnp": return "UPnP";
                    default: return "LAN";
                }
            }
        }

        public string UniqueKey
        {
            get { return (IpAddress ?? "") + ":" + Port.ToString(CultureInfo.InvariantCulture) + "|" + (Protocol ?? ""); }
        }
    }

    internal sealed class AudioState
    {
        public bool Connected { get; set; }
        public string IpAddress { get; set; }
        public int Port { get; set; }
        public string Protocol { get; set; }
        public string DisplayName { get; set; }

        public bool SupportsPower { get; set; }
        public bool IsPoweredOn { get; set; }
        public int Volume { get; set; }
        public int MaxVolume { get; set; }
        public bool IsMuted { get; set; }
        public bool IsDbVolume { get; set; }
        public double VolumeDb { get; set; }
        public string VolumeUnit { get; set; } // "dB", "%", ""
        public string ActiveInput { get; set; }

        public string PlayInput { get; set; }
        public string PlaybackStatus { get; set; }
        public string Track { get; set; }
        public string Artist { get; set; }
        public string Album { get; set; }
        public string AlbumArtUrl { get; set; }
        public int AlbumArtId { get; set; }
        public int PlayTimeSec { get; set; }
        public int TotalTimeSec { get; set; }
        public bool CanSeek { get; set; }

        public AudioState()
        {
            Port = 80;
            Protocol = "musiccast";
            DisplayName = "Audio";
            SupportsPower = true;
            MaxVolume = 100;
            VolumeUnit = "%";
            ActiveInput = "";
            PlayInput = "";
            PlaybackStatus = "stop";
            Track = "";
            Artist = "";
            Album = "";
            AlbumArtUrl = "";
        }

        public bool IsPlaying
        {
            get { return string.Equals(PlaybackStatus, "play", StringComparison.OrdinalIgnoreCase); }
        }

        public bool IsOwnNetworkMediaInput()
        {
            if (Protocol == "upnp") return true;
            if (Protocol != "musiccast") return false;
            string raw = (ActiveInput ?? "").Trim().ToLowerInvariant();
            switch (raw)
            {
                case "spotify":
                case "airplay":
                case "bluetooth":
                case "net_radio":
                case "usb":
                case "server":
                case "tidal":
                case "qobuz":
                case "deezer":
                case "amazon_music":
                case "napster":
                case "mc_link":
                    return true;
                default:
                    return false;
            }
        }

        public string FormatVolumeDisplay()
        {
            if (IsMuted) return "Wycisz.";
            if (IsDbVolume)
            {
                return VolumeDb.ToString("0.0", CultureInfo.InvariantCulture) + " dB";
            }
            if (VolumeUnit == "%")
            {
                return Volume.ToString(CultureInfo.InvariantCulture) + "%";
            }
            return Volume.ToString(CultureInfo.InvariantCulture);
        }

        public string FormatVolumeForSlider(int rawVol)
        {
            if (IsDbVolume)
            {
                double db = (Protocol == "denon_avr")
                    ? ((rawVol * 0.5) - 80.0)
                    : ((rawVol * 0.5) - 80.5);
                return db.ToString("0.0", CultureInfo.InvariantCulture) + " dB";
            }
            if (VolumeUnit == "%")
            {
                return rawVol.ToString(CultureInfo.InvariantCulture) + "%";
            }
            return rawVol.ToString(CultureInfo.InvariantCulture);
        }

        public string FormatInputName()
        {
            string raw = (ActiveInput ?? "").Trim();
            if (string.IsNullOrEmpty(raw)) return "";
            switch (raw.ToLowerInvariant())
            {
                case "hdmi1": return "HDMI 1";
                case "hdmi2": return "HDMI 2";
                case "hdmi3": return "HDMI 3";
                case "hdmi4": return "HDMI 4";
                case "hdmi5": return "HDMI 5";
                case "hdmi6": return "HDMI 6";
                case "hdmi7": return "HDMI 7";
                case "spotify": return "Spotify";
                case "airplay": return "AirPlay";
                case "bluetooth": return "Bluetooth";
                case "net_radio": return "Net Radio";
                case "usb": return "USB";
                case "server": return "Serwer";
                case "tidal": return "TIDAL";
                case "qobuz": return "Qobuz";
                case "deezer": return "Deezer";
                case "amazon_music": return "Amazon Music";
                case "napster": return "Napster";
                case "mc_link": return "MusicCast Link";
                case "tv": return "TV";
                case "tuner": return "Radio FM/DAB";
                case "phono": return "Phono";
                case "audio1": return "Audio 1";
                case "audio2": return "Audio 2";
                case "audio3": return "Audio 3";
                case "audio4": return "Audio 4";
                case "audio5": return "Audio 5";
                case "upnp": return "UPnP Audio";
                default: return raw.Replace("_", " ");
            }
        }
    }

    /// <summary>
    /// Universal zero-dependency LAN audio device client over raw TcpClient HTTP/1.1 + SSDP.
    /// Supports:
    /// - Yamaha MusicCast (YXC JSON)
    /// - Yamaha Legacy HTTP XML
    /// - Denon / Marantz AVR HTTP
    /// - Universal UPnP / DLNA MediaRenderer (RenderingControl + AVTransport: Sonos, Samsung, LG, Sony, WiiM, JBL, Bose, KEF, Kodi, etc.)
    /// Zero HttpWebRequest, zero System.Xml, zero System.Core, zero external packages.
    /// </summary>
    internal sealed class NetworkAudioClient
    {
        private AudioDevice _device = new AudioDevice();
        private readonly object _sync = new object();

        public AudioDevice ActiveDevice
        {
            get
            {
                lock (_sync)
                {
                    return new AudioDevice
                    {
                        IpAddress = _device.IpAddress,
                        Port = _device.Port,
                        DisplayName = _device.DisplayName,
                        Protocol = _device.Protocol,
                        UpnpRenderControlUrl = _device.UpnpRenderControlUrl,
                        UpnpAvTransportUrl = _device.UpnpAvTransportUrl
                    };
                }
            }
        }

        public string IpAddress
        {
            get { lock (_sync) { return _device.IpAddress; } }
        }

        public void Configure(AudioDevice dev)
        {
            if (dev == null) return;
            lock (_sync)
            {
                _device = new AudioDevice
                {
                    IpAddress = (dev.IpAddress ?? "").Trim(),
                    Port = (dev.Port >= 1 && dev.Port <= 65535) ? dev.Port : 80,
                    DisplayName = string.IsNullOrEmpty(dev.DisplayName) ? "Audio" : dev.DisplayName.Trim(),
                    Protocol = AppConfig.NormalizeProtocol(dev.Protocol),
                    UpnpRenderControlUrl = AppConfig.SanitizeLocalPath(dev.UpnpRenderControlUrl),
                    UpnpAvTransportUrl = AppConfig.SanitizeLocalPath(dev.UpnpAvTransportUrl)
                };
                if (_device.Protocol == "auto") _device.Protocol = "musiccast";
            }
        }

        public void ConfigureFromConfig(AppConfig cfg)
        {
            if (cfg == null) return;
            Configure(new AudioDevice
            {
                IpAddress = cfg.DeviceIp,
                Port = cfg.DevicePort,
                DisplayName = cfg.DeviceName,
                Protocol = cfg.Protocol,
                UpnpRenderControlUrl = cfg.UpnpRenderControlUrl,
                UpnpAvTransportUrl = cfg.UpnpAvTransportUrl
            });
        }

        /// <summary>
        /// Discovers ALL controllable network audio devices (Yamaha, Denon/Marantz, Sonos, Samsung, LG, Sony, WiiM,
        /// JBL, Bose, KEF, and any UPnP/DLNA MediaRenderer) on the local LAN in parallel.
        /// </summary>
        public async Task<List<AudioDevice>> DiscoverAllAsync(int timeoutMs)
        {
            return await Task.Run(() => DiscoverAllBlocking(timeoutMs));
        }

        private sealed class SsdpCandidate
        {
            public string Ip;
            public List<string> Locations = new List<string>();
        }

        private List<AudioDevice> DiscoverAllBlocking(int timeoutMs)
        {
            var candidatesByIp = new Dictionary<string, SsdpCandidate>(StringComparer.OrdinalIgnoreCase);
            var localAddrs = GetActivePrivateLanAddresses();
            if (localAddrs.Count == 0) localAddrs.Add(IPAddress.Any);

            byte[][] queries = new byte[][]
            {
                Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: urn:schemas-upnp-org:device:MediaRenderer:1\r\n\r\n"),
                Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: urn:schemas-upnp-org:device:ZonePlayer:1\r\n\r\n"),
                Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: ssdp:all\r\n\r\n")
            };

            var multicastEp = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);

            foreach (IPAddress localIp in localAddrs)
            {
                UdpClient udp = null;
                try
                {
                    udp = new UdpClient(new IPEndPoint(localIp, 0));
                    udp.Client.ReceiveTimeout = 500;
                    for (int q = 0; q < queries.Length; q++)
                    {
                        udp.Send(queries[q], queries[q].Length, multicastEp);
                    }

                    DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
                    while (DateTime.UtcNow < deadline)
                    {
                        try
                        {
                            var remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] data = udp.Receive(ref remote);
                            string ip = remote.Address.ToString();
                            if (!AppConfig.IsPrivateLanIpv4(ip)) continue;

                            string text = Encoding.ASCII.GetString(data);
                            string loc = ExtractHeaderValue(text, "LOCATION");

                            // Keep any device advertising MediaRenderer / RenderingControl / ZonePlayer / Yamaha / Denon / Sonos / HEOS / DMR
                            bool relevant =
                                text.IndexOf("MediaRenderer", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                text.IndexOf("RenderingControl", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                text.IndexOf("AVTransport", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                text.IndexOf("ZonePlayer", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                text.IndexOf("yamaha", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                text.IndexOf("MusicCast", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                text.IndexOf("Sonos", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                text.IndexOf("Denon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                text.IndexOf("Marantz", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                text.IndexOf("HEOS", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                text.IndexOf("/dmr", StringComparison.OrdinalIgnoreCase) >= 0;

                            if (!relevant) continue;

                            SsdpCandidate cand;
                            if (!candidatesByIp.TryGetValue(ip, out cand))
                            {
                                cand = new SsdpCandidate { Ip = ip };
                                candidatesByIp[ip] = cand;
                            }
                            if (!string.IsNullOrEmpty(loc) && !cand.Locations.Contains(loc))
                            {
                                cand.Locations.Add(loc);
                            }
                        }
                        catch (SocketException)
                        {
                            break;
                        }
                    }
                }
                catch { }
                finally
                {
                    if (udp != null) { try { udp.Close(); } catch { } }
                }
            }

            // Probe all candidate IPs concurrently so discovery stays fast (~1-2s total even with many devices)
            var probeTasks = new List<Task<AudioDevice>>();
            foreach (KeyValuePair<string, SsdpCandidate> kv in candidatesByIp)
            {
                SsdpCandidate c = kv.Value;
                probeTasks.Add(Task.Run(() => ProbeCandidateBlocking(c.Ip, c.Locations)));
            }

            try
            {
                Task.WaitAll(probeTasks.ToArray(), 3500);
            }
            catch { }

            var results = new List<AudioDevice>();
            for (int i = 0; i < probeTasks.Count; i++)
            {
                if (probeTasks[i].IsCompleted && !probeTasks[i].IsFaulted && probeTasks[i].Result != null)
                {
                    results.Add(probeTasks[i].Result);
                }
            }

            // Sort: dedicated receivers (MusicCast, Denon/Marantz, Yamaha XML) first, then UPnP devices alphabetically
            results.Sort((a, b) =>
            {
                int pa = ProtocolPriority(a.Protocol);
                int pb = ProtocolPriority(b.Protocol);
                if (pa != pb) return pa.CompareTo(pb);
                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            });

            return results;
        }

        private static int ProtocolPriority(string proto)
        {
            switch (proto)
            {
                case "musiccast": return 0;
                case "denon_avr": return 1;
                case "yamaha_xml": return 2;
                case "upnp": return 3;
                default: return 4;
            }
        }

        public async Task<AudioDevice> ProbeManualAsync(string ipOrHostPort)
        {
            return await Task.Run(() => ProbeManualBlocking(ipOrHostPort));
        }

        private AudioDevice ProbeManualBlocking(string ipOrHostPort)
        {
            if (string.IsNullOrEmpty(ipOrHostPort)) return null;
            string s = ipOrHostPort.Trim();
            string ip = s;
            int explicitPort = 0;

            int colon = s.IndexOf(':');
            if (colon > 0)
            {
                ip = s.Substring(0, colon).Trim();
                int.TryParse(s.Substring(colon + 1).Trim(), out explicitPort);
            }

            if (!AppConfig.IsPrivateLanIpv4(ip)) return null;

            var locs = new List<string>();
            if (explicitPort > 0 && explicitPort <= 65535)
            {
                locs.Add("http://" + ip + ":" + explicitPort.ToString(CultureInfo.InvariantCulture) + "/xml/device_description.xml");
                locs.Add("http://" + ip + ":" + explicitPort.ToString(CultureInfo.InvariantCulture) + "/dmr");
                locs.Add("http://" + ip + ":" + explicitPort.ToString(CultureInfo.InvariantCulture) + "/description.xml");
                locs.Add("http://" + ip + ":" + explicitPort.ToString(CultureInfo.InvariantCulture) + "/MediaRenderer/desc.xml");
            }
            else
            {
                // Probe common speaker UPnP descriptor paths as fallback if not Yamaha/Denon on port 80
                locs.Add("http://" + ip + ":1400/xml/device_description.xml");       // Sonos
                locs.Add("http://" + ip + ":9197/dmr");                              // Samsung TV/Soundbar
                locs.Add("http://" + ip + ":49152/description.xml");                 // WiiM / LinkPlay
                locs.Add("http://" + ip + ":49154/MediaRenderer/desc.xml");          // Yamaha UPnP
            }

            return ProbeCandidateBlocking(ip, locs);
        }

        private AudioDevice ProbeCandidateBlocking(string ip, List<string> ssdpLocations)
        {
            if (!AppConfig.IsPrivateLanIpv4(ip)) return null;

            // 1. Yamaha MusicCast YXC (port 80) — full Power, dB Volume, Mute, NetUSB Playback & Art
            try
            {
                string json = RawHttpGetText(ip, 80, "/YamahaExtendedControl/v1/system/getDeviceInfo", 900);
                var obj = MiniJson.ParseObject(json);
                if (obj != null && MiniJson.GetInt(obj, "response_code", -1) == 0)
                {
                    string model = MiniJson.GetString(obj, "model_name", "").Trim();
                    if (!string.IsNullOrEmpty(model))
                    {
                        string display = model.StartsWith("Yamaha", StringComparison.OrdinalIgnoreCase) ? model : ("Yamaha " + model);
                        return new AudioDevice
                        {
                            IpAddress = ip,
                            Port = 80,
                            DisplayName = display,
                            Protocol = "musiccast"
                        };
                    }
                }
            }
            catch { }

            // 2. Denon / Marantz AVR HTTP (port 80)
            try
            {
                string xml = RawHttpGetText(ip, 80, "/goform/formMainZone_MainZoneXml.xml", 800);
                if (!string.IsNullOrEmpty(xml) && xml.IndexOf("<MasterVolume", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    string name = ExtractXmlTag(xml, "FriendlyName");
                    if (string.IsNullOrEmpty(name)) name = ExtractXmlTag(xml, "ModelName");
                    if (string.IsNullOrEmpty(name)) name = "Denon / Marantz AVR";
                    return new AudioDevice
                    {
                        IpAddress = ip,
                        Port = 80,
                        DisplayName = DecodeXmlEntities(name).Trim(),
                        Protocol = "denon_avr"
                    };
                }
            }
            catch { }

            // 3. Yamaha Legacy HTTP XML (port 80)
            try
            {
                string xml = RawHttpPostText(ip, 80, "/YamahaRemoteControl/ctrl", "text/xml; charset=utf-8", null,
                    "<YAMAHA_AV cmd=\"GET\"><System><Config>GetParam</Config></System></YAMAHA_AV>", 800);
                if (!string.IsNullOrEmpty(xml) && xml.IndexOf("<YAMAHA_AV", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    string model = ExtractXmlTag(xml, "Model_Name").Trim();
                    string display = string.IsNullOrEmpty(model)
                        ? "Yamaha Receiver"
                        : (model.StartsWith("Yamaha", StringComparison.OrdinalIgnoreCase) ? model : ("Yamaha " + model));
                    return new AudioDevice
                    {
                        IpAddress = ip,
                        Port = 80,
                        DisplayName = display,
                        Protocol = "yamaha_xml"
                    };
                }
            }
            catch { }

            // 4. Universal UPnP / DLNA MediaRenderer (Sonos, Samsung, LG, Sony, WiiM, JBL, Bose, KEF, Onkyo, Kodi, etc.)
            if (ssdpLocations != null)
            {
                for (int i = 0; i < ssdpLocations.Count; i++)
                {
                    AudioDevice upnp = ProbeUpnpDescriptorBlocking(ip, ssdpLocations[i]);
                    if (upnp != null) return upnp;
                }
            }

            return null;
        }

        private AudioDevice ProbeUpnpDescriptorBlocking(string expectedIp, string locationUrl)
        {
            string host;
            int port;
            string path;
            if (!ParseLanHttpUrl(locationUrl, out host, out port, out path)) return null;
            if (!string.Equals(host, expectedIp, StringComparison.OrdinalIgnoreCase)) return null;

            try
            {
                string xml = RawHttpGetText(host, port, path, 1100);
                if (string.IsNullOrEmpty(xml)) return null;

                string renderCtrl = FindUpnpServiceControlUrl(xml, "RenderingControl");
                if (string.IsNullOrEmpty(renderCtrl)) return null; // Must support RenderingControl (Volume/Mute)

                string avCtrl = FindUpnpServiceControlUrl(xml, "AVTransport");

                string friendly = DecodeXmlEntities(ExtractXmlTag(xml, "friendlyName")).Trim();
                if (string.IsNullOrEmpty(friendly))
                {
                    string mfg = DecodeXmlEntities(ExtractXmlTag(xml, "manufacturer")).Trim();
                    string model = DecodeXmlEntities(ExtractXmlTag(xml, "modelName")).Trim();
                    friendly = (mfg + " " + model).Trim();
                }
                if (string.IsNullOrEmpty(friendly)) friendly = "Głośnik sieciowy (" + host + ")";

                // Resolve relative controlURL against descriptor directory if needed
                renderCtrl = ResolveUpnpControlPath(path, renderCtrl);
                if (!string.IsNullOrEmpty(avCtrl)) avCtrl = ResolveUpnpControlPath(path, avCtrl);

                // Verify RenderingControl#GetVolume actually works so we don't list non-controllable devices
                string volResp = SendUpnpSoap(host, port, renderCtrl, "urn:schemas-upnp-org:service:RenderingControl:1", "GetVolume",
                    "<u:GetVolume xmlns:u=\"urn:schemas-upnp-org:service:RenderingControl:1\"><InstanceID>0</InstanceID><Channel>Master</Channel></u:GetVolume>", 1000);
                if (string.IsNullOrEmpty(ExtractXmlTag(volResp, "CurrentVolume"))) return null;

                return new AudioDevice
                {
                    IpAddress = host,
                    Port = port,
                    DisplayName = friendly,
                    Protocol = "upnp",
                    UpnpRenderControlUrl = renderCtrl,
                    UpnpAvTransportUrl = avCtrl ?? ""
                };
            }
            catch
            {
                return null;
            }
        }

        public async Task<AudioState> FetchStateAsync(bool includePlaybackInfo)
        {
            AudioDevice dev = ActiveDevice;
            if (string.IsNullOrEmpty(dev.IpAddress) || !AppConfig.IsPrivateLanIpv4(dev.IpAddress))
            {
                return new AudioState { Connected = false, DisplayName = dev.DisplayName };
            }

            return await Task.Run(() =>
            {
                switch (dev.Protocol)
                {
                    case "yamaha_xml": return FetchYamahaXmlStateBlocking(dev, includePlaybackInfo);
                    case "denon_avr": return FetchDenonAvrStateBlocking(dev);
                    case "upnp": return FetchUpnpStateBlocking(dev, includePlaybackInfo);
                    default: return FetchMusicCastStateBlocking(dev, includePlaybackInfo);
                }
            });
        }

        private AudioState FetchMusicCastStateBlocking(AudioDevice dev, bool includePlaybackInfo)
        {
            var state = new AudioState
            {
                IpAddress = dev.IpAddress,
                Port = 80,
                Protocol = "musiccast",
                DisplayName = dev.DisplayName,
                SupportsPower = true
            };

            try
            {
                if (string.IsNullOrEmpty(dev.DisplayName) || dev.DisplayName == "Audio" || dev.DisplayName == "Yamaha")
                {
                    try
                    {
                        string devJson = RawHttpGetText(dev.IpAddress, 80, "/YamahaExtendedControl/v1/system/getDeviceInfo", 1200);
                        var info = MiniJson.ParseObject(devJson);
                        if (info != null && MiniJson.GetInt(info, "response_code", -1) == 0)
                        {
                            string m = MiniJson.GetString(info, "model_name", "").Trim();
                            if (!string.IsNullOrEmpty(m))
                            {
                                state.DisplayName = m.StartsWith("Yamaha", StringComparison.OrdinalIgnoreCase) ? m : ("Yamaha " + m);
                                lock (_sync) { _device.DisplayName = state.DisplayName; }
                            }
                        }
                    }
                    catch { }
                }

                string stJson = RawHttpGetText(dev.IpAddress, 80, "/YamahaExtendedControl/v1/main/getStatus", 1500);
                var st = MiniJson.ParseObject(stJson);
                if (st == null || MiniJson.GetInt(st, "response_code", -1) != 0)
                {
                    state.Connected = false;
                    return state;
                }

                state.Connected = true;
                state.IsPoweredOn = string.Equals(MiniJson.GetString(st, "power", ""), "on", StringComparison.OrdinalIgnoreCase);
                state.Volume = MiniJson.GetInt(st, "volume", 0);
                int maxVol = MiniJson.GetInt(st, "max_volume", 161);
                state.MaxVolume = maxVol > 0 ? maxVol : 161;
                state.IsMuted = MiniJson.GetBool(st, "mute", false);
                state.ActiveInput = MiniJson.GetString(st, "input", "");

                var actual = MiniJson.GetObject(st, "actual_volume");
                if (actual != null)
                {
                    string mode = MiniJson.GetString(actual, "mode", "");
                    state.IsDbVolume = string.Equals(mode, "db", StringComparison.OrdinalIgnoreCase);
                    state.VolumeDb = MiniJson.GetDouble(actual, "value", (state.Volume * 0.5) - 80.5);
                    state.VolumeUnit = MiniJson.GetString(actual, "unit", state.IsDbVolume ? "dB" : "");
                }
                else
                {
                    state.IsDbVolume = state.MaxVolume >= 150;
                    state.VolumeDb = (state.Volume * 0.5) - 80.5;
                    state.VolumeUnit = "dB";
                }

                if (includePlaybackInfo)
                {
                    try
                    {
                        string playJson = RawHttpGetText(dev.IpAddress, 80, "/YamahaExtendedControl/v1/netusb/getPlayInfo", 1200);
                        var play = MiniJson.ParseObject(playJson);
                        if (play != null && MiniJson.GetInt(play, "response_code", -1) == 0)
                        {
                            state.PlayInput = MiniJson.GetString(play, "input", "");
                            state.PlaybackStatus = MiniJson.GetString(play, "playback", "stop");
                            state.Track = MiniJson.GetString(play, "track", "");
                            state.Artist = MiniJson.GetString(play, "artist", "");
                            state.Album = MiniJson.GetString(play, "album", "");
                            state.AlbumArtUrl = MiniJson.GetString(play, "albumart_url", "");
                            state.AlbumArtId = MiniJson.GetInt(play, "albumart_id", 0);
                            int pt = MiniJson.GetInt(play, "play_time", 0);
                            int tt = MiniJson.GetInt(play, "total_time", 0);
                            state.PlayTimeSec = pt > 0 ? pt : 0;
                            state.TotalTimeSec = tt > 0 ? tt : 0;
                            state.CanSeek = state.TotalTimeSec > 0;
                        }
                    }
                    catch { }
                }

                return state;
            }
            catch
            {
                state.Connected = false;
                return state;
            }
        }

        private AudioState FetchYamahaXmlStateBlocking(AudioDevice dev, bool includePlaybackInfo)
        {
            var state = new AudioState
            {
                IpAddress = dev.IpAddress,
                Port = 80,
                Protocol = "yamaha_xml",
                DisplayName = dev.DisplayName,
                SupportsPower = true,
                MaxVolume = 161,
                IsDbVolume = true,
                VolumeUnit = "dB"
            };

            try
            {
                string xml = RawHttpPostText(dev.IpAddress, 80, "/YamahaRemoteControl/ctrl", "text/xml; charset=utf-8", null,
                    "<YAMAHA_AV cmd=\"GET\"><Main_Zone><Basic_Status>GetParam</Basic_Status></Main_Zone></YAMAHA_AV>", 1500);
                if (string.IsNullOrEmpty(xml)) { state.Connected = false; return state; }

                state.Connected = true;
                state.IsPoweredOn = string.Equals(ExtractXmlTag(xml, "Power"), "On", StringComparison.OrdinalIgnoreCase);
                state.IsMuted = string.Equals(ExtractXmlTag(xml, "Mute"), "On", StringComparison.OrdinalIgnoreCase);
                state.ActiveInput = ExtractXmlTag(xml, "Input_Sel");

                int tenthsDb;
                if (int.TryParse(ExtractXmlTag(xml, "Val"), out tenthsDb))
                {
                    state.VolumeDb = tenthsDb / 10.0;
                    state.Volume = Math.Max(0, Math.Min(state.MaxVolume, (int)Math.Round((state.VolumeDb + 80.5) * 2.0)));
                }

                if (includePlaybackInfo)
                {
                    try
                    {
                        string pXml = RawHttpPostText(dev.IpAddress, 80, "/YamahaRemoteControl/ctrl", "text/xml; charset=utf-8", null,
                            "<YAMAHA_AV cmd=\"GET\"><NET_RADIO><Play_Info>GetParam</Play_Info></NET_RADIO></YAMAHA_AV>", 1100);
                        string pb = ExtractXmlTag(pXml, "Playback_Info");
                        if (!string.IsNullOrEmpty(pb)) state.PlaybackStatus = pb.ToLowerInvariant();
                    }
                    catch { }
                }

                return state;
            }
            catch
            {
                state.Connected = false;
                return state;
            }
        }

        private AudioState FetchDenonAvrStateBlocking(AudioDevice dev)
        {
            var state = new AudioState
            {
                IpAddress = dev.IpAddress,
                Port = 80,
                Protocol = "denon_avr",
                DisplayName = dev.DisplayName,
                SupportsPower = true,
                MaxVolume = 196, // -80.0..+18.0 dB in 0.5 dB steps
                IsDbVolume = true,
                VolumeUnit = "dB"
            };

            try
            {
                string xml = RawHttpGetText(dev.IpAddress, 80, "/goform/formMainZone_MainZoneXml.xml", 1500);
                if (string.IsNullOrEmpty(xml)) { state.Connected = false; return state; }

                state.Connected = true;
                string powerBlock = ExtractXmlTag(xml, "Power");
                state.IsPoweredOn = powerBlock.IndexOf("ON", StringComparison.OrdinalIgnoreCase) >= 0;

                string muteBlock = ExtractXmlTag(xml, "Mute");
                state.IsMuted = muteBlock.IndexOf("on", StringComparison.OrdinalIgnoreCase) >= 0;

                string inputBlock = ExtractXmlTag(xml, "InputFuncSelect");
                state.ActiveInput = DecodeXmlEntities(ExtractXmlTag(inputBlock, "value"));

                string volBlock = ExtractXmlTag(xml, "MasterVolume");
                string volStr = ExtractXmlTag(volBlock, "value").Trim();
                double db;
                if (double.TryParse(volStr, NumberStyles.Float, CultureInfo.InvariantCulture, out db))
                {
                    state.VolumeDb = db;
                    state.Volume = Math.Max(0, Math.Min(state.MaxVolume, (int)Math.Round((db + 80.0) * 2.0)));
                }
                else
                {
                    state.VolumeDb = -80.0;
                    state.Volume = 0;
                }

                return state;
            }
            catch
            {
                state.Connected = false;
                return state;
            }
        }

        private AudioState FetchUpnpStateBlocking(AudioDevice dev, bool includePlaybackInfo)
        {
            var state = new AudioState
            {
                IpAddress = dev.IpAddress,
                Port = dev.Port,
                Protocol = "upnp",
                DisplayName = dev.DisplayName,
                SupportsPower = false, // UPnP MediaRenderer standard covers Volume/Mute/Transport, not AC power standby
                IsPoweredOn = true,
                MaxVolume = 100,
                IsDbVolume = false,
                VolumeUnit = "%",
                ActiveInput = "UPnP"
            };

            if (string.IsNullOrEmpty(dev.UpnpRenderControlUrl))
            {
                state.Connected = false;
                return state;
            }

            try
            {
                string volXml = SendUpnpSoap(dev.IpAddress, dev.Port, dev.UpnpRenderControlUrl,
                    "urn:schemas-upnp-org:service:RenderingControl:1", "GetVolume",
                    "<u:GetVolume xmlns:u=\"urn:schemas-upnp-org:service:RenderingControl:1\"><InstanceID>0</InstanceID><Channel>Master</Channel></u:GetVolume>", 1400);

                int vol;
                if (!int.TryParse(ExtractXmlTag(volXml, "CurrentVolume").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out vol))
                {
                    state.Connected = false;
                    return state;
                }

                state.Connected = true;
                state.Volume = Math.Max(0, Math.Min(100, vol));

                try
                {
                    string muteXml = SendUpnpSoap(dev.IpAddress, dev.Port, dev.UpnpRenderControlUrl,
                        "urn:schemas-upnp-org:service:RenderingControl:1", "GetMute",
                        "<u:GetMute xmlns:u=\"urn:schemas-upnp-org:service:RenderingControl:1\"><InstanceID>0</InstanceID><Channel>Master</Channel></u:GetMute>", 1100);
                    string mv = ExtractXmlTag(muteXml, "CurrentMute").Trim().ToLowerInvariant();
                    state.IsMuted = (mv == "1" || mv == "true");
                }
                catch { }

                if (includePlaybackInfo && !string.IsNullOrEmpty(dev.UpnpAvTransportUrl))
                {
                    try
                    {
                        string trXml = SendUpnpSoap(dev.IpAddress, dev.Port, dev.UpnpAvTransportUrl,
                            "urn:schemas-upnp-org:service:AVTransport:1", "GetTransportInfo",
                            "<u:GetTransportInfo xmlns:u=\"urn:schemas-upnp-org:service:AVTransport:1\"><InstanceID>0</InstanceID></u:GetTransportInfo>", 1000);
                        string stStr = ExtractXmlTag(trXml, "CurrentTransportState").Trim().ToUpperInvariant();
                        if (stStr == "PLAYING") state.PlaybackStatus = "play";
                        else if (stStr == "PAUSED_PLAYBACK") state.PlaybackStatus = "pause";
                        else state.PlaybackStatus = "stop";
                    }
                    catch { }

                    try
                    {
                        string posXml = SendUpnpSoap(dev.IpAddress, dev.Port, dev.UpnpAvTransportUrl,
                            "urn:schemas-upnp-org:service:AVTransport:1", "GetPositionInfo",
                            "<u:GetPositionInfo xmlns:u=\"urn:schemas-upnp-org:service:AVTransport:1\"><InstanceID>0</InstanceID></u:GetPositionInfo>", 1000);

                        int dur = ParseHmsToSeconds(ExtractXmlTag(posXml, "TrackDuration"));
                        int rel = ParseHmsToSeconds(ExtractXmlTag(posXml, "RelTime"));
                        if (dur > 0)
                        {
                            state.TotalTimeSec = dur;
                            state.PlayTimeSec = Math.Max(0, Math.Min(dur, rel));
                            state.CanSeek = true;
                        }

                        string metaEncoded = ExtractXmlTag(posXml, "TrackMetaData");
                        if (!string.IsNullOrEmpty(metaEncoded) && metaEncoded != "NOT_IMPLEMENTED")
                        {
                            string didl = DecodeXmlEntities(metaEncoded);
                            state.Track = DecodeXmlEntities(ExtractXmlTag(didl, "dc:title")).Trim();
                            state.Artist = DecodeXmlEntities(ExtractXmlTag(didl, "upnp:artist")).Trim();
                            if (string.IsNullOrEmpty(state.Artist))
                                state.Artist = DecodeXmlEntities(ExtractXmlTag(didl, "dc:creator")).Trim();
                            state.Album = DecodeXmlEntities(ExtractXmlTag(didl, "upnp:album")).Trim();

                            string artUri = DecodeXmlEntities(ExtractXmlTag(didl, "upnp:albumArtURI")).Trim();
                            if (!string.IsNullOrEmpty(artUri))
                            {
                                state.AlbumArtUrl = artUri;
                            }
                        }
                    }
                    catch { }
                }

                return state;
            }
            catch
            {
                state.Connected = false;
                return state;
            }
        }

        public async Task<bool> SetPowerAsync(bool on)
        {
            AudioDevice dev = ActiveDevice;
            if (string.IsNullOrEmpty(dev.IpAddress) || dev.Protocol == "upnp") return false;

            return await Task.Run(() =>
            {
                try
                {
                    if (dev.Protocol == "yamaha_xml")
                    {
                        string val = on ? "On" : "Standby";
                        RawHttpPostText(dev.IpAddress, 80, "/YamahaRemoteControl/ctrl", "text/xml; charset=utf-8", null,
                            "<YAMAHA_AV cmd=\"PUT\"><Main_Zone><Power_Control><Power>" + val + "</Power></Power_Control></Main_Zone></YAMAHA_AV>", 1600);
                        return true;
                    }
                    if (dev.Protocol == "denon_avr")
                    {
                        string cmd = on ? "ON" : "STANDBY";
                        RawHttpGetText(dev.IpAddress, 80, "/MainZone/index.put.asp?cmd0=PutSystem_OnStandby/" + cmd, 1600);
                        return true;
                    }
                    RawHttpGetText(dev.IpAddress, 80, "/YamahaExtendedControl/v1/main/setPower?power=" + (on ? "on" : "standby"), 1600);
                    return true;
                }
                catch { return false; }
            });
        }

        public async Task<bool> SetVolumeAsync(int volume)
        {
            AudioDevice dev = ActiveDevice;
            if (string.IsNullOrEmpty(dev.IpAddress)) return false;

            return await Task.Run(() =>
            {
                try
                {
                    if (dev.Protocol == "upnp")
                    {
                        int clamped = Math.Max(0, Math.Min(100, volume));
                        SendUpnpSoap(dev.IpAddress, dev.Port, dev.UpnpRenderControlUrl,
                            "urn:schemas-upnp-org:service:RenderingControl:1", "SetVolume",
                            "<u:SetVolume xmlns:u=\"urn:schemas-upnp-org:service:RenderingControl:1\"><InstanceID>0</InstanceID><Channel>Master</Channel><DesiredVolume>" + clamped.ToString(CultureInfo.InvariantCulture) + "</DesiredVolume></u:SetVolume>", 1400);
                        return true;
                    }
                    if (dev.Protocol == "yamaha_xml")
                    {
                        int tenths = (int)Math.Round(((volume * 0.5) - 80.5) * 10.0);
                        RawHttpPostText(dev.IpAddress, 80, "/YamahaRemoteControl/ctrl", "text/xml; charset=utf-8", null,
                            "<YAMAHA_AV cmd=\"PUT\"><Main_Zone><Volume><Lvl><Val>" + tenths.ToString(CultureInfo.InvariantCulture) + "</Val><Exp>1</Exp><Unit>dB</Unit></Lvl></Volume></Main_Zone></YAMAHA_AV>", 1400);
                        return true;
                    }
                    if (dev.Protocol == "denon_avr")
                    {
                        double db = Math.Max(-80.0, Math.Min(18.0, (volume * 0.5) - 80.0));
                        RawHttpGetText(dev.IpAddress, 80, "/MainZone/index.put.asp?cmd0=PutMasterVolumeSet/" + db.ToString("0.0", CultureInfo.InvariantCulture), 1400);
                        return true;
                    }
                    RawHttpGetText(dev.IpAddress, 80, "/YamahaExtendedControl/v1/main/setVolume?volume=" + volume.ToString(CultureInfo.InvariantCulture), 1400);
                    return true;
                }
                catch { return false; }
            });
        }

        public async Task<bool> SetMuteAsync(bool mute)
        {
            AudioDevice dev = ActiveDevice;
            if (string.IsNullOrEmpty(dev.IpAddress)) return false;

            return await Task.Run(() =>
            {
                try
                {
                    if (dev.Protocol == "upnp")
                    {
                        SendUpnpSoap(dev.IpAddress, dev.Port, dev.UpnpRenderControlUrl,
                            "urn:schemas-upnp-org:service:RenderingControl:1", "SetMute",
                            "<u:SetMute xmlns:u=\"urn:schemas-upnp-org:service:RenderingControl:1\"><InstanceID>0</InstanceID><Channel>Master</Channel><DesiredMute>" + (mute ? "1" : "0") + "</DesiredMute></u:SetMute>", 1400);
                        return true;
                    }
                    if (dev.Protocol == "yamaha_xml")
                    {
                        RawHttpPostText(dev.IpAddress, 80, "/YamahaRemoteControl/ctrl", "text/xml; charset=utf-8", null,
                            "<YAMAHA_AV cmd=\"PUT\"><Main_Zone><Volume><Mute>" + (mute ? "On" : "Off") + "</Mute></Volume></Main_Zone></YAMAHA_AV>", 1400);
                        return true;
                    }
                    if (dev.Protocol == "denon_avr")
                    {
                        RawHttpGetText(dev.IpAddress, 80, "/MainZone/index.put.asp?cmd0=PutVolumeMute/" + (mute ? "on" : "off"), 1400);
                        return true;
                    }
                    RawHttpGetText(dev.IpAddress, 80, "/YamahaExtendedControl/v1/main/setMute?enable=" + (mute ? "true" : "false"), 1400);
                    return true;
                }
                catch { return false; }
            });
        }

        public async Task<bool> SetPlaybackAsync(string command)
        {
            AudioDevice dev = ActiveDevice;
            if (string.IsNullOrEmpty(dev.IpAddress) || string.IsNullOrEmpty(command)) return false;

            return await Task.Run(() =>
            {
                try
                {
                    if (dev.Protocol == "upnp")
                    {
                        if (string.IsNullOrEmpty(dev.UpnpAvTransportUrl)) return false;
                        string action;
                        string inner;
                        if (command == "play")
                        {
                            action = "Play";
                            inner = "<u:Play xmlns:u=\"urn:schemas-upnp-org:service:AVTransport:1\"><InstanceID>0</InstanceID><Speed>1</Speed></u:Play>";
                        }
                        else if (command == "pause")
                        {
                            action = "Pause";
                            inner = "<u:Pause xmlns:u=\"urn:schemas-upnp-org:service:AVTransport:1\"><InstanceID>0</InstanceID></u:Pause>";
                        }
                        else if (command == "previous")
                        {
                            action = "Previous";
                            inner = "<u:Previous xmlns:u=\"urn:schemas-upnp-org:service:AVTransport:1\"><InstanceID>0</InstanceID></u:Previous>";
                        }
                        else if (command == "next")
                        {
                            action = "Next";
                            inner = "<u:Next xmlns:u=\"urn:schemas-upnp-org:service:AVTransport:1\"><InstanceID>0</InstanceID></u:Next>";
                        }
                        else return false;

                        SendUpnpSoap(dev.IpAddress, dev.Port, dev.UpnpAvTransportUrl, "urn:schemas-upnp-org:service:AVTransport:1", action, inner, 1400);
                        return true;
                    }
                    if (dev.Protocol == "yamaha_xml")
                    {
                        string xmlCmd = "Pause";
                        if (command == "previous") xmlCmd = "Skip Rev";
                        else if (command == "next") xmlCmd = "Skip Fwd";
                        else if (command == "play") xmlCmd = "Play";
                        RawHttpPostText(dev.IpAddress, 80, "/YamahaRemoteControl/ctrl", "text/xml; charset=utf-8", null,
                            "<YAMAHA_AV cmd=\"PUT\"><Main_Zone><Play_Control><Playback>" + xmlCmd + "</Playback></Play_Control></Main_Zone></YAMAHA_AV>", 1400);
                        return true;
                    }
                    if (dev.Protocol == "musiccast")
                    {
                        RawHttpGetText(dev.IpAddress, 80, "/YamahaExtendedControl/v1/netusb/setPlayback?playback=" + Uri.EscapeDataString(command), 1400);
                        return true;
                    }
                    return false;
                }
                catch { return false; }
            });
        }

        public async Task<bool> SetPlayPositionAsync(int seconds)
        {
            AudioDevice dev = ActiveDevice;
            if (string.IsNullOrEmpty(dev.IpAddress)) return false;
            if (seconds < 0) seconds = 0;

            return await Task.Run(() =>
            {
                try
                {
                    if (dev.Protocol == "upnp" && !string.IsNullOrEmpty(dev.UpnpAvTransportUrl))
                    {
                        string target = FormatSecondsAsHms(seconds);
                        SendUpnpSoap(dev.IpAddress, dev.Port, dev.UpnpAvTransportUrl, "urn:schemas-upnp-org:service:AVTransport:1", "Seek",
                            "<u:Seek xmlns:u=\"urn:schemas-upnp-org:service:AVTransport:1\"><InstanceID>0</InstanceID><Unit>REL_TIME</Unit><Target>" + target + "</Target></u:Seek>", 1400);
                        return true;
                    }
                    if (dev.Protocol == "musiccast")
                    {
                        RawHttpGetText(dev.IpAddress, 80, "/YamahaExtendedControl/v1/netusb/setPlayPosition?position=" + seconds.ToString(CultureInfo.InvariantCulture), 1400);
                        return true;
                    }
                    return false;
                }
                catch { return false; }
            });
        }

        public async Task<byte[]> FetchAlbumArtAsync(string albumArtUrl)
        {
            AudioDevice dev = ActiveDevice;
            if (string.IsNullOrEmpty(dev.IpAddress) || string.IsNullOrEmpty(albumArtUrl)) return null;

            string trimmed = albumArtUrl.Trim();
            if (trimmed.Contains("..")) return null;

            string targetHost = dev.IpAddress;
            int targetPort = dev.Port;
            string targetPath = trimmed;

            if (dev.Protocol == "musiccast")
            {
                // Strict anti-SSRF for Yamaha MusicCast
                if (!trimmed.StartsWith("/YamahaRemoteControl/", StringComparison.OrdinalIgnoreCase)) return null;
                targetPort = 80;
            }
            else if (dev.Protocol == "upnp")
            {
                if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                {
                    // Allow ONLY same-LAN-host album art URLs (anti-SSRF!)
                    if (!ParseLanHttpUrl(trimmed, out targetHost, out targetPort, out targetPath)) return null;
                    if (!string.Equals(targetHost, dev.IpAddress, StringComparison.OrdinalIgnoreCase)) return null;
                }
                else if (!trimmed.StartsWith("/", StringComparison.Ordinal))
                {
                    return null;
                }
            }
            else
            {
                return null;
            }

            return await Task.Run(() =>
            {
                try
                {
                    return RawHttpRequestBytes(targetHost, targetPort, "GET", targetPath, null, null, null, 2000, 2 * 1024 * 1024);
                }
                catch { return null; }
            });
        }

        private static string SendUpnpSoap(string ip, int port, string controlPath, string serviceType, string action, string bodyInner, int timeoutMs)
        {
            string envelope =
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
                "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\">" +
                "<s:Body>" + bodyInner + "</s:Body></s:Envelope>";
            string extraHeader = "SOAPACTION: \"" + serviceType + "#" + action + "\"\r\n";
            return RawHttpPostText(ip, port, controlPath, "text/xml; charset=\"utf-8\"", extraHeader, envelope, timeoutMs);
        }

        private static string RawHttpGetText(string ip, int port, string path, int timeoutMs)
        {
            byte[] body = RawHttpRequestBytes(ip, port, "GET", path, null, null, null, timeoutMs, 256 * 1024);
            return body != null ? Encoding.UTF8.GetString(body) : "";
        }

        private static string RawHttpPostText(string ip, int port, string path, string contentType, string extraHeaders, string textBody, int timeoutMs)
        {
            byte[] payload = Encoding.UTF8.GetBytes(textBody ?? "");
            byte[] body = RawHttpRequestBytes(ip, port, "POST", path, contentType, extraHeaders, payload, timeoutMs, 256 * 1024);
            return body != null ? Encoding.UTF8.GetString(body) : "";
        }

        private static byte[] RawHttpRequestBytes(string ip, int port, string method, string path, string contentType, string extraHeaders, byte[] postBody, int timeoutMs, int maxBytes)
        {
            using (var tcp = new TcpClient())
            {
                IAsyncResult ar = tcp.BeginConnect(ip, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs))
                {
                    throw new TimeoutException("Connect timeout");
                }
                tcp.EndConnect(ar);
                tcp.SendTimeout = timeoutMs;
                tcp.ReceiveTimeout = timeoutMs;
                tcp.NoDelay = true;

                using (NetworkStream ns = tcp.GetStream())
                {
                    var req = new StringBuilder(220);
                    req.Append(method).Append(' ').Append(path).Append(" HTTP/1.1\r\n");
                    if (port == 80) req.Append("Host: ").Append(ip).Append("\r\n");
                    else req.Append("Host: ").Append(ip).Append(':').Append(port.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
                    req.Append("Connection: close\r\n");
                    if (!string.IsNullOrEmpty(extraHeaders)) req.Append(extraHeaders);
                    if (postBody != null)
                    {
                        if (!string.IsNullOrEmpty(contentType))
                            req.Append("Content-Type: ").Append(contentType).Append("\r\n");
                        req.Append("Content-Length: ").Append(postBody.Length.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
                    }
                    req.Append("\r\n");

                    byte[] hdrBytes = Encoding.ASCII.GetBytes(req.ToString());
                    ns.Write(hdrBytes, 0, hdrBytes.Length);
                    if (postBody != null && postBody.Length > 0)
                    {
                        ns.Write(postBody, 0, postBody.Length);
                    }

                    using (var raw = new MemoryStream(2048))
                    {
                        byte[] buf = new byte[4096];
                        int total = 0;
                        int n;
                        while ((n = ns.Read(buf, 0, buf.Length)) > 0)
                        {
                            total += n;
                            if (total > maxBytes + 8192) return null;
                            raw.Write(buf, 0, n);
                        }

                        byte[] all = raw.ToArray();
                        int sep = FindHeaderEnd(all);
                        if (sep < 0) return null;

                        string headers = Encoding.ASCII.GetString(all, 0, sep);
                        int bodyOffset = sep + 4;
                        int bodyLen = all.Length - bodyOffset;
                        if (bodyLen <= 0) return new byte[0];

                        if (headers.IndexOf("Transfer-Encoding: chunked", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            return DecodeChunked(all, bodyOffset, bodyLen);
                        }

                        byte[] result = new byte[bodyLen];
                        Buffer.BlockCopy(all, bodyOffset, result, 0, bodyLen);
                        return result;
                    }
                }
            }
        }

        private static bool ParseLanHttpUrl(string url, out string host, out int port, out string path)
        {
            host = "";
            port = 80;
            path = "/";
            if (string.IsNullOrEmpty(url)) return false;

            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri)) return false;
            if (!string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase)) return false;
            if (!AppConfig.IsPrivateLanIpv4(uri.Host)) return false;
            if (uri.Port < 1 || uri.Port > 65535) return false;

            host = uri.Host;
            port = uri.Port;
            path = string.IsNullOrEmpty(uri.PathAndQuery) ? "/" : uri.PathAndQuery;
            return !path.Contains("..");
        }

        private static string FindUpnpServiceControlUrl(string descXml, string serviceNameToken)
        {
            if (string.IsNullOrEmpty(descXml)) return "";
            int pos = 0;
            while (pos < descXml.Length)
            {
                int svcStart = descXml.IndexOf("<service>", pos, StringComparison.OrdinalIgnoreCase);
                if (svcStart < 0) break;
                int svcEnd = descXml.IndexOf("</service>", svcStart, StringComparison.OrdinalIgnoreCase);
                if (svcEnd < 0) break;

                string block = descXml.Substring(svcStart, svcEnd - svcStart);
                string svcType = ExtractXmlTag(block, "serviceType");
                if (svcType.IndexOf(serviceNameToken, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return ExtractXmlTag(block, "controlURL").Trim();
                }
                pos = svcEnd + 10;
            }
            return "";
        }

        private static string ResolveUpnpControlPath(string descPath, string controlUrl)
        {
            if (string.IsNullOrEmpty(controlUrl)) return "";
            if (controlUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                string h; int p; string rel;
                if (ParseLanHttpUrl(controlUrl, out h, out p, out rel)) return rel;
                return "";
            }
            if (controlUrl.StartsWith("/", StringComparison.Ordinal)) return AppConfig.SanitizeLocalPath(controlUrl);
            int lastSlash = (descPath ?? "/").LastIndexOf('/');
            string baseDir = lastSlash >= 0 ? descPath.Substring(0, lastSlash + 1) : "/";
            return AppConfig.SanitizeLocalPath(baseDir + controlUrl);
        }

        private static string ExtractHeaderValue(string headers, string name)
        {
            if (string.IsNullOrEmpty(headers)) return "";
            string prefix = name + ":";
            int idx = headers.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return "";
            idx += prefix.Length;
            int end = headers.IndexOf('\n', idx);
            if (end < 0) end = headers.Length;
            return headers.Substring(idx, end - idx).Trim('\r', ' ', '\t');
        }

        private static int ParseHmsToSeconds(string hms)
        {
            if (string.IsNullOrEmpty(hms)) return 0;
            string[] parts = hms.Trim().Split(':');
            if (parts.Length != 3) return 0;
            int h, m;
            double s;
            if (int.TryParse(parts[0], out h) && int.TryParse(parts[1], out m) &&
                double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out s))
            {
                return Math.Max(0, h * 3600 + m * 60 + (int)Math.Round(s));
            }
            return 0;
        }

        private static string FormatSecondsAsHms(int totalSec)
        {
            int h = totalSec / 3600;
            int m = (totalSec % 3600) / 60;
            int s = totalSec % 60;
            return h.ToString("00", CultureInfo.InvariantCulture) + ":" +
                   m.ToString("00", CultureInfo.InvariantCulture) + ":" +
                   s.ToString("00", CultureInfo.InvariantCulture);
        }

        private static string DecodeXmlEntities(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.IndexOf('&') < 0) return s;
            return s.Replace("&lt;", "<")
                    .Replace("&gt;", ">")
                    .Replace("&quot;", "\"")
                    .Replace("&apos;", "'")
                    .Replace("&amp;", "&");
        }

        private static int FindHeaderEnd(byte[] data)
        {
            int limit = data.Length - 3;
            for (int i = 0; i < limit; i++)
            {
                if (data[i] == 13 && data[i + 1] == 10 && data[i + 2] == 13 && data[i + 3] == 10)
                    return i;
            }
            return -1;
        }

        private static byte[] DecodeChunked(byte[] data, int offset, int length)
        {
            using (var ms = new MemoryStream(length))
            {
                int pos = offset;
                int end = offset + length;
                while (pos < end)
                {
                    int lineEnd = pos;
                    while (lineEnd + 1 < end && !(data[lineEnd] == 13 && data[lineEnd + 1] == 10)) lineEnd++;
                    if (lineEnd + 1 >= end) break;

                    string hex = Encoding.ASCII.GetString(data, pos, lineEnd - pos).Trim();
                    int semi = hex.IndexOf(';');
                    if (semi >= 0) hex = hex.Substring(0, semi);

                    int chunkSize;
                    if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out chunkSize) || chunkSize <= 0)
                        break;

                    pos = lineEnd + 2;
                    if (pos + chunkSize > end) chunkSize = end - pos;
                    ms.Write(data, pos, chunkSize);
                    pos += chunkSize + 2;
                }
                return ms.ToArray();
            }
        }

        private static string ExtractXmlTag(string xml, string tagName)
        {
            if (string.IsNullOrEmpty(xml) || string.IsNullOrEmpty(tagName)) return "";
            string openStart = "<" + tagName;
            string close = "</" + tagName + ">";
            int searchPos = 0;

            while (searchPos < xml.Length)
            {
                int s = xml.IndexOf(openStart, searchPos, StringComparison.OrdinalIgnoreCase);
                if (s < 0) return "";
                int afterName = s + openStart.Length;
                if (afterName >= xml.Length) return "";

                char nextCh = xml[afterName];
                if (nextCh != '>' && nextCh != ' ' && nextCh != '\t' && nextCh != '\r' && nextCh != '\n')
                {
                    // Matched a longer tag name prefix (e.g. <Power_Control> when looking for <Power>) -> keep searching
                    searchPos = afterName;
                    continue;
                }

                int gt = xml.IndexOf('>', afterName);
                if (gt < 0) return "";
                int contentStart = gt + 1;
                int e = xml.IndexOf(close, contentStart, StringComparison.OrdinalIgnoreCase);
                if (e < 0) return "";
                return xml.Substring(contentStart, e - contentStart);
            }
            return "";
        }

        private static List<IPAddress> GetActivePrivateLanAddresses()
        {
            var list = new List<IPAddress>();
            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < nics.Length; i++)
                {
                    NetworkInterface nic = nics[i];
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;

                    string desc = (nic.Description + " " + nic.Name).ToLowerInvariant();
                    if (desc.Contains("vpn") || desc.Contains("radmin") || desc.Contains("hamachi") ||
                        desc.Contains("zerotier") || desc.Contains("tailscale") || desc.Contains("virtual") ||
                        desc.Contains("hyper-v") || desc.Contains("vmware") || desc.Contains("wsl"))
                    {
                        continue;
                    }

                    IPInterfaceProperties props = nic.GetIPProperties();
                    foreach (UnicastIPAddressInformation uni in props.UnicastAddresses)
                    {
                        if (uni.Address.AddressFamily == AddressFamily.InterNetwork &&
                            AppConfig.IsPrivateLanIpv4(uni.Address.ToString()))
                        {
                            list.Add(uni.Address);
                        }
                    }
                }
            }
            catch { }
            return list;
        }
    }
}

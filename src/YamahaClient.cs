using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace YamahaFlyout
{
    internal sealed class YamahaState
    {
        public bool Connected { get; set; }
        public string IpAddress { get; set; }
        public string Protocol { get; set; }
        public string ModelName { get; set; }
        public bool IsPoweredOn { get; set; }
        public int Volume { get; set; }
        public int MaxVolume { get; set; }
        public bool IsMuted { get; set; }
        public bool IsDbVolume { get; set; }
        public double VolumeDb { get; set; }
        public string VolumeUnit { get; set; }
        public string ActiveInput { get; set; }

        // Net/USB / Spotify / AirPlay / Bluetooth playback metadata
        public string PlayInput { get; set; }
        public string PlaybackStatus { get; set; } // "play", "pause", "stop", "fast_reverse", "fast_forward"
        public string Track { get; set; }
        public string Artist { get; set; }
        public string Album { get; set; }
        public string AlbumArtUrl { get; set; }
        public int AlbumArtId { get; set; }
        public int PlayTimeSec { get; set; }
        public int TotalTimeSec { get; set; }
        public bool CanSeek { get; set; }

        public YamahaState()
        {
            Protocol = "musiccast";
            ModelName = "Yamaha";
            MaxVolume = 161;
            VolumeUnit = "dB";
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

        public string FormatVolumeDisplay()
        {
            if (IsMuted) return "Wycisz.";
            if (IsDbVolume)
            {
                // Format cleanly like "-31.0 dB" or "-31 dB"
                return VolumeDb.ToString("0.0", CultureInfo.InvariantCulture) + " dB";
            }
            return Volume.ToString(CultureInfo.InvariantCulture);
        }

        public string FormatInputName()
        {
            string raw = (ActiveInput ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(raw)) return "";
            switch (raw)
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
                default: return raw.Replace("_", " ").ToUpperInvariant();
            }
        }
    }

    internal sealed class DiscoveredDevice
    {
        public string IpAddress { get; set; }
        public string ModelName { get; set; }
        public string Protocol { get; set; }
    }

    #region YXC JSON DTOs
    [DataContract]
    internal sealed class YxcDeviceInfo
    {
        [DataMember(Name = "response_code")]
        public int ResponseCode { get; set; }

        [DataMember(Name = "model_name")]
        public string ModelName { get; set; }
    }

    [DataContract]
    internal sealed class YxcActualVolume
    {
        [DataMember(Name = "mode")]
        public string Mode { get; set; }

        [DataMember(Name = "value")]
        public double Value { get; set; }

        [DataMember(Name = "unit")]
        public string Unit { get; set; }
    }

    [DataContract]
    internal sealed class YxcMainStatus
    {
        [DataMember(Name = "response_code")]
        public int ResponseCode { get; set; }

        [DataMember(Name = "power")]
        public string Power { get; set; }

        [DataMember(Name = "volume")]
        public int Volume { get; set; }

        [DataMember(Name = "mute")]
        public bool Mute { get; set; }

        [DataMember(Name = "max_volume")]
        public int MaxVolume { get; set; }

        [DataMember(Name = "input")]
        public string Input { get; set; }

        [DataMember(Name = "actual_volume")]
        public YxcActualVolume ActualVolume { get; set; }
    }

    [DataContract]
    internal sealed class YxcPlayInfo
    {
        [DataMember(Name = "response_code")]
        public int ResponseCode { get; set; }

        [DataMember(Name = "input")]
        public string Input { get; set; }

        [DataMember(Name = "playback")]
        public string Playback { get; set; }

        [DataMember(Name = "play_time")]
        public int PlayTime { get; set; }

        [DataMember(Name = "total_time")]
        public int TotalTime { get; set; }

        [DataMember(Name = "artist")]
        public string Artist { get; set; }

        [DataMember(Name = "album")]
        public string Album { get; set; }

        [DataMember(Name = "track")]
        public string Track { get; set; }

        [DataMember(Name = "albumart_url")]
        public string AlbumArtUrl { get; set; }

        [DataMember(Name = "albumart_id")]
        public int AlbumArtId { get; set; }

        [DataMember(Name = "attribute")]
        public long Attribute { get; set; }
    }
    #endregion

    internal sealed class YamahaClient
    {
        private string _ip;
        private string _protocol; // "musiccast" or "xml"
        private string _cachedModelName;
        private readonly object _sync = new object();

        public string IpAddress
        {
            get { lock (_sync) { return _ip; } }
        }

        public string Protocol
        {
            get { lock (_sync) { return _protocol; } }
        }

        public string CachedModelName
        {
            get { lock (_sync) { return _cachedModelName; } }
        }

        public void Configure(string ip, string protocol, string cachedModel)
        {
            lock (_sync)
            {
                _ip = (ip ?? "").Trim();
                _protocol = string.IsNullOrEmpty(protocol) || protocol == "auto" ? "musiccast" : protocol;
                _cachedModelName = cachedModel ?? "";
            }
        }

        /// <summary>
        /// Auto-discovers a Yamaha MusicCast (or legacy XML) receiver on the local private LAN via SSDP.
        /// </summary>
        public async Task<DiscoveredDevice> DiscoverAsync(int timeoutMs)
        {
            return await Task.Run(() => DiscoverBlocking(timeoutMs));
        }

        private DiscoveredDevice DiscoverBlocking(int timeoutMs)
        {
            var candidateIps = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Send SSDP M-SEARCH on every active physical IPv4 interface (skipping VPN/loopback)
            var localAddrs = GetActivePrivateLanAddresses();
            if (localAddrs.Count == 0)
            {
                localAddrs.Add(IPAddress.Any);
            }

            byte[] searchMsg = Encoding.ASCII.GetBytes(
                "M-SEARCH * HTTP/1.1\r\n" +
                "HOST: 239.255.255.250:1900\r\n" +
                "MAN: \"ssdp:discover\"\r\n" +
                "MX: 2\r\n" +
                "ST: urn:schemas-upnp-org:device:MediaRenderer:1\r\n\r\n");

            byte[] searchAllMsg = Encoding.ASCII.GetBytes(
                "M-SEARCH * HTTP/1.1\r\n" +
                "HOST: 239.255.255.250:1900\r\n" +
                "MAN: \"ssdp:discover\"\r\n" +
                "MX: 2\r\n" +
                "ST: ssdp:all\r\n\r\n");

            var multicastEp = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);

            foreach (IPAddress localIp in localAddrs)
            {
                UdpClient udp = null;
                try
                {
                    udp = new UdpClient(new IPEndPoint(localIp, 0));
                    udp.Client.ReceiveTimeout = 600;
                    udp.Send(searchMsg, searchMsg.Length, multicastEp);
                    udp.Send(searchAllMsg, searchAllMsg.Length, multicastEp);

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
                            bool looksYamaha =
                                text.IndexOf("yamaha", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                text.IndexOf("musiccast", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                text.IndexOf("Network_Module", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                text.IndexOf(":49154/", StringComparison.OrdinalIgnoreCase) >= 0;

                            if (looksYamaha && seen.Add(ip))
                            {
                                // Prioritize obvious Yamaha matches at front
                                candidateIps.Insert(0, ip);
                            }
                            else if (text.IndexOf("MediaRenderer", StringComparison.OrdinalIgnoreCase) >= 0 && seen.Add(ip))
                            {
                                candidateIps.Add(ip);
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
                    if (udp != null)
                    {
                        try { udp.Close(); } catch { }
                    }
                }
            }

            // Probe discovered candidates directly via MusicCast YXC first, then legacy XML
            for (int i = 0; i < candidateIps.Count; i++)
            {
                DiscoveredDevice dev = ProbeBlocking(candidateIps[i]);
                if (dev != null) return dev;
            }

            return null;
        }

        public async Task<DiscoveredDevice> ProbeAsync(string ip)
        {
            return await Task.Run(() => ProbeBlocking(ip));
        }

        private DiscoveredDevice ProbeBlocking(string ip)
        {
            if (!AppConfig.IsPrivateLanIpv4(ip)) return null;

            // 1. MusicCast YXC JSON API (2015+ models, including RX-V4A)
            try
            {
                string json = HttpGet(ip, "/YamahaExtendedControl/v1/system/getDeviceInfo", 1500);
                var info = DeserializeJson<YxcDeviceInfo>(json);
                if (info != null && info.ResponseCode == 0 && !string.IsNullOrEmpty(info.ModelName))
                {
                    return new DiscoveredDevice
                    {
                        IpAddress = ip,
                        ModelName = info.ModelName.Trim(),
                        Protocol = "musiccast"
                    };
                }
            }
            catch { }

            // 2. Legacy Yamaha HTTP XML API (2010-2015 models)
            try
            {
                string xml = HttpPostXml(ip, "<YAMAHA_AV cmd=\"GET\"><System><Config>GetParam</Config></System></YAMAHA_AV>", 1500);
                if (!string.IsNullOrEmpty(xml) && xml.IndexOf("<YAMAHA_AV", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    string model = ExtractXmlTag(xml, "Model_Name");
                    if (string.IsNullOrEmpty(model)) model = "Yamaha Receiver";
                    return new DiscoveredDevice
                    {
                        IpAddress = ip,
                        ModelName = model.Trim(),
                        Protocol = "xml"
                    };
                }
            }
            catch { }

            return null;
        }

        public async Task<YamahaState> FetchStateAsync(bool includePlaybackInfo)
        {
            string ip;
            string proto;
            string model;
            lock (_sync)
            {
                ip = _ip;
                proto = _protocol;
                model = _cachedModelName;
            }

            if (string.IsNullOrEmpty(ip) || !AppConfig.IsPrivateLanIpv4(ip))
            {
                return new YamahaState { Connected = false, ModelName = string.IsNullOrEmpty(model) ? "Yamaha" : model };
            }

            return await Task.Run(() =>
            {
                if (string.Equals(proto, "xml", StringComparison.OrdinalIgnoreCase))
                {
                    return FetchXmlStateBlocking(ip, model, includePlaybackInfo);
                }
                return FetchMusicCastStateBlocking(ip, model, includePlaybackInfo);
            });
        }

        private YamahaState FetchMusicCastStateBlocking(string ip, string model, bool includePlaybackInfo)
        {
            var state = new YamahaState
            {
                IpAddress = ip,
                Protocol = "musiccast",
                ModelName = string.IsNullOrEmpty(model) ? "Yamaha" : model
            };

            try
            {
                if (string.IsNullOrEmpty(model))
                {
                    try
                    {
                        string devJson = HttpGet(ip, "/YamahaExtendedControl/v1/system/getDeviceInfo", 1500);
                        var info = DeserializeJson<YxcDeviceInfo>(devJson);
                        if (info != null && info.ResponseCode == 0 && !string.IsNullOrEmpty(info.ModelName))
                        {
                            state.ModelName = info.ModelName.Trim();
                            lock (_sync) { _cachedModelName = state.ModelName; }
                        }
                    }
                    catch { }
                }

                string stJson = HttpGet(ip, "/YamahaExtendedControl/v1/main/getStatus", 2000);
                var st = DeserializeJson<YxcMainStatus>(stJson);
                if (st == null || st.ResponseCode != 0)
                {
                    state.Connected = false;
                    return state;
                }

                state.Connected = true;
                state.IsPoweredOn = string.Equals(st.Power, "on", StringComparison.OrdinalIgnoreCase);
                state.Volume = st.Volume;
                state.MaxVolume = st.MaxVolume > 0 ? st.MaxVolume : 161;
                state.IsMuted = st.Mute;
                state.ActiveInput = st.Input ?? "";

                if (st.ActualVolume != null && string.Equals(st.ActualVolume.Mode, "db", StringComparison.OrdinalIgnoreCase))
                {
                    state.IsDbVolume = true;
                    state.VolumeDb = st.ActualVolume.Value;
                    state.VolumeUnit = string.IsNullOrEmpty(st.ActualVolume.Unit) ? "dB" : st.ActualVolume.Unit;
                }
                else if (st.ActualVolume != null)
                {
                    state.IsDbVolume = false;
                    state.VolumeDb = st.ActualVolume.Value;
                    state.VolumeUnit = st.ActualVolume.Unit ?? "";
                }
                else
                {
                    // Fallback calculation for standard RX-V receivers
                    state.IsDbVolume = state.MaxVolume >= 150;
                    state.VolumeDb = (state.Volume * 0.5) - 80.5;
                    state.VolumeUnit = "dB";
                }

                if (includePlaybackInfo)
                {
                    try
                    {
                        string playJson = HttpGet(ip, "/YamahaExtendedControl/v1/netusb/getPlayInfo", 1500);
                        var play = DeserializeJson<YxcPlayInfo>(playJson);
                        if (play != null && play.ResponseCode == 0)
                        {
                            state.PlayInput = play.Input ?? "";
                            state.PlaybackStatus = play.Playback ?? "stop";
                            state.Track = play.Track ?? "";
                            state.Artist = play.Artist ?? "";
                            state.Album = play.Album ?? "";
                            state.AlbumArtUrl = play.AlbumArtUrl ?? "";
                            state.AlbumArtId = play.AlbumArtId;
                            state.PlayTimeSec = play.PlayTime > 0 ? play.PlayTime : 0;
                            state.TotalTimeSec = play.TotalTime > 0 ? play.TotalTime : 0;
                            // YXC attribute bit 24 (0x01000000) or total_time > 0 indicates time seeking availability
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

        private YamahaState FetchXmlStateBlocking(string ip, string model, bool includePlaybackInfo)
        {
            var state = new YamahaState
            {
                IpAddress = ip,
                Protocol = "xml",
                ModelName = string.IsNullOrEmpty(model) ? "Yamaha" : model,
                MaxVolume = 161,
                IsDbVolume = true
            };

            try
            {
                string xml = HttpPostXml(ip, "<YAMAHA_AV cmd=\"GET\"><Main_Zone><Basic_Status>GetParam</Basic_Status></Main_Zone></YAMAHA_AV>", 2000);
                if (string.IsNullOrEmpty(xml))
                {
                    state.Connected = false;
                    return state;
                }

                state.Connected = true;
                string power = ExtractXmlTag(xml, "Power");
                state.IsPoweredOn = string.Equals(power, "On", StringComparison.OrdinalIgnoreCase);

                string mute = ExtractXmlTag(xml, "Mute");
                state.IsMuted = string.Equals(mute, "On", StringComparison.OrdinalIgnoreCase);

                string input = ExtractXmlTag(xml, "Input_Sel");
                state.ActiveInput = input ?? "";

                string volVal = ExtractXmlTag(xml, "Val");
                int tenthsDb;
                if (int.TryParse(volVal, out tenthsDb))
                {
                    state.VolumeDb = tenthsDb / 10.0;
                    int raw = (int)Math.Round((state.VolumeDb + 80.5) * 2.0);
                    state.Volume = Math.Max(0, Math.Min(state.MaxVolume, raw));
                }

                if (includePlaybackInfo)
                {
                    try
                    {
                        string pXml = HttpPostXml(ip, "<YAMAHA_AV cmd=\"GET\"><NET_RADIO><Play_Info>GetParam</Play_Info></NET_RADIO></YAMAHA_AV>", 1200);
                        string pb = ExtractXmlTag(pXml, "Playback_Info");
                        if (!string.IsNullOrEmpty(pb))
                        {
                            state.PlaybackStatus = pb.ToLowerInvariant();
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
            string ip = IpAddress;
            string proto = Protocol;
            if (string.IsNullOrEmpty(ip)) return false;

            return await Task.Run(() =>
            {
                try
                {
                    if (proto == "xml")
                    {
                        string val = on ? "On" : "Standby";
                        HttpPostXml(ip, "<YAMAHA_AV cmd=\"PUT\"><Main_Zone><Power_Control><Power>" + val + "</Power></Power_Control></Main_Zone></YAMAHA_AV>", 2000);
                        return true;
                    }
                    string p = on ? "on" : "standby";
                    HttpGet(ip, "/YamahaExtendedControl/v1/main/setPower?power=" + p, 2000);
                    return true;
                }
                catch { return false; }
            });
        }

        public async Task<bool> SetVolumeAsync(int volume)
        {
            string ip = IpAddress;
            string proto = Protocol;
            if (string.IsNullOrEmpty(ip)) return false;

            return await Task.Run(() =>
            {
                try
                {
                    if (proto == "xml")
                    {
                        int tenths = (int)Math.Round(((volume * 0.5) - 80.5) * 10.0);
                        HttpPostXml(ip,
                            "<YAMAHA_AV cmd=\"PUT\"><Main_Zone><Volume><Lvl><Val>" + tenths.ToString(CultureInfo.InvariantCulture) + "</Val><Exp>1</Exp><Unit>dB</Unit></Lvl></Volume></Main_Zone></YAMAHA_AV>",
                            1800);
                        return true;
                    }
                    HttpGet(ip, "/YamahaExtendedControl/v1/main/setVolume?volume=" + volume.ToString(CultureInfo.InvariantCulture), 1800);
                    return true;
                }
                catch { return false; }
            });
        }

        public async Task<bool> SetMuteAsync(bool mute)
        {
            string ip = IpAddress;
            string proto = Protocol;
            if (string.IsNullOrEmpty(ip)) return false;

            return await Task.Run(() =>
            {
                try
                {
                    if (proto == "xml")
                    {
                        string val = mute ? "On" : "Off";
                        HttpPostXml(ip, "<YAMAHA_AV cmd=\"PUT\"><Main_Zone><Volume><Mute>" + val + "</Mute></Volume></Main_Zone></YAMAHA_AV>", 1800);
                        return true;
                    }
                    string m = mute ? "true" : "false";
                    HttpGet(ip, "/YamahaExtendedControl/v1/main/setMute?enable=" + m, 1800);
                    return true;
                }
                catch { return false; }
            });
        }

        /// <summary>
        /// Valid commands: play_pause, play, pause, stop, previous, next,
        /// fast_reverse_start, fast_reverse_end, fast_forward_start, fast_forward_end
        /// </summary>
        public async Task<bool> SetPlaybackAsync(string command)
        {
            string ip = IpAddress;
            string proto = Protocol;
            if (string.IsNullOrEmpty(ip) || string.IsNullOrEmpty(command)) return false;

            return await Task.Run(() =>
            {
                try
                {
                    if (proto == "xml")
                    {
                        string xmlCmd = "Pause";
                        if (command == "previous") xmlCmd = "Skip Rev";
                        else if (command == "next") xmlCmd = "Skip Fwd";
                        else if (command == "play") xmlCmd = "Play";
                        else if (command == "play_pause") xmlCmd = "Pause";
                        HttpPostXml(ip, "<YAMAHA_AV cmd=\"PUT\"><Main_Zone><Play_Control><Playback>" + xmlCmd + "</Playback></Play_Control></Main_Zone></YAMAHA_AV>", 1800);
                        return true;
                    }
                    HttpGet(ip, "/YamahaExtendedControl/v1/netusb/setPlayback?playback=" + Uri.EscapeDataString(command), 1800);
                    return true;
                }
                catch { return false; }
            });
        }

        public async Task<bool> SetPlayPositionAsync(int seconds)
        {
            string ip = IpAddress;
            string proto = Protocol;
            if (string.IsNullOrEmpty(ip) || proto == "xml") return false;
            if (seconds < 0) seconds = 0;

            return await Task.Run(() =>
            {
                try
                {
                    HttpGet(ip, "/YamahaExtendedControl/v1/netusb/setPlayPosition?position=" + seconds.ToString(CultureInfo.InvariantCulture), 1800);
                    return true;
                }
                catch { return false; }
            });
        }

        public async Task<byte[]> FetchAlbumArtAsync(string albumArtUrl)
        {
            string ip = IpAddress;
            if (string.IsNullOrEmpty(ip) || string.IsNullOrEmpty(albumArtUrl)) return null;

            string trimmed = albumArtUrl.Trim();
            if (!trimmed.StartsWith("/YamahaRemoteControl/", StringComparison.OrdinalIgnoreCase) || trimmed.Contains(".."))
            {
                return null;
            }

            return await Task.Run(() =>
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create("http://" + ip + trimmed);
                    req.Method = "GET";
                    req.Timeout = 2500;
                    req.ReadWriteTimeout = 2500;
                    req.KeepAlive = false;
                    req.Proxy = null;

                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var stream = resp.GetResponseStream())
                    using (var ms = new MemoryStream())
                    {
                        byte[] buf = new byte[8192];
                        int total = 0;
                        int read;
                        while ((read = stream.Read(buf, 0, buf.Length)) > 0)
                        {
                            total += read;
                            if (total > 2 * 1024 * 1024) return null; // 2 MB cap
                            ms.Write(buf, 0, read);
                        }
                        return ms.ToArray();
                    }
                }
                catch
                {
                    return null;
                }
            });
        }

        private static string HttpGet(string ip, string path, int timeoutMs)
        {
            var req = (HttpWebRequest)WebRequest.Create("http://" + ip + path);
            req.Method = "GET";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.KeepAlive = false;
            req.Proxy = null;

            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var stream = resp.GetResponseStream())
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }

        private static string HttpPostXml(string ip, string xmlBody, int timeoutMs)
        {
            var req = (HttpWebRequest)WebRequest.Create("http://" + ip + "/YamahaRemoteControl/ctrl");
            req.Method = "POST";
            req.ContentType = "text/xml; charset=utf-8";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.KeepAlive = false;
            req.Proxy = null;

            byte[] payload = Encoding.UTF8.GetBytes(xmlBody);
            req.ContentLength = payload.Length;
            using (var reqStream = req.GetRequestStream())
            {
                reqStream.Write(payload, 0, payload.Length);
            }

            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var stream = resp.GetResponseStream())
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }

        private static T DeserializeJson<T>(string json) where T : class
        {
            if (string.IsNullOrEmpty(json)) return null;
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            using (var ms = new MemoryStream(bytes))
            {
                var ser = new DataContractJsonSerializer(typeof(T));
                return ser.ReadObject(ms) as T;
            }
        }

        private static string ExtractXmlTag(string xml, string tagName)
        {
            if (string.IsNullOrEmpty(xml)) return "";
            var m = Regex.Match(xml, "<" + tagName + ">([^<]*)</" + tagName + ">", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : "";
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

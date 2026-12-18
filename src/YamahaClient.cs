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

        public bool IsNetUsbInput()
        {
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

    /// <summary>
    /// Zero-overhead LAN Yamaha client using raw TcpClient HTTP/1.1 instead of HttpWebRequest.
    /// Completely avoids loading System.Xml (~8.7 MB), System.Configuration, System.Core (~10.5 MB),
    /// Regex engine, and ServicePointManager background threads.
    /// </summary>
    internal sealed class YamahaClient
    {
        private string _ip;
        private string _protocol;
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

        public void Configure(string ip, string protocol, string cachedModel)
        {
            lock (_sync)
            {
                _ip = (ip ?? "").Trim();
                _protocol = string.IsNullOrEmpty(protocol) || protocol == "auto" ? "musiccast" : protocol;
                _cachedModelName = cachedModel ?? "";
            }
        }

        public async Task<DiscoveredDevice> DiscoverAsync(int timeoutMs)
        {
            return await Task.Run(() => DiscoverBlocking(timeoutMs));
        }

        private DiscoveredDevice DiscoverBlocking(int timeoutMs)
        {
            var candidateIps = new List<string>();
            var seen = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            var localAddrs = GetActivePrivateLanAddresses();
            if (localAddrs.Count == 0) localAddrs.Add(IPAddress.Any);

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

                            if (looksYamaha && !seen.ContainsKey(ip))
                            {
                                seen[ip] = true;
                                candidateIps.Insert(0, ip);
                            }
                            else if (text.IndexOf("MediaRenderer", StringComparison.OrdinalIgnoreCase) >= 0 && !seen.ContainsKey(ip))
                            {
                                seen[ip] = true;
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
                    if (udp != null) { try { udp.Close(); } catch { } }
                }
            }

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

            try
            {
                string json = RawHttpGetText(ip, "/YamahaExtendedControl/v1/system/getDeviceInfo", 1400);
                var obj = MiniJson.ParseObject(json);
                if (obj != null && MiniJson.GetInt(obj, "response_code", -1) == 0)
                {
                    string model = MiniJson.GetString(obj, "model_name", "");
                    if (!string.IsNullOrEmpty(model))
                    {
                        return new DiscoveredDevice
                        {
                            IpAddress = ip,
                            ModelName = model.Trim(),
                            Protocol = "musiccast"
                        };
                    }
                }
            }
            catch { }

            try
            {
                string xml = RawHttpPostXml(ip, "<YAMAHA_AV cmd=\"GET\"><System><Config>GetParam</Config></System></YAMAHA_AV>", 1400);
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
                        string devJson = RawHttpGetText(ip, "/YamahaExtendedControl/v1/system/getDeviceInfo", 1400);
                        var info = MiniJson.ParseObject(devJson);
                        if (info != null && MiniJson.GetInt(info, "response_code", -1) == 0)
                        {
                            string m = MiniJson.GetString(info, "model_name", "");
                            if (!string.IsNullOrEmpty(m))
                            {
                                state.ModelName = m.Trim();
                                lock (_sync) { _cachedModelName = state.ModelName; }
                            }
                        }
                    }
                    catch { }
                }

                string stJson = RawHttpGetText(ip, "/YamahaExtendedControl/v1/main/getStatus", 1600);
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
                        string playJson = RawHttpGetText(ip, "/YamahaExtendedControl/v1/netusb/getPlayInfo", 1400);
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
                string xml = RawHttpPostXml(ip, "<YAMAHA_AV cmd=\"GET\"><Main_Zone><Basic_Status>GetParam</Basic_Status></Main_Zone></YAMAHA_AV>", 1600);
                if (string.IsNullOrEmpty(xml))
                {
                    state.Connected = false;
                    return state;
                }

                state.Connected = true;
                state.IsPoweredOn = string.Equals(ExtractXmlTag(xml, "Power"), "On", StringComparison.OrdinalIgnoreCase);
                state.IsMuted = string.Equals(ExtractXmlTag(xml, "Mute"), "On", StringComparison.OrdinalIgnoreCase);
                state.ActiveInput = ExtractXmlTag(xml, "Input_Sel");

                int tenthsDb;
                if (int.TryParse(ExtractXmlTag(xml, "Val"), out tenthsDb))
                {
                    state.VolumeDb = tenthsDb / 10.0;
                    int raw = (int)Math.Round((state.VolumeDb + 80.5) * 2.0);
                    state.Volume = Math.Max(0, Math.Min(state.MaxVolume, raw));
                }

                if (includePlaybackInfo)
                {
                    try
                    {
                        string pXml = RawHttpPostXml(ip, "<YAMAHA_AV cmd=\"GET\"><NET_RADIO><Play_Info>GetParam</Play_Info></NET_RADIO></YAMAHA_AV>", 1200);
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
                        RawHttpPostXml(ip, "<YAMAHA_AV cmd=\"PUT\"><Main_Zone><Power_Control><Power>" + val + "</Power></Power_Control></Main_Zone></YAMAHA_AV>", 1600);
                        return true;
                    }
                    RawHttpGetText(ip, "/YamahaExtendedControl/v1/main/setPower?power=" + (on ? "on" : "standby"), 1600);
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
                        RawHttpPostXml(ip,
                            "<YAMAHA_AV cmd=\"PUT\"><Main_Zone><Volume><Lvl><Val>" + tenths.ToString(CultureInfo.InvariantCulture) + "</Val><Exp>1</Exp><Unit>dB</Unit></Lvl></Volume></Main_Zone></YAMAHA_AV>",
                            1400);
                        return true;
                    }
                    RawHttpGetText(ip, "/YamahaExtendedControl/v1/main/setVolume?volume=" + volume.ToString(CultureInfo.InvariantCulture), 1400);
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
                        RawHttpPostXml(ip, "<YAMAHA_AV cmd=\"PUT\"><Main_Zone><Volume><Mute>" + (mute ? "On" : "Off") + "</Mute></Volume></Main_Zone></YAMAHA_AV>", 1400);
                        return true;
                    }
                    RawHttpGetText(ip, "/YamahaExtendedControl/v1/main/setMute?enable=" + (mute ? "true" : "false"), 1400);
                    return true;
                }
                catch { return false; }
            });
        }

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
                        RawHttpPostXml(ip, "<YAMAHA_AV cmd=\"PUT\"><Main_Zone><Play_Control><Playback>" + xmlCmd + "</Playback></Play_Control></Main_Zone></YAMAHA_AV>", 1400);
                        return true;
                    }
                    RawHttpGetText(ip, "/YamahaExtendedControl/v1/netusb/setPlayback?playback=" + Uri.EscapeDataString(command), 1400);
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
                    RawHttpGetText(ip, "/YamahaExtendedControl/v1/netusb/setPlayPosition?position=" + seconds.ToString(CultureInfo.InvariantCulture), 1400);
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
                    return RawHttpRequestBytes(ip, "GET", trimmed, null, null, 2200, 2 * 1024 * 1024);
                }
                catch { return null; }
            });
        }

        private static string RawHttpGetText(string ip, string path, int timeoutMs)
        {
            byte[] body = RawHttpRequestBytes(ip, "GET", path, null, null, timeoutMs, 256 * 1024);
            return body != null ? Encoding.UTF8.GetString(body) : "";
        }

        private static string RawHttpPostXml(string ip, string xmlBody, int timeoutMs)
        {
            byte[] payload = Encoding.UTF8.GetBytes(xmlBody);
            byte[] body = RawHttpRequestBytes(ip, "POST", "/YamahaRemoteControl/ctrl", "text/xml; charset=utf-8", payload, timeoutMs, 256 * 1024);
            return body != null ? Encoding.UTF8.GetString(body) : "";
        }

        private static byte[] RawHttpRequestBytes(string ip, string method, string path, string contentType, byte[] postBody, int timeoutMs, int maxBytes)
        {
            using (var tcp = new TcpClient())
            {
                IAsyncResult ar = tcp.BeginConnect(ip, 80, null, null);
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
                    var req = new StringBuilder(160);
                    req.Append(method).Append(' ').Append(path).Append(" HTTP/1.1\r\n");
                    req.Append("Host: ").Append(ip).Append("\r\n");
                    req.Append("Connection: close\r\n");
                    if (postBody != null)
                    {
                        if (!string.IsNullOrEmpty(contentType))
                        {
                            req.Append("Content-Type: ").Append(contentType).Append("\r\n");
                        }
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
            if (string.IsNullOrEmpty(xml)) return "";
            string open = "<" + tagName + ">";
            string close = "</" + tagName + ">";
            int s = xml.IndexOf(open, StringComparison.OrdinalIgnoreCase);
            if (s < 0) return "";
            s += open.Length;
            int e = xml.IndexOf(close, s, StringComparison.OrdinalIgnoreCase);
            if (e < 0) return "";
            return xml.Substring(s, e - s);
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

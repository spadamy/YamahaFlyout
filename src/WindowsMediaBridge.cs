using System;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace YamahaFlyout
{
    internal sealed class WindowsMediaSnapshot
    {
        public bool HasSession { get; set; }
        public string SourceAppId { get; set; }
        public string AppDisplayName { get; set; }
        public string Title { get; set; }
        public string Artist { get; set; }
        public string Album { get; set; }
        public bool IsPlaying { get; set; }
        public string PlaybackStatus { get; set; } // "play", "pause", "stop"
        public int PositionSec { get; set; }
        public int DurationSec { get; set; }
        public bool CanSeek { get; set; }
        public string ThumbnailKey { get; set; }

        public WindowsMediaSnapshot()
        {
            SourceAppId = "";
            AppDisplayName = "";
            Title = "";
            Artist = "";
            Album = "";
            PlaybackStatus = "stop";
            ThumbnailKey = "";
        }
    }

    /// <summary>
    /// Zero-idle-overhead Windows 10/11 SMTC (GlobalSystemMediaTransportControls) bridge.
    /// Uses pure built-in WinRT metadata (zero Windows SDK / zero NuGet / zero System.Runtime.WindowsRuntime).
    /// Lazily initialized only when the flyout opens; never subscribes to background events or polls while closed.
    /// </summary>
    internal sealed class WindowsMediaBridge
    {
        private GlobalSystemMediaTransportControlsSessionManager _manager;
        private bool _initFailed;

        public void ReleaseIdleResources()
        {
            _manager = null;
        }

        private static Task<T> AwaitWinRt<T>(IAsyncOperation<T> op)
        {
            var tcs = new TaskCompletionSource<T>();
            if (op == null)
            {
                tcs.SetResult(default(T));
                return tcs.Task;
            }
            op.Completed = (info, status) =>
            {
                try
                {
                    if (status == AsyncStatus.Completed)
                        tcs.TrySetResult(info.GetResults());
                    else if (status == AsyncStatus.Canceled)
                        tcs.TrySetCanceled();
                    else
                        tcs.TrySetException(info.ErrorCode ?? new Exception("WinRT operation failed"));
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            };
            return tcs.Task;
        }

        private async Task<GlobalSystemMediaTransportControlsSessionManager> GetManagerAsync()
        {
            if (_manager != null) return _manager;
            if (_initFailed) return null;

            try
            {
                _manager = await AwaitWinRt(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
                return _manager;
            }
            catch
            {
                _initFailed = true;
                return null;
            }
        }

        private async Task<GlobalSystemMediaTransportControlsSession> GetBestSessionAsync()
        {
            var mgr = await GetManagerAsync();
            if (mgr == null) return null;

            try
            {
                var current = mgr.GetCurrentSession();
                if (current != null)
                {
                    var pb = current.GetPlaybackInfo();
                    if (pb != null && pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    {
                        return current;
                    }
                }

                var all = mgr.GetSessions();
                if (all != null)
                {
                    for (int i = 0; i < all.Count; i++)
                    {
                        var s = all[i];
                        var pb = s.GetPlaybackInfo();
                        if (pb != null && pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                        {
                            return s;
                        }
                    }
                }

                if (current != null) return current;
                if (all != null && all.Count > 0) return all[0];
            }
            catch { }

            return null;
        }

        public async Task<WindowsMediaSnapshot> QueryAsync()
        {
            var snap = new WindowsMediaSnapshot();
            var session = await GetBestSessionAsync();
            if (session == null) return snap;

            try
            {
                string appId = session.SourceAppUserModelId ?? "";
                var pbInfo = session.GetPlaybackInfo();
                var props = await AwaitWinRt(session.TryGetMediaPropertiesAsync());

                string title = (props != null && props.Title != null) ? props.Title.Trim() : "";
                string artist = (props != null && props.Artist != null) ? props.Artist.Trim() : "";
                string album = (props != null && props.AlbumTitle != null) ? props.AlbumTitle.Trim() : "";

                if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(artist))
                {
                    return snap;
                }

                snap.HasSession = true;
                snap.SourceAppId = appId;
                snap.AppDisplayName = FormatAppName(appId);
                snap.Title = title;
                snap.Artist = artist;
                snap.Album = album;
                snap.ThumbnailKey = "smtc|" + appId + "|" + title + "|" + artist + "|" + album;

                if (pbInfo != null)
                {
                    switch (pbInfo.PlaybackStatus)
                    {
                        case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing:
                            snap.IsPlaying = true;
                            snap.PlaybackStatus = "play";
                            break;
                        case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused:
                            snap.IsPlaying = false;
                            snap.PlaybackStatus = "pause";
                            break;
                        default:
                            snap.IsPlaying = false;
                            snap.PlaybackStatus = "stop";
                            break;
                    }
                }

                try
                {
                    var tl = session.GetTimelineProperties();
                    if (tl != null && tl.EndTime > tl.StartTime)
                    {
                        TimeSpan duration = tl.EndTime - tl.StartTime;
                        if (duration.TotalSeconds >= 1 && duration.TotalSeconds < 24 * 3600)
                        {
                            TimeSpan pos = tl.Position - tl.StartTime;
                            if (snap.IsPlaying && tl.LastUpdatedTime > DateTimeOffset.MinValue)
                            {
                                TimeSpan drift = DateTimeOffset.UtcNow - tl.LastUpdatedTime;
                                if (drift.TotalSeconds > 0 && drift.TotalSeconds < 3600)
                                {
                                    pos += drift;
                                }
                            }
                            if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
                            if (pos > duration) pos = duration;

                            snap.DurationSec = (int)Math.Round(duration.TotalSeconds);
                            snap.PositionSec = (int)Math.Round(pos.TotalSeconds);
                            snap.CanSeek = true;
                        }
                    }
                }
                catch { }
            }
            catch
            {
                snap.HasSession = false;
            }

            return snap;
        }

        public async Task<byte[]> FetchThumbnailBytesAsync()
        {
            var session = await GetBestSessionAsync();
            if (session == null) return null;

            try
            {
                var props = await AwaitWinRt(session.TryGetMediaPropertiesAsync());
                if (props == null || props.Thumbnail == null) return null;

                using (IRandomAccessStreamWithContentType winStream = await AwaitWinRt(props.Thumbnail.OpenReadAsync()))
                {
                    if (winStream == null) return null;
                    ulong size64 = winStream.Size;
                    if (size64 == 0 || size64 > 3 * 1024 * 1024) return null;
                    uint size = (uint)size64;

                    using (var input = winStream.GetInputStreamAt(0))
                    using (var reader = new DataReader(input))
                    {
                        uint loaded = await AwaitWinRt<uint>(reader.LoadAsync(size));
                        if (loaded == 0) return null;
                        byte[] bytes = new byte[loaded];
                        reader.ReadBytes(bytes);
                        return bytes;
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        public async Task<bool> SetPlayingAsync(bool play)
        {
            var session = await GetBestSessionAsync();
            if (session == null) return false;
            try
            {
                bool ok = play
                    ? await AwaitWinRt(session.TryPlayAsync())
                    : await AwaitWinRt(session.TryPauseAsync());
                if (!ok)
                {
                    ok = await AwaitWinRt(session.TryTogglePlayPauseAsync());
                }
                return ok;
            }
            catch { return false; }
        }

        public async Task<bool> TogglePlayPauseAsync()
        {
            var session = await GetBestSessionAsync();
            if (session == null) return false;
            try
            {
                return await AwaitWinRt(session.TryTogglePlayPauseAsync());
            }
            catch { return false; }
        }

        public async Task<bool> SkipPreviousAsync()
        {
            var session = await GetBestSessionAsync();
            if (session == null) return false;
            try
            {
                return await AwaitWinRt(session.TrySkipPreviousAsync());
            }
            catch { return false; }
        }

        public async Task<bool> SkipNextAsync()
        {
            var session = await GetBestSessionAsync();
            if (session == null) return false;
            try
            {
                return await AwaitWinRt(session.TrySkipNextAsync());
            }
            catch { return false; }
        }

        public async Task<bool> SeekSecondsAsync(int targetSeconds)
        {
            var session = await GetBestSessionAsync();
            if (session == null) return false;
            try
            {
                var tl = session.GetTimelineProperties();
                TimeSpan start = tl != null ? tl.StartTime : TimeSpan.Zero;
                TimeSpan end = tl != null ? tl.EndTime : TimeSpan.Zero;
                TimeSpan target = start + TimeSpan.FromSeconds(Math.Max(0, targetSeconds));
                if (end > start && target > end) target = end;
                return await AwaitWinRt(session.TryChangePlaybackPositionAsync(target.Ticks));
            }
            catch { return false; }
        }

        public async Task<bool> NudgeSecondsAsync(int deltaSeconds)
        {
            var session = await GetBestSessionAsync();
            if (session == null) return false;
            try
            {
                var tl = session.GetTimelineProperties();
                if (tl == null || tl.EndTime <= tl.StartTime) return false;

                TimeSpan pos = tl.Position;
                var pb = session.GetPlaybackInfo();
                if (pb != null && pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing &&
                    tl.LastUpdatedTime > DateTimeOffset.MinValue)
                {
                    TimeSpan drift = DateTimeOffset.UtcNow - tl.LastUpdatedTime;
                    if (drift.TotalSeconds > 0 && drift.TotalSeconds < 3600) pos += drift;
                }

                TimeSpan target = pos + TimeSpan.FromSeconds(deltaSeconds);
                if (target < tl.StartTime) target = tl.StartTime;
                if (target > tl.EndTime) target = tl.EndTime;

                return await AwaitWinRt(session.TryChangePlaybackPositionAsync(target.Ticks));
            }
            catch { return false; }
        }

        private static string FormatAppName(string appId)
        {
            if (string.IsNullOrEmpty(appId)) return "Windows";
            string lower = appId.ToLowerInvariant();

            if (lower.Contains("spotify")) return "Spotify";
            if (lower.Contains("operagx") || lower.Contains("opera gx")) return "Opera GX";
            if (lower.Contains("opera")) return "Opera";
            if (lower.Contains("chrome")) return "Chrome";
            if (lower.Contains("msedge") || lower.Contains("edge")) return "Edge";
            if (lower.Contains("firefox")) return "Firefox";
            if (lower.Contains("brave")) return "Brave";
            if (lower.Contains("vivaldi")) return "Vivaldi";
            if (lower.Contains("applemusic") || lower.Contains("apple.music")) return "Apple Music";
            if (lower.Contains("tidal")) return "TIDAL";
            if (lower.Contains("deezer")) return "Deezer";
            if (lower.Contains("amazonmusic") || lower.Contains("amazon.music")) return "Amazon Music";
            if (lower.Contains("qobuz")) return "Qobuz";
            if (lower.Contains("soundcloud")) return "SoundCloud";
            if (lower.Contains("youtubemusic") || lower.Contains("ytmusic")) return "YouTube Music";
            if (lower.Contains("vlc")) return "VLC";
            if (lower.Contains("winamp")) return "Winamp";
            if (lower.Contains("foobar")) return "foobar2000";
            if (lower.Contains("aimp")) return "AIMP";
            if (lower.Contains("zunemusic") || lower.Contains("mediaplayer")) return "Media Player";

            string cleaned = appId;
            int bang = cleaned.IndexOf('!');
            if (bang > 0) cleaned = cleaned.Substring(0, bang);
            int slash = cleaned.LastIndexOf('\\');
            if (slash >= 0 && slash + 1 < cleaned.Length) cleaned = cleaned.Substring(slash + 1);
            if (cleaned.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned.Substring(0, cleaned.Length - 4);
            }
            int underscore = cleaned.IndexOf('_');
            if (underscore > 0) cleaned = cleaned.Substring(0, underscore);
            int dot = cleaned.LastIndexOf('.');
            if (dot >= 0 && dot + 1 < cleaned.Length && cleaned.Length > 14)
            {
                cleaned = cleaned.Substring(dot + 1);
            }
            return string.IsNullOrEmpty(cleaned) ? "Windows" : cleaned;
        }
    }
}

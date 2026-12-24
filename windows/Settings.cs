using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Zrmm
{
    public sealed class CameraDefinition
    {
        public string Id = "", Name = "", Url = "", OriginalUrl = "", Username = "", Password = "";
        public bool Enabled = true;
        public CameraDefinition Copy() { return (CameraDefinition)MemberwiseClone(); }
        internal void Validate()
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(Id ?? "", "^[a-f0-9]{32}$") || String.IsNullOrWhiteSpace(Name) || Name.Length > 80 ||
                new[] {Name, Url, OriginalUrl, Username, Password}.Any(value => value == null || value.Any(Char.IsControl)) ||
                Url.Length > 2048 || OriginalUrl.Length > 2048 || Username.Length > 1024 || Password.Length > 1024)
                throw new InvalidOperationException(I18n.T("مشخصات دوربین معتبر نیست."));
            foreach (string value in new[] {Url, OriginalUrl})
            {
                if (value.Length == 0 && value == OriginalUrl && Url.Length != 0) continue;
                Uri link;
                if (!Uri.TryCreate(value, UriKind.Absolute, out link) || (link.Scheme != "http" && link.Scheme != "https") || link.UserInfo.Length != 0)
                    throw new InvalidOperationException(I18n.T("لینک دوربین باید HTTP یا HTTPS باشد؛ نام کاربری و رمز را جدا وارد کنید."));
            }
        }
    }

    public sealed class VideoSource
    {
        public string Id = "", Name = "", Kind = "obs", Address = "";
        public bool Enabled = true, Preview = true;

        public VideoSource Copy() { return (VideoSource)MemberwiseClone(); }

        internal void Validate()
        {
            if (!Regex.IsMatch(Id ?? "", "^[a-f0-9]{32}$") || String.IsNullOrWhiteSpace(Name) || Name.Length > 80 ||
                Name.Any(Char.IsControl) || Address == null || Address.Length > 2048 || Address.Any(Char.IsControl))
                throw new InvalidOperationException(I18n.T("مشخصات سورس تصویر معتبر نیست."));
            if (Kind == "obs") return;
            if (Kind == "device" && Address.Length > 0 && !Address.Contains(":audio=")) return;
            if (Kind == "screen" && Address.Length > 0) return;
            Uri link;
            if (Kind == "network" && Uri.TryCreate(Address, UriKind.Absolute, out link) && link.Host.Length > 0 &&
                (link.Scheme == "rtmp" || link.Scheme == "rtmps" || link.Scheme == "rtsp" || link.Scheme == "rtsps")) return;
            throw new InvalidOperationException(I18n.T("ورودی تصویر معتبر نیست."));
        }
    }

    public sealed class VideoSourceList
    {
        public const int Limit = 24;
        public string Selected = "00000000000000000000000000000001";
        public VideoSource[] Items = {new VideoSource {Id = "00000000000000000000000000000001", Name = "OBS"}};
        internal VideoSource Active { get { return Items.FirstOrDefault(item => item.Id == Selected && item.Enabled); } }
        internal void Validate()
        {
            if (Items == null || Items.Length > Limit || Items.Any(item => item == null))
                throw new InvalidOperationException(I18n.T("فهرست سورس‌های تصویر معتبر نیست."));
            foreach (var item in Items) item.Validate();
            if (Items.Select(item => item.Id).Distinct().Count() != Items.Length || Items.Count(item => item.Kind == "obs") > 1 ||
                Items.Where(item => item.Kind == "device").GroupBy(item => item.Address, StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1) ||
                (Items.Any(item => item.Enabled) ? Active == null : Selected != ""))
                throw new InvalidOperationException(I18n.T("فهرست سورس‌های تصویر معتبر نیست."));
        }
    }

    public sealed class Settings
    {
        public string Server = "https://www.zrmm.ir/live/studio/";
        public string AudioSource = "OBS", Encoder = "Auto", Token = "";
        public int Seconds = 5, AudioDelay, Buffer = 120;
        public bool AudioPriorityEnabled = true;
        public int AudioPauseVideoQueue = 3, AudioResumeVideoQueue = 1, VideoRetentionSeconds = 30;
        public bool AutoStart, Video = true, Radio = true;
        public string Language = "fa";
        public bool Notifications = true;
        public bool RunAtLogin = true;
        public string VideoQuality = "Auto";
        public bool ObsControl = false, ManageReceiver = true;
        public bool AutoLaunchObs = true;
        public string ObsExecutable = "";
        public string ObsHost = "127.0.0.1", ObsPassword = "", ObsPath = "program";
        public int ObsPort = 4455, ReceiverPort = 1935;
        public string IngestUrl = "rtmp://127.0.0.1:1935/program";
        public string UpdateSource = "Auto", GithubRepository = "aa70027/obs-media-relay-studio";
        public string GithubToken = "", UpdateServer = "";
        public bool ManagedByServer, CameraConfigured;
        public long RemoteRevision;
        public int CameraIntervalSeconds = 5;
        public volatile CameraDefinition[] Cameras = new CameraDefinition[0];
        public volatile VideoSourceList VideoSources = new VideoSourceList();
        public static readonly string Folder = Environment.GetEnvironmentVariable("ZRMM_STUDIO_DATA") ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZRMM Studio");

        private static string Protect(string value)
        { return String.IsNullOrEmpty(value) ? "" : Convert.ToBase64String(ProtectedData.Protect(
            Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser)); }
        private static string Unprotect(string value)
        { return String.IsNullOrEmpty(value) ? "" : Encoding.UTF8.GetString(ProtectedData.Unprotect(
            Convert.FromBase64String(value), null, DataProtectionScope.CurrentUser)); }

        public static Settings Load()
        {
            Directory.CreateDirectory(Folder);
            try
            {
                var settings = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(Path.Combine(Folder, "settings.json")));
                settings.Token = Unprotect(settings.Token);
                settings.ObsPassword = Unprotect(settings.ObsPassword);
                settings.GithubToken = Unprotect(settings.GithubToken);
                foreach (var item in settings.VideoSources.Items)
                    if (item.Kind == "network") item.Address = Unprotect(item.Address);
                foreach (var camera in settings.Cameras)
                {
                    camera.Url = Unprotect(camera.Url); camera.OriginalUrl = Unprotect(camera.OriginalUrl);
                    camera.Username = Unprotect(camera.Username); camera.Password = Unprotect(camera.Password);
                    camera.Validate();
                }
                settings.VideoSources.Validate();
                return settings;
            }
            catch (Exception) { return new Settings(); }
        }

        public void Validate()
        {
            if (Cameras == null || Cameras.Length > 16 || Cameras.Any(c => c == null) || Cameras.Select(c => c.Id).Distinct().Count() != Cameras.Length)
                throw new InvalidOperationException(I18n.T("فهرست دوربین‌ها معتبر نیست."));
            foreach (var camera in Cameras) camera.Validate();
            if (AudioPauseVideoQueue < 1 || AudioPauseVideoQueue > 10000 || AudioResumeVideoQueue < 0 ||
                AudioResumeVideoQueue >= AudioPauseVideoQueue || VideoRetentionSeconds < 0 || VideoRetentionSeconds > 3600)
                throw new InvalidOperationException(I18n.T("آستانهٔ شروع مجدد باید کمتر از آستانهٔ توقف باشد؛ زمان نگهداری بین صفر و ۳۶۰۰ ثانیه است."));
            if (Array.IndexOf(new[] {2, 3, 4, 5, 6, 8, 10, 12, 15, 20, 30}, Seconds) < 0 || AudioDelay < -1500 || AudioDelay > 1500 ||
                Array.IndexOf(new[] {"Auto", "libx264", "h264_nvenc", "h264_qsv", "h264_amf"}, Encoder) < 0)
                throw new InvalidOperationException(I18n.T("گزینهٔ تنظیمات معتبر نیست."));
            Uri uri;
            if (!Uri.TryCreate(Server, UriKind.Absolute, out uri) || !SafeWeb(uri))
                throw new InvalidOperationException(I18n.T("آدرس سرور باید HTTPS باشد."));
            if (!String.IsNullOrWhiteSpace(UpdateServer) && (!Uri.TryCreate(UpdateServer, UriKind.Absolute, out uri) || !SafeWeb(uri)))
                throw new InvalidOperationException(I18n.T("آدرس آپدیت باید HTTPS باشد."));
            if (!Regex.IsMatch(GithubRepository ?? "", "^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$") || GithubRepository.Contains(".."))
                throw new InvalidOperationException(I18n.T("مخزن گیت‌هاب باید به شکل owner/repository باشد."));
            if (Array.IndexOf(new[] {"Auto", "Auto1080", "360p", "480p", "720p", "1080p", "Original"}, VideoQuality) < 0 ||
                Array.IndexOf(new[] {"Auto", "GitHub", "Server"}, UpdateSource) < 0 ||
                Array.IndexOf(new[] {"fa", "en", "ar"}, Language) < 0)
                throw new InvalidOperationException(I18n.T("گزینهٔ تنظیمات معتبر نیست."));
        }

        public void ValidateObs()
        {
            if (ObsPort < 1 || ObsPort > 65535 || String.IsNullOrWhiteSpace(ObsHost) || Uri.CheckHostName(ObsHost) == UriHostNameType.Unknown)
                throw new InvalidOperationException(I18n.T("تنظیمات اتصال OBS معتبر نیست."));
        }
        public void ValidateInput()
        {
            Uri uri;
            if (ManageReceiver && (ReceiverPort < 1 || ReceiverPort > 65535 || !Regex.IsMatch(ObsPath ?? "", "^[A-Za-z0-9_-]+$")))
                throw new InvalidOperationException(I18n.T("آدرس ورودی تصویر معتبر نیست."));
            if (!ManageReceiver && (!Uri.TryCreate(IngestUrl, UriKind.Absolute, out uri) ||
                (uri.Scheme != "rtmp" && uri.Scheme != "rtsp" && uri.Scheme != "srt")))
                throw new InvalidOperationException(I18n.T("آدرس ورودی تصویر معتبر نیست."));
        }

        internal static bool SafeWeb(Uri uri)
        { return String.IsNullOrEmpty(uri.UserInfo) && (uri.Scheme == "https" || uri.IsLoopback && uri.Scheme == "http"); }
        public string InputUrl { get { return ManageReceiver ? "rtmp://127.0.0.1:" + ReceiverPort + "/" + ObsPath : IngestUrl; } }
        public string ReleaseRoot { get { return String.IsNullOrWhiteSpace(UpdateServer) ? Server.TrimEnd('/') + "/releases/" : UpdateServer.TrimEnd('/') + "/"; } }
        public Settings Copy() { return (Settings)MemberwiseClone(); }
        public void Restore(Settings previous)
        { foreach (var field in typeof(Settings).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public)) field.SetValue(this, field.GetValue(previous)); }

        private static readonly object FileGate = new object();
        public void Save()
        {
            lock (FileGate) SaveCore(VideoSources);
        }
        internal void SaveSources(VideoSourceList sources)
        {
            lock (FileGate)
            {
                SaveCore(sources);
                VideoSources = sources;
            }
        }
        private void SaveCore(VideoSourceList sources)
        {
            Directory.CreateDirectory(Folder);
            var copy = (Settings)MemberwiseClone();
            copy.VideoSources = new VideoSourceList {Selected = sources.Selected, Items = sources.Items.Select(item => item.Copy()).ToArray()};
            foreach (var item in copy.VideoSources.Items)
                if (item.Kind == "network") item.Address = Protect(item.Address);
            copy.Cameras = Cameras.Select(camera => camera.Copy()).ToArray();
            foreach (var camera in copy.Cameras)
            {
                camera.Url = Protect(camera.Url); camera.OriginalUrl = Protect(camera.OriginalUrl);
                camera.Username = Protect(camera.Username); camera.Password = Protect(camera.Password);
            }
            copy.Token = Protect(Token); copy.ObsPassword = Protect(ObsPassword); copy.GithubToken = Protect(GithubToken);
            var file = Path.Combine(Folder, "settings.json");
            File.WriteAllText(file + ".new", new JavaScriptSerializer().Serialize(copy));
            if (File.Exists(file)) File.Replace(file + ".new", file, null);
            else File.Move(file + ".new", file);
        }
    }
}

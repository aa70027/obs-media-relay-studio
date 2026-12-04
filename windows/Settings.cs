using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Zrmm
{
    public sealed class Settings
    {
        public string Server = "https://www.zrmm.ir/live/studio/";
        public string AudioSource = "OBS", Encoder = "Auto", Token = "";
        public int Seconds = 5, AudioDelay, Buffer = 120;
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
                return settings;
            }
            catch (Exception) { return new Settings(); }
        }

        public void Validate()
        {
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
            lock (FileGate) SaveCore();
        }
        private void SaveCore()
        {
            Directory.CreateDirectory(Folder);
            var copy = (Settings)MemberwiseClone();
            copy.Token = Protect(Token); copy.ObsPassword = Protect(ObsPassword); copy.GithubToken = Protect(GithubToken);
            var file = Path.Combine(Folder, "settings.json");
            File.WriteAllText(file + ".new", new JavaScriptSerializer().Serialize(copy));
            if (File.Exists(file)) File.Replace(file + ".new", file, null);
            else File.Move(file + ".new", file);
        }
    }
}

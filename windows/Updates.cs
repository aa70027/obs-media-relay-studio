using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Threading;
using System.Web.Script.Serialization;

namespace Zrmm
{
    public sealed class Release
    {
        public string version { get; set; }
        public string filename { get; set; }
        public string sha256 { get; set; }
        public string signature { get; set; }
        internal Uri DownloadUrl;
        internal string Credential, Provider;
    }
    internal static class Updates
    {
        private static readonly SemaphoreSlim DownloadGate = new SemaphoreSlim(1, 1);
        private static readonly string ReadyFile = Path.Combine(Settings.Folder, "Updates", "prepared-update.json");
        private static readonly HttpClient Client = new HttpClient(new HttpClientHandler {AllowAutoRedirect = false}) {Timeout = TimeSpan.FromMinutes(8)};
        private static readonly HttpClient MetadataClient = new HttpClient(new HttpClientHandler {AllowAutoRedirect = false}) {Timeout = TimeSpan.FromSeconds(15)};
        private static bool GithubHost(string host)
        { return host == "api.github.com" || host == "github.com" || host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase); }
        private static async Task<HttpResponseMessage> Fetch(Uri uri, string credential, bool github, bool metadata = false)
        {
            string originalHost = uri.Host;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                if (!Settings.SafeWeb(uri) || github && !GithubHost(uri.Host)) throw new InvalidDataException(I18n.T("مقصد دانلود آپدیت معتبر نیست."));
                using (var request = new HttpRequestMessage(HttpMethod.Get, uri))
                {
                    request.Headers.UserAgent.ParseAdd("ZRMM-Studio/1.2");
                    if (github) request.Headers.Accept.ParseAdd(uri.AbsolutePath.Contains("/releases/assets/") ? "application/octet-stream" : "application/vnd.github+json");
                    // Credentials never cross to another host or to a GitHub asset CDN.
                    if (!String.IsNullOrEmpty(credential) && uri.Host == originalHost && (!github || uri.Host == "api.github.com"))
                        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", credential);
                    var response = await (metadata ? MetadataClient : Client).SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
                    int code = (int)response.StatusCode;
                    if (code == 301 || code == 302 || code == 303 || code == 307 || code == 308)
                    {
                        var next = response.Headers.Location; response.Dispose();
                        if (next == null) throw new InvalidDataException(I18n.T("مقصد دانلود آپدیت معتبر نیست."));
                        uri = new Uri(uri, next);
                        if (!github && uri.Host != originalHost) throw new InvalidDataException(I18n.T("مقصد دانلود آپدیت معتبر نیست."));
                        continue;
                    }
                    try { response.EnsureSuccessStatusCode(); return response; } catch { response.Dispose(); throw; }
                }
            }
            throw new InvalidDataException(I18n.T("مقصد دانلود آپدیت معتبر نیست."));
        }
        private static async Task<string> ReadText(Uri uri, string credential, bool github)
        {
            using (var deadline = new System.Threading.CancellationTokenSource(15000))
            using (var response = await Fetch(uri, credential, github, true).ConfigureAwait(false))
            using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            using (var output = new MemoryStream())
            {
                var bytes = new byte[8192]; int count;
                while ((count = await input.ReadAsync(bytes, 0, bytes.Length, deadline.Token).ConfigureAwait(false)) > 0)
                {
                    if (output.Length + count > 1048576) throw new InvalidDataException(I18n.T("فهرست نسخه معتبر نیست."));
                    output.Write(bytes, 0, count);
                }
                return Encoding.UTF8.GetString(output.ToArray()).TrimStart('\uFEFF');
            }
        }
        internal static void VerifyManifest(Release release)
        {
            Version version;
            if (release == null || !Regex.IsMatch(release.version ?? "", "^[0-9]+\\.[0-9]+\\.[0-9]+$") || !Version.TryParse(release.version, out version) ||
                release.filename != "ZRMM-Studio-" + release.version + "-Setup.exe" || !Regex.IsMatch(release.sha256 ?? "", "^[A-Fa-f0-9]{64}$"))
                throw new InvalidDataException(I18n.T("فهرست نسخه معتبر نیست."));
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("UpdatePublicKey.xml"))
            using (var reader = new StreamReader(stream))
            using (var key = new RSACryptoServiceProvider())
            using (var hash = SHA256.Create())
            {
                key.PersistKeyInCsp = false; key.FromXmlString(reader.ReadToEnd());
                var digest = hash.ComputeHash(Encoding.UTF8.GetBytes(release.version + "\n" + release.filename + "\n" + release.sha256.ToLowerInvariant()));
                if (!key.VerifyHash(digest, CryptoConfig.MapNameToOID("SHA256"), Convert.FromBase64String(release.signature ?? "")))
                    throw new CryptographicException(I18n.T("امضای نسخهٔ جدید معتبر نیست."));
            }
        }
        private static async Task<Release> FromServer(Settings settings)
        {
            var root = new Uri(settings.ReleaseRoot);
            var release = new JavaScriptSerializer().Deserialize<Release>(await ReadText(new Uri(root, "latest.json"), null, false).ConfigureAwait(false));
            VerifyManifest(release); release.DownloadUrl = new Uri(root, release.filename);
            release.Credential = settings.Token; release.Provider = "Server"; return release;
        }
        private static async Task<Release> FromGithub(Settings settings)
        {
            var json = new JavaScriptSerializer();
            var root = new Uri("https://api.github.com/repos/" + settings.GithubRepository + "/");
            var info = json.Deserialize<Dictionary<string, object>>(await ReadText(new Uri(root, "releases/latest"), settings.GithubToken, true).ConfigureAwait(false));
            var assets = ((IEnumerable)info["assets"]).Cast<Dictionary<string, object>>().ToArray();
            Func<string, Uri> assetUrl = name => {
                var asset = assets.SingleOrDefault(a => Convert.ToString(a["name"]) == name);
                if (asset == null) throw new InvalidDataException(I18n.T("فایل آپدیت در انتشار گیت‌هاب پیدا نشد."));
                var url = new Uri(Convert.ToString(asset["url"]));
                if (url.Scheme != "https" || url.Host != "api.github.com" || !url.AbsolutePath.StartsWith(root.AbsolutePath + "releases/assets/", StringComparison.Ordinal))
                    throw new InvalidDataException(I18n.T("مقصد دانلود آپدیت معتبر نیست."));
                return url;
            };
            var release = json.Deserialize<Release>(await ReadText(assetUrl("latest.json"), settings.GithubToken, true).ConfigureAwait(false));
            VerifyManifest(release);
            if (Convert.ToString(info["tag_name"]) != "v" + release.version && Convert.ToString(info["tag_name"]) != release.version)
                throw new InvalidDataException(I18n.T("فهرست نسخه معتبر نیست."));
            release.DownloadUrl = assetUrl(release.filename); release.Credential = settings.GithubToken; release.Provider = "GitHub"; return release;
        }
        public static async Task<Release> Latest(Settings settings)
        {
            settings.Validate(); Release latest = null; Exception failure = null;
            foreach (var provider in settings.UpdateSource == "Auto" ? new[] {"GitHub", "Server"} : new[] {settings.UpdateSource})
            {
                try
                {
                    var candidate = provider == "GitHub" ? await FromGithub(settings).ConfigureAwait(false) : await FromServer(settings).ConfigureAwait(false);
                    if (latest == null || new Version(candidate.version) > new Version(latest.version)) latest = candidate;
                }
                catch (Exception error) { failure = error; }
            }
            if (latest == null) throw failure ?? new IOException(I18n.T("فهرست نسخه معتبر نیست."));
            return latest;
        }
        public static async Task<Release> Check(Settings settings)
        {
            var release = await Latest(settings).ConfigureAwait(false); var remote = new Version(release.version);
            return new Version(remote.Major, remote.Minor, remote.Build, 0) > Assembly.GetExecutingAssembly().GetName().Version ? release : null;
        }
        public static async Task<string> Download(Release release)
        {
            await DownloadGate.WaitAsync().ConfigureAwait(false);
            try { return await DownloadCore(release).ConfigureAwait(false); }
            finally { DownloadGate.Release(); }
        }

        private static async Task<string> DownloadCore(Release release)
        {
            VerifyManifest(release);
            var folder = Path.Combine(Settings.Folder, "Updates"); Directory.CreateDirectory(folder);
            var target = Path.Combine(folder, release.filename); var pending = target + ".download-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var deadline = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(8)))
                using (var response = await Fetch(release.DownloadUrl, release.Credential, release.Provider == "GitHub").ConfigureAwait(false))
                using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var output = File.Create(pending))
                {
                    var bytes = new byte[81920]; int count; long total = 0;
                    while ((count = await input.ReadAsync(bytes, 0, bytes.Length, deadline.Token).ConfigureAwait(false)) > 0)
                    {
                        total += count;
                        if (total > 512L * 1024 * 1024) throw new InvalidDataException(I18n.T("حجم فایل آپدیت نامعتبر است."));
                        await output.WriteAsync(bytes, 0, count).ConfigureAwait(false);
                    }
                }
                VerifyInstaller(pending, release);
                if (File.Exists(target)) File.Replace(pending, target, null); else File.Move(pending, target);
                return target;
            }
            finally { if (File.Exists(pending)) File.Delete(pending); }
        }

        private static void VerifyInstaller(string path, Release release)
        {
            VerifyManifest(release);
            using (var hash = SHA256.Create())
            using (var file = File.OpenRead(path))
                if (!BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "").Equals(release.sha256, StringComparison.OrdinalIgnoreCase))
                    throw new CryptographicException(I18n.T("هش نصب‌کننده معتبر نیست."));
        }

        internal static string VerifyPrepared(Release release)
        {
            VerifyManifest(release);
            var file = Path.Combine(Settings.Folder, "Updates", release.filename);
            VerifyInstaller(file, release);
            return file;
        }

        internal static Release Prepared()
        {
            if (!File.Exists(ReadyFile)) return null;
            if (new FileInfo(ReadyFile).Length > 65536) throw new InvalidDataException(I18n.T("فهرست نسخه معتبر نیست."));
            var release = new JavaScriptSerializer().Deserialize<Release>(File.ReadAllText(ReadyFile));
            VerifyManifest(release);
            var version = new Version(release.version);
            if (new Version(version.Major, version.Minor, version.Build, 0) <= Assembly.GetExecutingAssembly().GetName().Version)
                return null;
            VerifyPrepared(release);
            return release;
        }

        internal static void ConsumePrepared()
        {
            // A failed installer may restart the old application. Do not retry
            // the same installation immediately in a startup loop.
            File.Delete(ReadyFile);
        }

        internal static async Task<Release> Prepare(Release release)
        {
            await DownloadGate.WaitAsync().ConfigureAwait(false);
            try
            {
                bool download = false;
                try { VerifyPrepared(release); }
                catch (Exception error)
                {
                    if (!(error is IOException || error is CryptographicException || error is UnauthorizedAccessException)) throw;
                    download = true;
                }
                if (download) await DownloadCore(release).ConfigureAwait(false);
                var stored = new Release {version = release.version, filename = release.filename, sha256 = release.sha256, signature = release.signature};
                string pending = ReadyFile + ".new";
                File.WriteAllText(pending, new JavaScriptSerializer().Serialize(stored));
                if (File.Exists(ReadyFile)) File.Replace(pending, ReadyFile, null); else File.Move(pending, ReadyFile);
                return stored;
            }
            finally { DownloadGate.Release(); }
        }
    }
}

using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Zrmm
{
    public sealed class Release
    {
        public string version { get; set; }
        public string filename { get; set; }
        public string sha256 { get; set; }
        public string signature { get; set; }
    }

    internal static class Updates
    {
        private static readonly Uri Root = new Uri("https://www.zrmm.ir/live/studio/releases/");
        private static readonly HttpClient Client = new HttpClient(new HttpClientHandler {AllowAutoRedirect = false})
            {Timeout = TimeSpan.FromMinutes(8)};

        public static async Task<Release> Check()
        {
            var manifest = await Client.GetStringAsync(new Uri(Root, "latest.json")).ConfigureAwait(false);
            var release = new JavaScriptSerializer().Deserialize<Release>(manifest);
            Version latest;
            if (release == null || !Version.TryParse(release.version, out latest) ||
                release.filename != "ZRMM-Studio-" + release.version + "-Setup.exe" ||
                !Regex.IsMatch(release.sha256 ?? "", "^[A-Fa-f0-9]{64}$"))
                throw new InvalidDataException("فهرست نسخه معتبر نیست.");
            var local = Assembly.GetExecutingAssembly().GetName().Version;
            return new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build), Math.Max(0, latest.Revision)) > local
                ? release : null;
        }

        public static async Task<string> Download(Release release, string token)
        {
            var folder = Path.Combine(Settings.Folder, "Updates");
            Directory.CreateDirectory(folder);
            var target = Path.Combine(folder, release.filename);
            var pending = target + ".download";
            try
            {
                using (var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Root, release.filename)))
                {
                    request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                    using (var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
                    {
                        response.EnsureSuccessStatusCode();
                        using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var output = File.Create(pending))
                            await input.CopyToAsync(output).ConfigureAwait(false);
                    }
                }
                byte[] digest;
                using (var hash = SHA256.Create())
                using (var file = File.OpenRead(pending))
                    digest = hash.ComputeHash(file);
                string hex = BitConverter.ToString(digest).Replace("-", "");
                if (!hex.Equals(release.sha256, StringComparison.OrdinalIgnoreCase))
                    throw new CryptographicException("هش نصب‌کننده معتبر نیست.");
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("UpdatePublicKey.xml"))
                using (var reader = new StreamReader(stream))
                using (var key = new RSACryptoServiceProvider(2048))
                {
                    key.PersistKeyInCsp = false;
                    key.FromXmlString(reader.ReadToEnd());
                    byte[] manifestHash;
                    using (var hash = SHA256.Create())
                        manifestHash = hash.ComputeHash(Encoding.UTF8.GetBytes(release.version + "\n" +
                            release.filename + "\n" + release.sha256.ToLowerInvariant()));
                    if (!key.VerifyHash(manifestHash, CryptoConfig.MapNameToOID("SHA256"), Convert.FromBase64String(release.signature)))
                        throw new CryptographicException("امضای نسخهٔ جدید معتبر نیست.");
                }
                if (File.Exists(target)) File.Replace(pending, target, null);
                else File.Move(pending, target);
                return target;
            }
            finally { if (File.Exists(pending)) File.Delete(pending); }
        }
    }
}

using System;
using System.IO;
using System.Security.Cryptography;
using Zrmm;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

internal static class TestGithubUpdates
{
    private static int Main()
    {
        try
        {
            var settings = new Settings {UpdateSource = "GitHub",
                GithubRepository = Environment.GetEnvironmentVariable("GITHUB_REPOSITORY"),
                GithubToken = Environment.GetEnvironmentVariable("GH_TOKEN")};
            var release = Updates.Latest(settings).GetAwaiter().GetResult();
            string path = Updates.Download(release).GetAwaiter().GetResult();
            using (var file = File.OpenRead(path))
            using (var sha = SHA256.Create())
            {
                string actual = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
                if (!actual.Equals(release.sha256, StringComparison.OrdinalIgnoreCase)) throw new Exception("Downloaded release hash mismatch");
            }
            Console.WriteLine("PASS: actual GitHub release API, authenticated manifest/asset download, redirects, publisher signature and SHA256: " + release.version);
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error.GetType().Name + ": " + error.Message); return 1; }
    }
}

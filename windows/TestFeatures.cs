using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using Zrmm;

internal static class TestFeatures
{
    private static void Check(bool value, string label) { if (!value) throw new Exception(label); Console.WriteLine("PASS: " + label); }
    private static int Main(string[] args)
    {
        try
        {
            var settings = new Settings {Token = "secret-upload", ObsPassword = "fixture-password", GithubToken = "private-github-token",
                ObsPort = Int32.Parse(args[0]), Language = "ar", VideoQuality = "1080p", Notifications = false};
            settings.Save();
            string saved = File.ReadAllText(Path.Combine(Settings.Folder, "settings.json"));
            Check(!saved.Contains(settings.Token) && !saved.Contains(settings.ObsPassword) && !saved.Contains(settings.GithubToken), "all saved credentials protected by DPAPI");
            var loaded = Settings.Load();
            Check(loaded.Token == settings.Token && loaded.ObsPassword == settings.ObsPassword && loaded.GithubToken == settings.GithubToken &&
                loaded.Language == "ar" && !loaded.Notifications && loaded.VideoQuality == "1080p", "settings and language round trip");
            foreach (var language in new[] {"fa", "en", "ar"})
            {
                I18n.Current = language;
                Check(I18n.T("تنظیمات") == (language == "en" ? "Settings" : language == "ar" ? "الإعدادات" : "تنظیمات"), "translation: " + language);
            }
            I18n.Current = "en";
            string lockedSource = Path.Combine(Settings.Folder, "locked-segment.ts"), queuedTarget = Path.Combine(Settings.Folder, "queued-segment.ts");
            byte[] completeSegment = System.Text.Encoding.UTF8.GetBytes("completed segment must survive the Windows sharing lock");
            File.WriteAllBytes(lockedSource, completeSegment);
            using (var locked = File.Open(lockedSource, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var releaseLock = System.Threading.Tasks.Task.Run(() => { System.Threading.Thread.Sleep(900); locked.Dispose(); });
                Engine.MoveClosedSegment(lockedSource, queuedTarget);
                releaseLock.GetAwaiter().GetResult();
            }
            Check(!File.Exists(lockedSource) && File.ReadAllBytes(queuedTarget).SequenceEqual(completeSegment), "completed segment survives a real Windows sharing lock without loss or modification");
            using (var obs = new ObsControl())
            {
                obs.Refresh(settings).GetAwaiter().GetResult();
                Check(obs.Connected && !obs.Streaming, "authenticated OBS v5 status");
                for (int i = 0; i < 5; i++)
                { System.Threading.Thread.Sleep(1100); obs.Refresh(settings).GetAwaiter().GetResult(); }
                Check(obs.Connected, "repeated status polls reuse a live OBS connection");
                obs.SetStreaming(settings, true).GetAwaiter().GetResult();
                obs.SetStreaming(settings, true).GetAwaiter().GetResult();
                Check(obs.Streaming, "OBS start and repeated start preserve active output");
                obs.SetStreaming(settings, false).GetAwaiter().GetResult();
                obs.SetStreaming(settings, false).GetAwaiter().GetResult();
                Check(!obs.Streaming, "OBS stop and repeated stop preserve stopped output");
                settings.ObsPassword = "wrong";
                bool rejected = false;
                try { obs.Refresh(settings).GetAwaiter().GetResult(); } catch (IOException error) { rejected = error.Message.Contains("4009"); }
                Check(rejected && !obs.Connected, "OBS authentication errors are observable");
            }
            settings.ObsPassword = "fixture-password";
            var engine = new Engine(settings);
            try
            {
                engine.Log("Credentials: " + settings.Token + " " + settings.ObsPassword + " " + settings.GithubToken);
                string entry = engine.Logs.Snapshot()[0].message;
                Check(!entry.Contains(settings.Token) && !entry.Contains(settings.ObsPassword) && !entry.Contains(settings.GithubToken), "upload, OBS and GitHub credentials redacted from logs");
                var capture = typeof(Engine).GetMethod("CaptureArguments", BindingFlags.Instance | BindingFlags.NonPublic);
                string encoded = (string)capture.Invoke(engine, new object[] {engine.Video, "test.ts", 3});
                Check(encoded.Contains("scale=-2:1080") && encoded.Contains("-b:v 5000k"), "1080p encoder profile");
                settings.VideoQuality = "Original";
                string original = (string)capture.Invoke(engine, new object[] {engine.Video, "test.ts", 3});
                Check(original.Contains("-c:v copy") && !original.Contains("-b:v") && !original.Contains("-vf") && !original.Contains("-maxrate"), "unchanged mode preserves compressed video without bitrate/resolution filters");
                settings.ManageReceiver = true; settings.ReceiverPort = 29435; settings.ObsPath = "custom";
                Check(settings.InputUrl == "rtmp://127.0.0.1:29435/custom", "configurable local ingest");
                settings.Validate();
            }
            finally { engine.Shutdown(); }
            var release = new JavaScriptSerializer().Deserialize<Release>(File.ReadAllText(args[1]));
            Updates.VerifyManifest(release);
            Check(true, "publisher signature validates");
            release.sha256 = new string('0', 64);
            bool tamperRejected = false;
            try { Updates.VerifyManifest(release); } catch (CryptographicException) { tamperRejected = true; }
            Check(tamperRejected, "tampered update manifest rejected before download");
            if (args.Length > 2)
            {
                settings.UpdateSource = "Server"; settings.Server = args[2] + "good/";
                var online = Updates.Latest(settings).GetAwaiter().GetResult();
                Check(online.version == release.version && Updates.Check(settings).GetAwaiter().GetResult() == null, "online release and installed-version comparison");
                string installer = Updates.Download(online).GetAwaiter().GetResult();
                long length = new FileInfo(installer).Length;
                Check(length > 1000000, "real signed installer downloaded and verified");
                settings.Server = args[2] + "bad/";
                var corrupted = Updates.Latest(settings).GetAwaiter().GetResult();
                bool rejected = false;
                try { Updates.Download(corrupted).GetAwaiter().GetResult(); } catch (CryptographicException) { rejected = true; }
                Check(rejected && !File.Exists(installer + ".download") && new FileInfo(installer).Length == length,
                    "corrupt download rejected and cleaned without replacing verified installer");
            }
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}

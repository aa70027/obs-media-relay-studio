using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Zrmm;

internal static class TestUploadPolicy
{
    private static void Check(bool success, string label)
    { if (!success) throw new Exception(label); Console.WriteLine("PASS: " + label); }
    private static int Main(string[] args)
    {
        try
        {
            var settings = new JavaScriptSerializer().Deserialize<Settings>("{\"Server\":\"https://www.zrmm.ir/live/studio/\"}");
            Check(settings.AudioPriorityEnabled && settings.AudioPauseVideoQueue == 3 && settings.AudioResumeVideoQueue == 1 &&
                settings.VideoRetentionSeconds == 30, "older settings retain the existing 3/1/30 enabled policy");
            settings.AudioPauseVideoQueue = 8; settings.AudioResumeVideoQueue = 2; settings.VideoRetentionSeconds = 90;
            settings.Save(); var loaded = Settings.Load();
            Check(loaded.AudioPauseVideoQueue == 8 && loaded.AudioResumeVideoQueue == 2 && loaded.VideoRetentionSeconds == 90,
                "custom thresholds and retention survive restart");
            var engine = new Engine(settings);
            var priority = typeof(Engine).GetMethod("SetAudioPriority", BindingFlags.NonPublic | BindingFlags.Instance);
            var upload = typeof(Engine).GetField("videoUpload", BindingFlags.NonPublic | BindingFlags.Instance);
            try
            {
                Check(!engine.ShouldPauseVideo(7) && engine.ShouldPauseVideo(8), "video pauses only at the configured high threshold");
                using (var pending = new CancellationTokenSource())
                {
                    upload.SetValue(engine, pending); priority.Invoke(engine, new object[] {true});
                    Check(pending.IsCancellationRequested, "enabled priority cancels a currently uploading video segment");
                }
                upload.SetValue(engine, null);
                Check(engine.ShouldPauseVideo(3) && !engine.ShouldPauseVideo(2), "hysteresis holds until the configured low threshold");
                priority.Invoke(engine, new object[] {false});
                Check(!engine.ShouldPauseVideo(7), "queue between thresholds does not pause resumed video");
                settings.AudioPriorityEnabled = false;
                using (var pending = new CancellationTokenSource())
                {
                    upload.SetValue(engine, pending); priority.Invoke(engine, new object[] {true});
                    Check(!pending.IsCancellationRequested && !engine.ShouldPauseVideo(10000), "disabled priority never pauses or cancels video for the audio queue");
                }
                upload.SetValue(engine, null);
                settings.Save(); Check(!Settings.Load().AudioPriorityEnabled, "disabled priority survives restart");
                settings.Validate();
                foreach (int value in new[] {-1, 3601})
                {
                    settings.VideoRetentionSeconds = value; bool rejected = false;
                    try { settings.Validate(); } catch (InvalidOperationException) { rejected = true; }
                    Check(rejected, "invalid retention rejected: " + value);
                }
                settings.VideoRetentionSeconds = 0; settings.AudioResumeVideoQueue = settings.AudioPauseVideoQueue;
                bool invalidThreshold = false;
                try { settings.Validate(); } catch (InvalidOperationException) { invalidThreshold = true; }
                Check(invalidThreshold, "overlapping pause/resume thresholds rejected");
                if (args.Length != 0)
                {
                    settings.AudioResumeVideoQueue = 2; settings.VideoRetentionSeconds = 90;
                    settings.Server = args[0]; settings.Token = "policy-fixture"; settings.AudioPriorityEnabled = false;
                    var method = typeof(Engine).GetMethod("Upload", BindingFlags.NonPublic | BindingFlags.Instance);
                    var archive = typeof(Engine).GetField("archiveUpload", BindingFlags.NonPublic | BindingFlags.Instance);
                    string filename = Path.Combine(Settings.Folder, (Engine.Now() - 165) + "-5-5-fixture.ts");
                    using (var competing = new CancellationTokenSource())
                    {
                        archive.SetValue(engine, competing); File.WriteAllBytes(filename, new byte[376]);
                        ((Task)method.Invoke(engine, new object[] {engine.Video, new FileInfo(filename), CancellationToken.None})).GetAwaiter().GetResult();
                        Check(!File.Exists(filename) && engine.Video.LastAck.HasValue,
                            "disabled priority allows real video upload during archived audio and honors the custom retention deadline");
                    }
                    archive.SetValue(engine, null);
                    foreach (bool enabled in new[] {false, true})
                    using (var competing = new CancellationTokenSource())
                    {
                        settings.AudioPriorityEnabled = enabled;
                        upload.SetValue(engine, competing); File.WriteAllBytes(filename, new byte[376]);
                        ((Task)method.Invoke(engine, new object[] {engine.AudioArchive, new FileInfo(filename), CancellationToken.None})).GetAwaiter().GetResult();
                        Check(competing.IsCancellationRequested == enabled && !File.Exists(filename),
                            "real archived-audio upload cancels concurrent video only when priority is enabled: " + enabled);
                    }
                    upload.SetValue(engine, null);
                }
            }
            finally { upload.SetValue(engine, null); engine.Shutdown(); }
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}

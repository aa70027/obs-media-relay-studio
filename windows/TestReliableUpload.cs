using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Zrmm;

internal static class TestReliableUpload
{
    static int Main(string[] args)
    {
        string mode = args[0];
        var settings = new Settings {Server = args[1], Token = "reliable-upload-test", AutoLaunchObs = false};
        var engine = new Engine(settings);
        try
        {
            if (mode == "long-audio" || mode == "recover")
            {
                string stage = Path.Combine(Settings.Folder, "capture-test"); Directory.CreateDirectory(stage);
                string file = Path.Combine(stage, "20261210_184550.ts"); File.Copy(args[2], file);
                if (mode == "recover")
                    typeof(Engine).GetMethod("RecoverAudio", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(engine, new object[] {stage});
                else
                {
                    double start = Engine.Now() - 30;
                    string csv = Path.GetFileName(file) + "," + start + "," + (start + 22.656).ToString("F6", System.Globalization.CultureInfo.InvariantCulture);
                    typeof(Engine).GetMethod("QueueSegment", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(engine, new object[] {engine.Audio, stage, csv});
                }
                var queued = Directory.GetFiles(engine.Audio.Queue, "*.ts");
                if (queued.Length < 4 || File.Exists(file)) throw new Exception("Long/interrupted audio was not preserved as queued media");
                Console.WriteLine("PASS: " + mode + "; queued=" + queued.Length);
                File.WriteAllLines(args[3], queued);
                return 0;
            }
            bool archive = mode == "archive";
            var track = archive ? engine.AudioArchive : engine.Audio;
            double stamp = Engine.Now() - (archive ? 10000 : 1);
            string path = Path.Combine(track.Queue, stamp.ToString("F6", System.Globalization.CultureInfo.InvariantCulture) + "-5.000000-5.ts");
            File.Copy(args[2], path);
            if (mode == "expired-queue")
            {
                string old = Path.Combine(engine.Audio.Queue, (Engine.Now() - 10000) + "-5.000000-5.ts");
                File.Move(path, old);
                using (var stop = new CancellationTokenSource())
                {
                    var uploadLoop = typeof(Engine).GetMethod("UploadLoop", BindingFlags.NonPublic | BindingFlags.Instance);
                    var archiveLoop = typeof(Engine).GetMethod("ArchiveLoop", BindingFlags.NonPublic | BindingFlags.Instance);
                    var live = (Task)uploadLoop.Invoke(engine, new object[] {engine.Audio, stop.Token});
                    var deferred = (Task)archiveLoop.Invoke(engine, new object[] {stop.Token});
                    var deadline = DateTime.UtcNow.AddSeconds(15);
                    while (!engine.AudioArchive.LastAck.HasValue && DateTime.UtcNow < deadline) Thread.Sleep(100);
                    stop.Cancel();
                    try { Task.WhenAll(live, deferred).GetAwaiter().GetResult(); } catch (OperationCanceledException) { }
                    if (!engine.AudioArchive.LastAck.HasValue || File.Exists(old) || Directory.GetFiles(engine.AudioArchive.Queue, "*.ts").Length != 0)
                        throw new Exception("Expired audio was lost or did not reach deferred server storage");
                }
                Console.WriteLine("PASS: expired live audio moved to deferred queue and uploaded instead of being deleted");
                return 0;
            }
            var method = typeof(Engine).GetMethod("Upload", BindingFlags.NonPublic | BindingFlags.Instance);
            bool failed = false;
            try { ((Task)method.Invoke(engine, new object[] {track, new FileInfo(path), CancellationToken.None})).GetAwaiter().GetResult(); }
            catch (IOException) { failed = true; }
            bool expectedFailure = mode == "http-error" || mode == "bad-ack" || mode == "disconnect";
            if (failed != expectedFailure || File.Exists(path) != expectedFailure) throw new Exception("ACK/file-retention failure: " + mode);
            if (expectedFailure)
            {
                if (!engine.Logs.Errors().Any(entry => ((entry.details ?? "") + entry.message).Contains("bytes_sent=") && ((entry.details ?? "") + entry.message).Contains("reason=")))
                    throw new Exception("Upload cause and progress context missing from errors");
                settings.Server = args[4];
                ((Task)method.Invoke(engine, new object[] {track, new FileInfo(path), CancellationToken.None})).GetAwaiter().GetResult();
                if (File.Exists(path)) throw new Exception("Retried audio did not drain after recovery");
            }
            Console.WriteLine("PASS: " + mode + "; retained until positive ACK; detailed failure record and recovery");
            return 0;
        }
        finally { engine.Shutdown(); }
    }
}

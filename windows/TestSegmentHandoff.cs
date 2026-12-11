using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Zrmm;

internal static class TestSegmentHandoff
{
    static int Main(string[] args)
    {
        string root = Settings.Folder; Directory.CreateDirectory(root);
        byte[] packet = new byte[376]; packet[0] = packet[188] = 0x47;
        string delayed = Path.Combine(root, "delayed.ts");
        var writer = Task.Run(() => {
            using (var file = new FileStream(delayed, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
            { Thread.Sleep(350); file.Write(packet, 0, packet.Length); file.Flush(); Thread.Sleep(350); }
        });
        Engine.WaitForSegment(delayed, "audio", 3000); writer.GetAwaiter().GetResult();
        Console.WriteLine("PASS: delayed creation/empty file and active writer are retried until the complete file is closed");
        var engine = new Engine(new Settings {AutoLaunchObs = false});
        try
        {
            string empty = Path.Combine(root, "empty.ts"); File.WriteAllBytes(empty, new byte[0]);
            try { Engine.WaitForSegment(empty, "audio", 50); throw new Exception("Empty file accepted"); }
            catch (IOException error)
            {
                engine.LogException(error, "test.file_ready", "audio", "secret=" + "test-secret");
                var entry = engine.Logs.Errors().First();
                if (entry.code != "segment_empty" || !entry.details.Contains("bytes: 0") ||
                    !entry.details.Contains("System.IO.InvalidDataException") || !entry.details.Contains(empty) || !File.Exists(empty))
                    throw new Exception("Empty-file cause/context/inner exception or preservation missing");
            }
            string source = Path.Combine(root, "source.ts");
            Run("-v error -y -f lavfi -i sine=sample_rate=48000:frequency=770 -t 4 -c:a aac -ac 2 -b:a 128k -f mpegts " + Engine.Quote(source));
            string oldFolder = Path.Combine(root, "old"); Directory.CreateDirectory(oldFolder);
            string legacy = Run("-v error -y -i " + Engine.Quote(source) + " -c copy -f segment -segment_time 0.25 -reset_timestamps 1 -segment_list pipe:1 -segment_list_type csv -strftime 1 " + Engine.Quote(Path.Combine(oldFolder, "%Y%m%d_%H%M%S.ts")));
            var oldNames = legacy.Split(new[] {'\n','\r'}, StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split(',')[0]).ToArray();
            if (oldNames.Distinct().Count() >= oldNames.Length) throw new Exception("Old same-second filename collision was not reproduced");
            Console.WriteLine("PASS: reproduced old strftime collision; completed=" + oldNames.Length + "; distinct=" + oldNames.Distinct().Count());
            string stage = Path.Combine(root, "counter"); Directory.CreateDirectory(stage);
            string csv = Run("-v error -y -i " + Engine.Quote(source) + " -c copy -f segment -segment_time 0.25 -reset_timestamps 1 -segment_list pipe:1 -segment_list_type csv " + Engine.Quote(Path.Combine(stage, "segment-%09d.ts")));
            var rows = csv.Split(new[] {'\r','\n'}, StringSplitOptions.RemoveEmptyEntries);
            var queue = typeof(Engine).GetMethod("QueueSegment", BindingFlags.NonPublic | BindingFlags.Instance);
            foreach (string row in rows) queue.Invoke(engine, new object[] {engine.Audio, stage, row});
            string[] files = Directory.GetFiles(engine.Audio.Queue, "*.ts");
            if (files.Length != rows.Length || Directory.GetFiles(stage, "*.ts").Length != 0)
                throw new Exception("A closed numeric segment was not queued exactly once");
            if (Packets(source) != files.Sum(file => Packets(file))) throw new Exception("AAC packets were lost during a same-second burst");
            File.WriteAllLines(args[0], files);
            Console.WriteLine("PASS: unique numeric filenames preserve every completed segment and every AAC packet during a faster-than-realtime burst");
            string retry = Path.Combine(stage, "segment-999999999.ts"); File.WriteAllBytes(retry, new byte[0]);
            double start = Engine.Now();
            string retryCsv = Path.GetFileName(retry) + "," + start + "," + (start + 5);
            try { queue.Invoke(engine, new object[] {engine.Audio, stage, retryCsv}); }
            catch (TargetInvocationException error) { if (!(error.InnerException is IOException)) throw; }
            if (!File.Exists(retry + ".closed.json")) throw new Exception("Closed-file retry metadata was lost");
            File.WriteAllBytes(retry, packet);
            typeof(Engine).GetMethod("RetryClosedAudio", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(engine, new object[] {stage});
            if (File.Exists(retry) || File.Exists(retry + ".closed.json")) throw new Exception("A temporarily empty completed file was not retried during capture");
            Console.WriteLine("PASS: temporarily incomplete audio is preserved and retried without restarting capture");
            return 0;
        }
        finally { engine.Shutdown(); }
    }
    static string Run(string arguments)
    {
        using (var process = Process.Start(new ProcessStartInfo(Engine.Ffmpeg, arguments) {UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true}))
        {
            var output = process.StandardOutput.ReadToEndAsync(); var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(20000)) { process.Kill(); throw new Exception("Fixture timeout"); }
            if (process.ExitCode != 0) throw new Exception(error.Result);
            return output.Result;
        }
    }
    static int Packets(string file)
    {
        string probe = Path.Combine(Path.GetDirectoryName(Engine.Ffmpeg), "ffprobe.exe");
        using (var process = Process.Start(new ProcessStartInfo(probe, "-v error -count_packets -select_streams a:0 -show_entries stream=nb_read_packets -of default=noprint_wrappers=1:nokey=1 " + Engine.Quote(file)) {UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true}))
        { string output = process.StandardOutput.ReadToEnd(); process.WaitForExit(); return Int32.Parse(output.Split(new[] {'\r','\n'}, StringSplitOptions.RemoveEmptyEntries)[0]); }
    }
}

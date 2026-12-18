using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using Zrmm;

internal static class TestMediaClock
{
    static int Main(string[] args)
    {
        const double period = 8589934592.0 / 90000;
        foreach (double value in new[] {1797000000.123456, 1797000000.999999, period * 19000 - .0003, period * 19000 + .0003})
            if (Math.Abs(Engine.UnwrapTimestamp(value % period, value + 5) - value) > .000001)
                throw new Exception("33-bit packet timestamp rollover lost precision");
        double start, duration;
        using (var packetData = new StringReader("pts=8589932672|duration=1920|side_data_type=MPEGTS Stream ID\n" +
            "pts=0|duration=1920\npts=270000|duration=1920\npts=271920|duration=N/A\n"))
            Engine.ReadAudioPacketInterval(packetData, out start, out duration);
        if (Math.Abs(start - 8589932672 / 90000.0) > .000001 || Math.Abs(duration - 275760 / 90000.0) > .000001)
            throw new Exception("The AAC packet interval lost a real gap, rollover, or the final packet duration");
        if (args.Length == 2)
        {
            var probe = typeof(Engine).GetMethod("ProbeInterval", BindingFlags.NonPublic | BindingFlags.Static);
            object[] first = {args[0], "a:0", 0.0, 0.0}, next = {args[1], "a:0", 0.0, 0.0};
            probe.Invoke(null, first); probe.Invoke(null, next);
            double firstSpan = (double)first[3];
            double nextStart = Engine.UnwrapTimestamp((double)next[2], (double)first[2]);
            if (Math.Abs(firstSpan - 4.992) > .000001 || Math.Abs(nextStart - ((double)first[2] + firstSpan)) > .000012)
                throw new Exception("Production fixture still has an incorrect gap: " + firstSpan);
            Console.WriteLine("PASS: original 18:25 AAC files join at the exact packet boundary, without the false 128 ms gap");
        }
        var engine = new Engine(new Settings {AutoLaunchObs = false});
        try
        {
            var queue = typeof(Engine).GetMethod("QueueSegment", BindingFlags.NonPublic | BindingFlags.Instance);
            double timestamp = Engine.Now() - 10 + .123456;
            foreach (bool recovery in new[] {false, true})
            {
                string stage = Path.Combine(Settings.Folder, recovery ? "partial" : "closed"); Directory.CreateDirectory(stage);
                string path = Path.Combine(stage, "segment-000000000.ts");
                File.WriteAllText(Path.Combine(stage, "capture-clock.json"), new JavaScriptSerializer().Serialize(new {timing=3, clock_offset=.75, started=timestamp}));
                string arguments = "-v error -y -f lavfi -i sine=sample_rate=48000:frequency=880 -t 2 -c:a aac -ac 2 -b:a 128k " +
                    "-muxdelay 0 -mpegts_copyts 1 -output_ts_offset " + timestamp.ToString("F6", CultureInfo.InvariantCulture) + " -f mpegts " + Engine.Quote(path);
                using (var process = Process.Start(new ProcessStartInfo(Engine.Ffmpeg, arguments) {UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true}))
                { string error=process.StandardError.ReadToEnd();process.WaitForExit();if(process.ExitCode!=0)throw new Exception(error); }
                // Simulate a later settings refresh and a completely different server offset.
                typeof(Engine).GetField("clockOffset",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(engine,50.0);
                if (recovery)
                    typeof(Engine).GetMethod("RecoverAudio",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(engine,new object[] {stage});
                else
                    queue.Invoke(engine,new object[] {engine.Audio,stage,"segment-000000000.ts,0,"+(timestamp+2).ToString("F6",CultureInfo.InvariantCulture)});
                string[] files=Directory.GetFiles(engine.Audio.Queue,"*.ts");
                if(files.Length!=(recovery?2:1))throw new Exception("Closed/partial capture was not preserved uniquely");
                foreach(string file in files)
                {
                    string[] parts=Path.GetFileNameWithoutExtension(file).Split('-');
                    double queuedStart=Double.Parse(parts[0],CultureInfo.InvariantCulture);
                    if(Math.Abs(queuedStart-(timestamp-.021333+.75))>.001)throw new Exception("Captured timestamp moved: "+queuedStart+" / "+timestamp);
                    if(parts.Length!=5||parts[3].Length!=32||parts[4]!=Engine.Epoch.AddSeconds(queuedStart).ToString("yyyyMMdd'T'HHmmssfff'Z'",CultureInfo.InvariantCulture))
                        throw new Exception("Unique ID and millisecond UTC filename missing");
                }
            }
            string longAudio = Path.Combine(Settings.Folder, "long.ts");
            string longArguments = "-v error -y -f lavfi -i sine=sample_rate=48000:frequency=880 -t 25 -c:a aac " +
                "-muxdelay 0 -mpegts_copyts 1 -output_ts_offset " + timestamp.ToString("F6", CultureInfo.InvariantCulture) +
                " -f mpegts " + Engine.Quote(longAudio);
            using (var process = Process.Start(new ProcessStartInfo(Engine.Ffmpeg, longArguments) {UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true}))
            { string error=process.StandardError.ReadToEnd();process.WaitForExit();if(process.ExitCode!=0)throw new Exception(error); }
            var measure = typeof(Engine).GetMethod("ProbeInterval", BindingFlags.NonPublic | BindingFlags.Static);
            object[] original = {longAudio, "a:0", 0.0, 0.0};
            measure.Invoke(null, original);
            double archiveStamp = timestamp + 100;
            typeof(Engine).GetMethod("SplitAudio", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(engine, new object[] {longAudio, archiveStamp, original[3]});
            var split = Directory.GetFiles(engine.Audio.Queue, "*.ts").OrderBy(name => name, StringComparer.Ordinal)
                .Select(name => Path.GetFileNameWithoutExtension(name).Split('-').Take(2).Select(value => Double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray())
                .Where(values => values[0] >= archiveStamp - .001).ToArray();
            if (split.Length < 4 || Math.Abs(split[0][0] - archiveStamp) > .000012 ||
                Math.Abs(split.Sum(values => values[1]) - (double)original[3]) > .000009)
                throw new Exception("Long-audio recovery changed the total packet time: parts=" + split.Length + "; start=" +
                    (split.Length > 0 ? (split[0][0] - archiveStamp).ToString("F9", CultureInfo.InvariantCulture) : "missing") +
                    "; sum=" + split.Sum(values => values[1]) + "; original=" + original[3]);
            for (int i = 1; i < split.Length; i++)
                if (Math.Abs(split[i][0] - (split[i - 1][0] + split[i - 1][1])) > .000015)
                    throw new Exception("Long-audio recovery inserted a spurious gap");
            Console.WriteLine("PASS: long audio split preserves all AAC timing and has no false boundary gaps");
            Console.WriteLine("PASS: original packet UTC, sub-millisecond precision across MPEG-TS rollover, frozen server-clock mapping, closed/partial restart recovery, unique ID and UTC millisecond filenames");
            return 0;
        }
        finally {engine.Shutdown();}
    }
}

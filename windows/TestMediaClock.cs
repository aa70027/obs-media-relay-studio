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
    static int Main()
    {
        const double period = 8589934592.0 / 90000;
        foreach (double value in new[] {1797000000.123456, 1797000000.999999, period * 19000 - .0003, period * 19000 + .0003})
            if (Math.Abs(Engine.UnwrapTimestamp(value % period, value + 5) - value) > .000001)
                throw new Exception("33-bit packet timestamp rollover lost precision");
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
                    double start=Double.Parse(parts[0],CultureInfo.InvariantCulture);
                    if(Math.Abs(start-(timestamp-.021333+.75))>.001)throw new Exception("Captured timestamp moved: "+start+" / "+timestamp);
                    if(parts.Length!=5||parts[3].Length!=32||parts[4]!=Engine.Epoch.AddSeconds(start).ToString("yyyyMMdd'T'HHmmssfff'Z'",CultureInfo.InvariantCulture))
                        throw new Exception("Unique ID and millisecond UTC filename missing");
                }
            }
            Console.WriteLine("PASS: original packet UTC, sub-millisecond precision across MPEG-TS rollover, frozen server-clock mapping, closed/partial restart recovery, unique ID and UTC millisecond filenames");
            return 0;
        }
        finally {engine.Shutdown();}
    }
}

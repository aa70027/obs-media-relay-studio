using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Zrmm;

internal static class TestTiming
{
    static int Main()
    {
        foreach (double value in new[] {0.01, 0.25, 4, 5, 6, 15, 20})
            if (!Engine.ValidDuration(value, 5)) throw new Exception("Rejected valid short/long segment: " + value);
        foreach (double value in new[] {0, -1, 20.001, Double.NaN, Double.PositiveInfinity})
            if (Engine.ValidDuration(value, 5)) throw new Exception("Accepted invalid/over-limit segment: " + value);
        if (!Engine.ValidDuration(120, 30) || Engine.ValidDuration(120.01, 30)) throw new Exception("Limit did not scale with target");
        var engine = new Engine(new Settings {AutoLaunchObs = false});
        try
        {
            string stage = Path.Combine(Settings.Folder, "timing-test"); Directory.CreateDirectory(stage);
            const string name = "20261205_010203.ts";
            byte[] transport = new byte[376]; transport[0] = transport[188] = 0x47;
            File.WriteAllBytes(Path.Combine(stage, name), transport);
            double start = 1796416110.125, duration = 6.375;
            string csv = name + "," + start.ToString("F6", CultureInfo.InvariantCulture) + "," + (start + duration).ToString("F6", CultureInfo.InvariantCulture);
            typeof(Engine).GetMethod("QueueSegment", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(engine, new object[] {engine.Video, stage, csv});
            string queued = Path.GetFileName(Directory.GetFiles(engine.Video.Queue, "*.ts").Single());
            if (queued != "1796416110.125000-6.375000-5.ts") throw new Exception("Actual time/duration was rounded or replaced: " + queued);
        }
        finally { engine.Shutdown(); }
        Console.WriteLine("PASS: no lower deviation cutoff; maximum excess = 3x target; real start/duration retained to microseconds in durable queue");
        return 0;
    }
}

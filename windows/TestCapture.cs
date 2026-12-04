using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Zrmm;

internal static class TestCapture
{
    private static int Main(string[] args)
    {
        var settings = new Settings {Server = args[0], Token = args[1], Seconds = 5, Encoder = "libx264",
            VideoQuality = args.Length > 2 ? args[2] : "Auto", ReceiverPort = args.Length > 4 ? Int32.Parse(args[4]) : 1935};
        var engine = new Engine(settings);
        Process publisher = null;
        try
        {
            engine.RefreshBuffer().GetAwaiter().GetResult();
            engine.PrepareReceiver();
            Thread.Sleep(1000);
            string generated = "-hide_banner -loglevel error -re -f lavfi -i testsrc2=s=640x360:r=25 " +
                "-f lavfi -i sine=sample_rate=48000 -c:v libx264 -threads 2 -preset ultrafast -tune zerolatency " +
                "-g 25 -bf 0 -c:a aac -f flv " + settings.InputUrl;
            string recorded = args.Length > 3 ? "-hide_banner -loglevel error -stream_loop -1 -re -i " + Engine.Quote(args[3]) + " -c copy -f flv " + settings.InputUrl : generated;
            publisher = Process.Start(new ProcessStartInfo(Engine.Ffmpeg, recorded) {UseShellExecute = false, CreateNoWindow = true});
            engine.BeginMonitoring();
            var previewDeadline = DateTime.UtcNow.AddSeconds(35);
            while (DateTime.UtcNow < previewDeadline && (!engine.ObsReceiving || !File.Exists(engine.PreviewFile))) Thread.Sleep(250);
            if (!engine.ObsReceiving || !File.Exists(engine.PreviewFile) || engine.Running || engine.Audio.LastAck.HasValue || engine.Video.LastAck.HasValue)
                throw new Exception("OBS preview must work before any capture/upload session: " + engine.PreviewError);
            Console.WriteLine("PASS: live OBS input and preview while capture/upload is stopped.");
            engine.Start(new List<string>());
            var deadline = DateTime.UtcNow.AddSeconds(40);
            while (DateTime.UtcNow < deadline)
            {
                if (engine.Audio.LastAck.HasValue && engine.Video.LastAck.HasValue && File.Exists(engine.PreviewFile))
                {
                    Console.WriteLine("PASS: local RTMP, Windows audio/video encoders, persistent queue, server ACK and preview.");
                    return 0;
                }
                Thread.Sleep(400);
            }
            Console.Error.WriteLine("Capture/ack failed: " + engine.Audio.Error + " | " + engine.Video.Error +
                " | audio=" + engine.Audio.LastAck + " | video=" + engine.Video.LastAck);
            return 1;
        }
        finally
        {
            engine.Stop(false).GetAwaiter().GetResult();
            if (publisher != null)
            {
                if (!publisher.HasExited) publisher.Kill();
                publisher.Dispose();
            }
            engine.Shutdown();
        }
    }
}

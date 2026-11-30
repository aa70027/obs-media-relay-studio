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
        var engine = new Engine(new Settings {Server = args[0], Token = args[1], Seconds = 5, Encoder = "libx264"});
        Process publisher = null;
        try
        {
            engine.RefreshBuffer().GetAwaiter().GetResult();
            engine.PrepareReceiver();
            Thread.Sleep(1000);
            publisher = Process.Start(new ProcessStartInfo(Engine.Ffmpeg,
                "-hide_banner -loglevel error -re -f lavfi -i testsrc2=s=640x360:r=25 " +
                "-f lavfi -i sine=sample_rate=48000 -c:v libx264 -threads 2 -preset ultrafast -tune zerolatency " +
                "-g 25 -c:a aac -f flv " + Engine.Obs) {UseShellExecute = false, CreateNoWindow = true});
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

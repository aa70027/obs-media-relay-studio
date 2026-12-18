using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Zrmm;

internal static class TestVideoSources
{
    private static void WaitFor(Func<bool> passed, string label)
    {
        var deadline = DateTime.UtcNow.AddSeconds(32);
        while (!passed() && DateTime.UtcNow < deadline) Thread.Sleep(200);
        if (!passed()) throw new Exception(label);
    }

    private static Process Publisher(string address, string size)
    {
        return Process.Start(new ProcessStartInfo(Engine.Ffmpeg, "-nostdin -v error -re -f lavfi -i testsrc2=s=" + size + ":r=25" +
            " -f lavfi -i sine=sample_rate=48000 -c:v libx264 -threads 2 -preset ultrafast -tune zerolatency -g 25 -bf 0 -c:a aac -f flv " +
            Engine.Quote(address)) {UseShellExecute = false, CreateNoWindow = true});
    }

    private static void StopPublisher(Process publisher)
    {
        if (!publisher.HasExited) publisher.Kill();
        publisher.WaitForExit();
    }

    private static int Main(string[] args)
    {
        var settings = new Settings {Server = args[0], Token = args[1], ManageReceiver = false, IngestUrl = args[2],
            Seconds = 2, Encoder = "libx264", VideoQuality = "Original"};
        var source = new VideoSource {Id = Guid.NewGuid().ToString("N"), Name = "RTSP source", Kind = "network", Address = args[3]};
        var obs = settings.VideoSources.Active;
        var list = new VideoSourceList {Selected = obs.Id, Items = new[] {obs, source}};
        list.Validate();
        settings.SaveSources(list);
        if (File.ReadAllText(Path.Combine(Settings.Folder, "settings.json")).Contains(args[3]) || Settings.Load().VideoSources.Items[1].Address != args[3])
            throw new Exception("Network address storage must round-trip without plaintext");
        var engine = new Engine(settings) {ShowSourcePreviews = true};
        using (var first = Publisher(args[2], "640x360"))
        using (var second = Publisher(args[4], "800x450"))
        try
        {
            engine.RefreshBuffer().GetAwaiter().GetResult();
            engine.BeginMonitoring();
            try { WaitFor(() => File.Exists(engine.PreviewFile) && File.Exists(engine.SourcePreviewFile(source)), "Both previews must run while idle"); }
            catch (Exception error) { throw new Exception("OBS frame=" + File.Exists(engine.PreviewFile) + "; network frame=" +
                File.Exists(engine.SourcePreviewFile(source)) + "; OBS error=" + engine.PreviewError, error); }
            engine.Start(new List<string>());
            WaitFor(() => engine.Video.LastAck.HasValue && engine.Audio.LastAck.HasValue, "Original OBS video and independent audio must upload");
            DateTime started = engine.SessionStarted;
            DateTime audio = engine.Audio.LastAck.Value;
            DateTime video = engine.Video.LastAck.Value;
            Console.WriteLine("READY " + source.Id + " " + engine.ClientId);
            RemoteCommand command = null;
            WaitFor(() => (command = engine.PollCommand().GetAwaiter().GetResult()) != null, "Source switch must arrive from server");
            if (command.action != "video-source" || command.source_id != source.Id) throw new Exception("Wrong switch command");
            settings.SaveSources(new VideoSourceList {Items = list.Items, Selected = command.source_id});
            command.ok = true;
            engine.AcknowledgeCommand(command).GetAwaiter().GetResult();
            WaitFor(() => !engine.UsesObsVideo && engine.Video.Receiving && engine.Audio.LastAck > audio &&
                engine.Video.LastAck > video, "Switch must retain the running audio session and resume video uploads");
            if (started != engine.SessionStarted || Settings.Load().VideoSources.Selected != source.Id)
                throw new Exception("Switch must persist without restarting capture/upload session");
            Console.WriteLine("PASS: two independent previews, authenticated remote switch, saved source and uninterrupted audio capture session");
            Thread.Sleep(12000);
            return 0;
        }
        finally
        {
            StopPublisher(first); StopPublisher(second);
            engine.Stop(false).GetAwaiter().GetResult(); engine.Shutdown();
        }
    }
}

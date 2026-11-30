using System;
using System.IO;
using System.Reflection;
using Zrmm;

internal static class TestAdaptiveQuality
{
    private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Call(Engine engine, string name, params object[] args)
    { typeof(Engine).GetMethod(name, Private).Invoke(engine, args); }
    private static void Check(bool success, string message)
    { if (!success) throw new Exception(message); Console.WriteLine("PASS: " + message); }

    private static int Main()
    {
        var settings = new Settings {VideoQuality = "Auto1080"};
        var engine = new Engine(settings);
        try
        {
            settings.Validate(); settings.Save();
            Check(Settings.Load().VideoQuality == "Auto1080", "Auto1080 setting validates and survives restart");
            Call(engine, "ResetQuality");
            Check(engine.Quality == "1080p", "Auto1080 starts at 1080p");
            var capture = typeof(Engine).GetMethod("CaptureArguments", Private);
            string arguments = (string)capture.Invoke(engine, new object[] {engine.Video, "test.ts", 3});
            Check(arguments.Contains("scale=-2:1080") && arguments.Contains("-b:v 5000k"), "Auto1080 uses the 1080p encoding profile");
            for (int i = 0; i < 2; i++) Call(engine, "Adapt", true);
            Check(engine.Quality == "720p", "congestion reduces 1080p to 720p");
            for (int i = 0; i < 4; i++) Call(engine, "Adapt", true);
            Check(engine.Quality == "360p", "continued congestion reaches 360p");
            for (int i = 0; i < 20; i++) Call(engine, "Adapt", true);
            Check(engine.Quality == "360p", "quality never drops below the lowest profile");
            typeof(Engine).GetField("networkKbps", Private).SetValue(engine, 12000);
            for (int i = 0; i < 15; i++) Call(engine, "Adapt", false);
            Check(engine.Quality == "1080p", "stable capacity restores all levels to 1080p");
            for (int i = 0; i < 20; i++) Call(engine, "Adapt", false);
            Check(engine.Quality == "1080p", "Auto1080 never exceeds its ceiling");
            Call(engine, "SetAudioPriority", true);
            Check(engine.Quality == "720p", "audio priority also reduces Auto1080 quality");
            Call(engine, "SetAudioPriority", false);
            typeof(Engine).GetField("networkKbps", Private).SetValue(engine, 6000);
            for (int i = 0; i < 10; i++) Call(engine, "Adapt", false);
            Check(engine.Quality == "720p", "insufficient upload headroom prevents a jump to 1080p");
            typeof(Engine).GetField("networkKbps", Private).SetValue(engine, 12000);
            engine.Audio.Pending = 3;
            for (int i = 0; i < 10; i++) Call(engine, "Adapt", false);
            Check(engine.Quality == "720p", "audio backlog prevents quality increase");
            engine.Audio.Pending = 0;
            for (int i = 0; i < 5; i++) Call(engine, "Adapt", false);
            Check(engine.Quality == "1080p", "quality recovers after the audio backlog clears");
            settings.VideoQuality = "Auto"; Call(engine, "ResetQuality");
            for (int i = 0; i < 20; i++) Call(engine, "Adapt", false);
            Check(engine.Quality == "720p", "existing automatic mode retains its 720p ceiling");
            settings.VideoQuality = "1080p"; Call(engine, "ResetQuality");
            for (int i = 0; i < 6; i++) Call(engine, "Adapt", true);
            Check(engine.Quality == "1080p", "fixed 1080p remains fixed");
            settings.VideoQuality = "Original"; Call(engine, "ResetQuality");
            for (int i = 0; i < 6; i++) Call(engine, "Adapt", true);
            Check(engine.Quality == I18n.T("بدون تغییر"), "unchanged mode is not adapted");
            foreach (var language in new[] {"en", "ar"})
            { I18n.Current = language; Check(I18n.T("خودکار تا 1080p") != "خودکار تا 1080p", "new option translated: " + language); }
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally { engine.Shutdown(); }
    }
}

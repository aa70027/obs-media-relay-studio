using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Zrmm;

internal static class TestIsolation
{
    private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Pump(Task task)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(15);
        while (!task.IsCompleted && DateTime.UtcNow < deadline) { Application.DoEvents(); Thread.Sleep(10); }
        if (!task.IsCompleted) throw new Exception("UI operation blocked"); task.GetAwaiter().GetResult();
    }
    [STAThread]
    private static int Main(string[] args)
    {
        if (args[0] == "receiver-owner")
        {
            var receiver = new Engine(new Settings {ReceiverPort = Int32.Parse(args[1])});
            try { receiver.PrepareReceiver(); }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
                foreach (var entry in receiver.Logs.Snapshot().Take(15)) Console.Error.WriteLine(entry.message);
                Console.Error.WriteLine("Configured port=" + receiver.Settings.ReceiverPort + " URL=" + receiver.Settings.InputUrl);
                receiver.Shutdown(); return 2;
            }
            Console.WriteLine("READY"); Console.Out.Flush(); Thread.Sleep(Timeout.Infinite); return 0;
        }
        string mode = args[0]; int port = Int32.Parse(args[2]);
        var settings = new Settings {Server = args[1], Token = "isolation-test", Radio = mode != "video-only", Video = mode != "audio-only",
            AudioSource = "independent-test-input", Encoder = "libx264", ObsControl = mode == "websocket-failure", ObsPort = Int32.Parse(args[3]),
            ManageReceiver = mode == "occupied-port", ReceiverPort = port, IngestUrl = "rtmp://127.0.0.1:" + port + "/program", Notifications = false, Language = "en"};
        settings.Save(); Application.EnableVisualStyles();
        TcpListener foreign = null;
        if (mode == "occupied-port") { foreign = new TcpListener(IPAddress.Loopback, port); foreign.Start(); }
        using (var activate = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (var form = new StudioForm(false, activate))
        {
            IntPtr handle = form.Handle;
            ((System.Windows.Forms.Timer)typeof(StudioForm).GetField("timer", Private).GetValue(form)).Stop();
            var original = (Engine)typeof(StudioForm).GetField("engine", Private).GetValue(form); original.Shutdown();
            var preferences = (Settings)typeof(StudioForm).GetField("settings", Private).GetValue(form);
            Func<string,string> input = track => track == "audio" ? "-re -f lavfi -i sine=sample_rate=48000" : mode == "video-only" ?
                "-re -f lavfi -i testsrc2=s=640x360:r=25" : "-rw_timeout 1000000 -i " + Engine.Quote(settings.InputUrl);
            var engine = new Engine(preferences, input);
            typeof(StudioForm).GetField("engine", Private).SetValue(form, engine);
            typeof(StudioForm).GetField("detected", Private).SetValue(form, true);
            try
            {
                var start = (Task<bool>)typeof(StudioForm).GetMethod("StartStream", Private).Invoke(form, new object[] {false});
                Pump(start);
                if (!start.Result) throw new Exception("Capture start was blocked by optional input/control");
                var deadline = DateTime.UtcNow.AddSeconds(35);
                while (DateTime.UtcNow < deadline)
                {
                    Application.DoEvents();
                    var obs = (ObsControl)typeof(StudioForm).GetField("obsClient", Private).GetValue(form);
                    bool ack = mode == "video-only" ? engine.Video.LastAck.HasValue : engine.Audio.LastAck.HasValue;
                    bool failureObserved = mode == "occupied-port" ? engine.ReceiverError != null : mode != "websocket-failure" || obs.Error != null;
                    if (ack && failureObserved) break;
                    Thread.Sleep(50);
                }
                if (!engine.Running) throw new Exception("One channel stopped the whole engine");
                if (mode == "video-only")
                {
                    if (!engine.Video.LastAck.HasValue || engine.Audio.Active || engine.Audio.LastAck.HasValue || !engine.Video.Receiving)
                        throw new Exception("Video-only capture/upload depends on audio");
                }
                else if (!engine.Audio.LastAck.HasValue || !engine.Audio.Receiving)
                    throw new Exception("Independent audio did not upload: " + engine.Audio.Error);
                if (mode == "occupied-port" && (engine.ReceiverListening || engine.ReceiverError == null || !engine.ReceiverError.Contains(port.ToString()) || !foreign.Server.IsBound))
                    throw new Exception("Foreign port was falsely marked ready, not identified, or interfered with");
                if (mode == "websocket-failure" && ((ObsControl)typeof(StudioForm).GetField("obsClient", Private).GetValue(form)).Error == null)
                    throw new Exception("Missing WebSocket error status");
                if (mode == "audio-only" && engine.Video.Active) throw new Exception("Audio-only enabled video capture");
                typeof(StudioForm).GetMethod("PaintStatus", Private).Invoke(form, null);
                if (args.Length > 4)
                {
                    using (var bitmap = new Bitmap(form.Width, form.Height))
                    { form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size)); bitmap.Save(args[4]); }
                }
                Pump((Task)typeof(StudioForm).GetMethod("StopStream", Private).Invoke(form, new object[] {false}));
                if (engine.Busy) throw new Exception("Stop was blocked by WebSocket failure");
                Console.WriteLine("PASS: " + mode + ": real FFmpeg capture, ACK, input status and independent UI start/stop");
                return 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
            finally { typeof(StudioForm).GetMethod("Exit", Private).Invoke(form, null); if (foreign != null) foreign.Stop(); }
        }
    }
}

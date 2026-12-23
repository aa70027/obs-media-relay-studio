using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Zrmm;

internal static class TestBackgroundUpdate
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Check(bool success, string label)
    { if (!success) throw new Exception(label); Console.WriteLine("PASS: " + label); }
    private static object Get(object item, string field) { return item.GetType().GetField(field, Private).GetValue(item); }
    private static void Set(object item, string field, object value) { item.GetType().GetField(field, Private).SetValue(item, value); }
    private static object Call(object item, string name, params object[] args)
    { return item.GetType().GetMethod(name, Private).Invoke(item, args); }
    private static void Wait(Task task)
    {
        var deadline = DateTime.UtcNow.AddSeconds(80);
        while (!task.IsCompleted && DateTime.UtcNow < deadline) { Application.DoEvents(); Thread.Sleep(5); }
        if (!task.IsCompleted) throw new TimeoutException();
        task.GetAwaiter().GetResult();
    }
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Directory.CreateDirectory(Settings.Folder);
            var settings = new Settings {UpdateSource = "Server", Server = args[1], Token = "background-test-secret", ObsControl = false};
            settings.Save();
            if (args[0] == "restart")
            {
                var ready = Updates.Prepared();
                Check(ready != null && File.Exists(Updates.VerifyPrepared(ready)), "prepared signed installer survives a separate process restart");
                var cached = Updates.Prepare(ready).GetAwaiter().GetResult();
                Check(cached.version == ready.version, "valid prepared installer is reused without a download URL or network access");
                Updates.ConsumePrepared();
                File.WriteAllText(Path.Combine(Settings.Folder, "Updates", "prepared-update.json.new"), "unfinished marker");
                Check(Updates.Prepared() == null && File.Exists(Updates.VerifyPrepared(ready)),
                    "consumed install attempt and unfinished marker cannot trigger a restart loop");
                Updates.Prepare(ready).GetAwaiter().GetResult();
                return 0;
            }
            if (args[0] == "corrupt")
            {
                var ready = Updates.Prepared();
                File.WriteAllText(Updates.VerifyPrepared(ready), "damaged cached installer");
                bool rejected = false;
                try { Updates.Prepared(); } catch (CryptographicException) { rejected = true; }
                Check(rejected, "corrupted cached installer rejected on restart before execution");
                var fresh = Updates.Latest(settings).GetAwaiter().GetResult();
                Updates.Prepare(fresh).GetAwaiter().GetResult();
                Check(Updates.Prepared() != null, "corrupted package is downloaded again and revalidated");
                return 0;
            }
            Application.EnableVisualStyles();
            using (var activate = new EventWaitHandle(false, EventResetMode.AutoReset))
            using (var window = new StudioForm(false, activate))
            {
                ((System.Windows.Forms.Timer)Get(window, "timer")).Stop();
                var engine = (Engine)Get(window, "engine");
                var work = new TaskCompletionSource<bool>();
                var cancellation = new CancellationTokenSource();
                Set(engine, "workers", work.Task); Set(engine, "run", cancellation); Set(window, "detected", true);
                int pulses = 0;
                using (var pulse = new System.Windows.Forms.Timer {Interval = 30})
                {
                    pulse.Tick += (s, e) => pulses++;
                    pulse.Start();
                    Wait((Task)Call(window, "CheckUpdate", false));
                    pulse.Stop();
                }
                var ready = (Release)Get(window, "preparedUpdate");
                Check(ready != null && engine.Running && engine.Busy, "background check downloads and prepares the update while sender workers remain active");
                Check(pulses >= 2, "Windows UI continues processing events throughout download and signature/hash verification");
                string marker = File.ReadAllText(Path.Combine(Settings.Folder, "Updates", "prepared-update.json"));
                Check(!marker.Contains(settings.Token) && !marker.Contains("http"), "durable ready marker contains no credentials or temporary download URLs");
                var blocked = (Task<bool>)Call(window, "TryApplyPreparedUpdate", false); Wait(blocked);
                Check(!blocked.Result && !(bool)Get(window, "closing"), "installer cannot interrupt active capture/upload");
                work.SetResult(true); cancellation.Cancel();
                Check(!(bool)Call(window, "CanInstallUpdate", false), "automatic download completion alone does not interrupt an idle user");
                Check((bool)Call(window, "CanInstallUpdate", true), "verified package is eligible on next startup before autostart");
                Wait(engine.Stop(true)); Set(window, "updateInstallAllowed", true);
                Check(!(bool)Call(window, "CanInstallUpdate", false), "pause preserves the session and defers installation");
                var stopped = (Task<bool>)Call(window, "StopStream", false); Wait(stopped);
                Check(stopped.Result && (bool)Call(window, "CanInstallUpdate", false), "explicit full stop makes prepared update eligible for automatic installation");
                Set(window, "polling", true);
                Check(!(bool)Call(window, "CanInstallUpdate", false), "remote-command acknowledgement completes before update installation");
                Set(window, "polling", false);
                File.WriteAllText(Updates.VerifyPrepared(ready), "tampered after staging");
                var corrupt = (Task<bool>)Call(window, "TryApplyPreparedUpdate", false); Wait(corrupt);
                Check(!corrupt.Result && !(bool)Get(window, "closing"), "last-moment corruption prevents installer execution and keeps the application open");
                // Restore a verified package for the separate-process restart checks.
                var fresh = Updates.Latest(settings).GetAwaiter().GetResult();
                Updates.Prepare(fresh).GetAwaiter().GetResult();
                Call(window, "Exit");
            }
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}

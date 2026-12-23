using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Zrmm;

internal static class TestObsPanel
{
    [STAThread]
    private static int Main(string[] args)
    {
        var settings = new Settings {Server = args[0], Token = "obs-panel-test", ObsPort = Int32.Parse(args[1]),
            ObsPassword = "fixture-password", Notifications = false, AutoLaunchObs = false, Language = "en", ObsControl = true};
        settings.Save();
        Application.EnableVisualStyles();
        using (var activate = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (var form = new StudioForm(false, activate))
        using (var loop = new ApplicationContext())
        {
            IntPtr handle = form.Handle;
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(StudioForm);
            ((System.Windows.Forms.Timer)type.GetField("timer", flags).GetValue(form)).Stop();
            type.GetField("detected", flags).SetValue(form, true);
            int result = 1;
            form.BeginInvoke((Action)(async () => {
                try
                {
                    Console.WriteLine("READY");
                    var deadline = DateTime.UtcNow.AddSeconds(115);
                    while (!File.Exists(Path.Combine(Settings.Folder, "finished")) && DateTime.UtcNow < deadline)
                    {
                        type.GetField("lastPoll", flags).SetValue(form, DateTime.MinValue);
                        await (Task)type.GetMethod("PollRemote", flags).Invoke(form, null);
                        await Task.Delay(150);
                    }
                    if (!File.Exists(Path.Combine(Settings.Folder, "finished"))) throw new Exception("OBS panel test timed out");
                    result = 0;
                }
                catch (Exception error) { Console.Error.WriteLine(error); }
                finally { type.GetMethod("Exit", flags).Invoke(form, null); loop.ExitThread(); }
            }));
            Application.Run(loop);
            return result;
        }
    }
}

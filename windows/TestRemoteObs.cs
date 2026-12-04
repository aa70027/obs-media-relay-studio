using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Zrmm;

internal static class TestRemoteObs
{
    [STAThread]
    private static int Main(string[] args)
    {
        var settings = new Settings {Server = args[0], Token = "remote-obs-test", ObsPort = Int32.Parse(args[1]),
            ObsPassword = "fixture-password", ReceiverPort = Int32.Parse(args[2]), Notifications = false, Encoder = "libx264", Language = "en", ObsControl = true};
        settings.Save();
        Application.EnableVisualStyles();
        using (var activate = new EventWaitHandle(false, EventResetMode.AutoReset))
        using (var form = new StudioForm(false, activate))
        {
            IntPtr handle = form.Handle;
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var type = typeof(StudioForm);
            ((System.Windows.Forms.Timer)type.GetField("timer", flags).GetValue(form)).Stop();
            type.GetField("detected", flags).SetValue(form, true);
            int result = 1;
            using (var loop = new ApplicationContext())
            {
            form.BeginInvoke((Action)(async () => {
            try
            {
                for (int i = 0; i < 5; i++)
                {
                    if (i == 4) ((Settings)type.GetField("settings", flags).GetValue(form)).ObsPassword = "wrong";
                    type.GetField("lastPoll", flags).SetValue(form, DateTime.MinValue);
                    var task = (Task)type.GetMethod("PollRemote", flags).Invoke(form, null);
                    var deadline = DateTime.UtcNow.AddSeconds(20);
                    await Task.WhenAny(task, Task.Delay(20000));
                    if (!task.IsCompleted)
                    {
                        int threads, ports; ThreadPool.GetAvailableThreads(out threads, out ports);
                        throw new Exception("Remote OBS command timed out at step " + i + "; task=" + task.Status + "; polling=" +
                            type.GetField("polling", flags).GetValue(form) + "; obs=" + ((ObsControl)type.GetField("obsClient", flags).GetValue(form)).Stage + "; available threads=" + threads);
                    }
                    await task;
                    while ((bool)type.GetField("controllingObs", flags).GetValue(form) && DateTime.UtcNow < deadline)
                    { await Task.Delay(10); }
                    var obs = (ObsControl)type.GetField("obsClient", flags).GetValue(form);
                    if (i < 4 && (!obs.Connected || obs.Streaming != (i < 2))) throw new Exception("OBS state did not follow command");
                    if (i == 4 && obs.Error == null) throw new Exception("OBS authentication error missing");
                    Console.WriteLine("PASS: remote command step " + i + ", OBS stage " + obs.Stage);
                }
                Console.WriteLine("PASS: web commands control OBS and remain successful for the sender when optional OBS authentication fails");
                result = 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); result = 1; }
            finally { type.GetMethod("Exit", flags).Invoke(form, null); loop.ExitThread(); }
            }));
            Application.Run(loop);
            }
            return result;
        }
    }
}

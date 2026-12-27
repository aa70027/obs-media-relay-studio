using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;
using Zrmm;

internal static class TestWindowsClients
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    [DllImport("advapi32.dll")] private static extern int RegOverridePredefKey(IntPtr key, IntPtr target);
    private static void Check(bool success, string label) { if (!success) throw new Exception(label); Console.WriteLine("PASS: " + label); }
    private static object Get(object item, string field) { return item.GetType().GetField(field, Private).GetValue(item); }
    private static object Call(object item, string name, params object[] args) { return item.GetType().GetMethod(name, Private).Invoke(item, args); }
    private static void Wait(Task task)
    {
        var deadline = DateTime.UtcNow.AddSeconds(35);
        while (!task.IsCompleted && DateTime.UtcNow < deadline) { Application.DoEvents(); Thread.Sleep(10); }
        if (!task.IsCompleted) throw new TimeoutException(); task.GetAwaiter().GetResult();
    }
    [STAThread]
    private static int Main(string[] args)
    {
        if (args[0] == "image")
        {
            using (var bitmap = new Bitmap(2048, 1536, PixelFormat.Format24bppRgb))
            {
                var area = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.WriteOnly, bitmap.PixelFormat);
                byte[] noise = new byte[area.Stride * area.Height]; new Random(7).NextBytes(noise);
                Marshal.Copy(noise, 0, area.Scan0, noise.Length); bitmap.UnlockBits(area);
                bitmap.Save(args[1], ImageFormat.Jpeg);
            }
            using (var input = File.OpenRead(args[1]))
            {
                byte[] jpeg = CameraSnapshots.Compress(input); Check(jpeg.Length <= 30720, "high-detail image compressed within the 30-KiB cap");
                using (var stream = new MemoryStream(jpeg))
                using (var image = Image.FromStream(stream)) Check(image.Width <= 960 && image.Height <= 720, "compressed snapshot has bounded dimensions and remains a valid JPEG");
            }
            return 0;
        }
        string registryPath = "Software\\ZRMM-Test-" + Guid.NewGuid().ToString("N");
        var testRegistry = Registry.CurrentUser.CreateSubKey(registryPath);
        bool overridden = false;
        try
        {
            var camera = new CameraDefinition {Id = new string('2', 32), Name = "Fixture camera", Url = args[2] + "fixture.jpg",
                OriginalUrl = args[2] + "original.jpg", Username = "fixture-user", Password = "fixture-camera-secret"};
            var settings = new Settings {Server = args[1], Token = "test-agent", GithubToken = "local-github-secret", UpdateSource = "Server",
                AudioSource = "Fixture", Video = true, Radio = false, ManageReceiver = false, AutoLaunchObs = false, RunAtLogin = false,
                ObsControl = false, VideoQuality = "360p", Cameras = new[] {camera}, CameraConfigured = true, CameraIntervalSeconds = 2,
                VideoSources = new VideoSourceList {Selected = new string('3', 32), Items = new[] {
                    new VideoSource {Id = new string('3', 32), Name = "Video fixture", Kind = "network", Address = "rtsp://127.0.0.1/fixture", Preview = true}}}};
            var slow = camera.Copy(); slow.Id = new string('4', 32); slow.Name = "Slow camera fixture"; slow.Url = args[2] + "slow.jpg";
            settings.Cameras = new[] {camera, slow};
            settings.Save();
            string saved = File.ReadAllText(Path.Combine(Settings.Folder, "settings.json"));
            Check(!saved.Contains(camera.Url) && !saved.Contains(camera.Password) && !saved.Contains(camera.Username), "camera URLs and credentials protected on disk with DPAPI");
            Check(Settings.Load().Cameras[0].Password == camera.Password && Settings.Load().Cameras[0].Url == camera.Url, "camera settings survive restart");
            var values = ClientSettings.Export(settings); values["AudioPauseVideoQueue"] = 8; values["AudioResumeVideoQueue"] = 2;
            var imported = ClientSettings.Import(settings, values);
            Check(imported.Server == settings.Server && imported.Token == settings.Token && imported.GithubToken == settings.GithubToken &&
                imported.UpdateSource == settings.UpdateSource && imported.AudioPauseVideoQueue == 8, "server policy preserves every connection/bootstrap field");
            values["Server"] = "https://untrusted.invalid/"; bool rejected = false;
            try { ClientSettings.Import(settings, values); } catch (InvalidDataException) { rejected = true; }
            Check(rejected, "client independently rejects remotely supplied server connection fields");
            int registryResult = RegOverridePredefKey(new IntPtr(unchecked((int)0x80000001u)), testRegistry.Handle.DangerousGetHandle());
            overridden = registryResult == 0; if (!overridden) Console.WriteLine("Registry override error: " + registryResult);
            Check(overridden, "application preference tests use an isolated per-process registry");
            Application.EnableVisualStyles();
            using (var activate = new EventWaitHandle(false, EventResetMode.AutoReset))
            using (var window = new StudioForm(false, activate))
            using (var cameraRun = new CancellationTokenSource())
            {
                ((System.Windows.Forms.Timer)Get(window, "timer")).Stop();
                typeof(StudioForm).GetField("detected", Private).SetValue(window, true);
                var engine = (Engine)Get(window, "engine"); settings = engine.Settings;
                string inputPreviewFile = engine.SourcePreviewFile(settings.VideoSources.Active);
                Directory.CreateDirectory(Path.GetDirectoryName(inputPreviewFile));
                using (var picture = new Bitmap(640, 360)) {
                    using (var graphics = Graphics.FromImage(picture)) graphics.Clear(Color.Red);
                    picture.Save(inputPreviewFile, ImageFormat.Jpeg);
                }
                string originalPreviewKey = (string)Call(window, "InputPreviewKey");
                settings.VideoSources.Active.Preview = false;
                Check((string)Call(window, "InputPreviewKey") == "", "disabled source preview is unavailable to the website");
                settings.VideoSources.Active.Preview = true;
                settings.VideoSources.Active.Address += "-edited";
                Check((string)Call(window, "InputPreviewKey") != originalPreviewKey, "editing a source changes the remote preview identity");
                settings.VideoSources.Active.Address = "rtsp://127.0.0.1/fixture";
                typeof(Engine).GetField("inputArguments", Private).SetValue(engine, new Func<string, string>(track =>
                    "-re -loop 1 -framerate 10 -i " + Engine.Quote(args[3])));
                var snapshots = Task.Run(() => engine.Cameras.Run(cameraRun.Token));
                var invalid = new WindowsPolicy {mode = "server", revision = 987, settings = new System.Collections.Generic.Dictionary<string, object>()};
                bool policyRejected = false;
                try { Wait((Task)Call(window, "ApplyClientSettings", invalid, false)); } catch (InvalidDataException) { policyRejected = true; }
                Check(policyRejected && (long)Get(window, "failedClientRevision") == 987, "failed policy revisions are remembered to prevent repeated interruptions");
                Wait((Task)Call(window, "SyncClientSettings", true));
                Check((long)Get(window, "failedClientRevision") == -1, "client-managed mode clears a previously failed server policy");
                File.WriteAllText(Path.Combine(Settings.Folder, "ready.json"), new JavaScriptSerializer().Serialize(new {client_id = engine.ClientId, camera_id = camera.Id}));
                bool started = false, activeApplied = false, localChecked = false, localReleased = false, previewChecked = false;
                long firstRevision = 0; DateTime firstSession = DateTime.MinValue;
                var deadline = DateTime.UtcNow.AddSeconds(75);
                while (DateTime.UtcNow < deadline && !File.Exists(Path.Combine(Settings.Folder, "stop")))
                {
                    File.SetLastWriteTimeUtc(inputPreviewFile, DateTime.UtcNow);
                    Wait((Task)Call(window, "SyncClientSettings", false));
                    string receivedPreview = Path.Combine(Settings.Folder, "preview-received.jpg");
                    if (!previewChecked && File.Exists(receivedPreview)) {
                        using (var sent = new Bitmap(receivedPreview)) {
                            var pixel = sent.GetPixel(sent.Width / 2, sent.Height / 2);
                            Check(pixel.R > 200 && pixel.G < 70 && pixel.B < 70, "website image matches the main input preview pixels, independently of photo cameras");
                        }
                        previewChecked = true;
                    }
                    if (settings.ManagedByServer && !localChecked)
                    {
                        Check(!((TabControl)Get(window, "settingsTabs")).TabPages[1].Enabled && !((ComboBox)Get(window, "duration")).Enabled,
                            "server-managed recording settings are read-only locally");
                        ((ComboBox)Get(window, "duration")).SelectedItem = 10;
                        ((TextBox)Get(window, "githubRepo")).Text = "fixture/local-only-repository";
                        int before = settings.Seconds;
                        Check((bool)Call(window, "SaveConnectionOnly") && settings.Seconds == before && settings.GithubRepository == "fixture/local-only-repository",
                            "local connection editor saves bootstrap fields without overwriting managed settings");
                        firstRevision = settings.RemoteRevision; localChecked = true;
                        File.WriteAllText(Path.Combine(Settings.Folder, "managed"), "ready");
                    }
                    if (File.Exists(Path.Combine(Settings.Folder, "start-engine")) && !started)
                    {
                        engine.Start(new string[0]); firstSession = engine.SessionStarted; started = true;
                        File.WriteAllText(Path.Combine(Settings.Folder, "streaming"), "ready");
                    }
                    if (started && settings.RemoteRevision > firstRevision && settings.ManagedByServer && !activeApplied)
                    {
                        Check(engine.Running && engine.Busy && engine.SessionStarted > firstSession && settings.VideoRetentionSeconds == 95,
                            "policy changes while capturing stop and restart the real FFmpeg sender with the new settings");
                        Check(settings.Server == args[1] && settings.Token == "test-agent" && settings.GithubToken == "local-github-secret",
                            "active policy application retains local server credentials");
                        activeApplied = true; File.WriteAllText(Path.Combine(Settings.Folder, "active-applied"), "ready");
                    }
                    if (localChecked && !settings.ManagedByServer && !localReleased)
                    {
                        Check(((TabControl)Get(window, "settingsTabs")).TabPages[1].Enabled,
                            "switching back to client settings unlocks local recording controls");
                        localReleased = true; File.WriteAllText(Path.Combine(Settings.Folder, "released"), "ready");
                    }
                    Application.DoEvents(); Thread.Sleep(40);
                }
                Check(localChecked && activeApplied && localReleased && previewChecked, "server-managed and client-managed lifecycle completed with input preview relay");
                Wait(engine.Stop(false)); cameraRun.Cancel(); Wait(snapshots); Call(window, "Exit");
            }
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally
        {
            if (overridden) RegOverridePredefKey(new IntPtr(unchecked((int)0x80000001u)), IntPtr.Zero);
            testRegistry.Dispose(); Registry.CurrentUser.DeleteSubKeyTree(registryPath, false);
        }
    }
}

using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Http;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;
using Zrmm;

[assembly: AssemblyTitle("ZRMM Studio Setup")]
[assembly: AssemblyProduct("ZRMM Studio")]
[assembly: AssemblyCompany("ZRMM")]

internal static class Setup
{
    internal static Action<string, bool> Progress = (message, failed) => {};
    private static readonly string Programs = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
    private static readonly string Root = Path.Combine(Programs, "ZRMM Studio");
    private static readonly string Backup = Root + ".previous";
    private const string App = "ZRMM-Studio.exe";
    private const string Key = "Software\\Microsoft\\Windows\\CurrentVersion\\";

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Zrmm.StartupDiagnostics.Initialize("Setup", !args.Contains("--silent") && !args.Contains("--update"));
            return Run(args);
        }
        catch (Exception error)
        {
            Zrmm.StartupDiagnostics.Report(error);
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        Application.EnableVisualStyles();
        I18n.Current = Settings.Load().Language;
        string selectedLanguage = args.FirstOrDefault(a => a.StartsWith("--language="));
        selectedLanguage = selectedLanguage == null ? Environment.GetEnvironmentVariable("ZRMM_SETUP_LANGUAGE") : selectedLanguage.Substring(11);
        if (!String.IsNullOrEmpty(selectedLanguage)) I18n.Current = selectedLanguage;
        else if (!args.Contains("--startup-check") && !args.Contains("--silent") && !args.Contains("--update") && !I18n.ChooseLanguage()) return 0;
        Zrmm.StartupDiagnostics.Stage("Visual styles initialized; preparing installer window");
        if (args.Contains("--startup-check"))
        {
            using (var window = new SetupWindow()) window.CreateControl();
            Zrmm.StartupDiagnostics.Stage("Startup check passed; installer window constructed");
            return 0;
        }
        string title = "ZRMM Studio";
        bool unattended = args.Contains("--update") || args.Contains("--silent");
        if (!unattended && !args.Contains("--uninstall") && !args.Contains("--rollback"))
        {
            using (var window = new SetupWindow())
            {
                Application.Run(window);
                return window.Result;
            }
        }
        try
        {
            Directory.CreateDirectory(Programs);
            if (args.Contains("--uninstall"))
            {
                WaitForStudio();
                Remove();
                return 0;
            }
            if (args.Contains("--rollback"))
            {
                WaitForStudio();
                Rollback();
                Process.Start(Path.Combine(Root, App));
                return 0;
            }
            WaitForStudio();
            Install();
            if (!args.Contains("--silent")) Process.Start(Path.Combine(Root, App));
            return 0;
        }
        catch (Exception error)
        {
            if (unattended)
                File.AppendAllText(Path.Combine(Path.GetTempPath(), "ZRMM-Studio-Setup.log"), error + Environment.NewLine);
            else MessageBox.Show(error.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            if (args.Contains("--update") && File.Exists(Path.Combine(Root, App))) Process.Start(Path.Combine(Root, App));
            return 1;
        }
    }

    private static void WaitForStudio()
    {
        for (int second = 0; second < 12; second++)
        {
            Mutex running;
            if (!Mutex.TryOpenExisting("Local\\ZRMM-Studio-Desktop", out running)) return;
            running.Dispose();
            Thread.Sleep(1000);
        }
        throw new InvalidOperationException(I18n.T("برای ادامه، ZRMM Studio را از کنار ساعت ببندید."));
    }

    private static void Install()
    {
        string staging = Root + ".staging-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(staging);
        try
        {
            Progress(I18n.T("آماده‌سازی فایل‌های نصب…"), false);
            using (var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
            using (var zip = new ZipArchive(payload, ZipArchiveMode.Read))
            {
                foreach (var entry in zip.Entries)
                {
                    string target = Path.GetFullPath(Path.Combine(staging, entry.FullName));
                    if (!target.StartsWith(staging + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException(I18n.T("بستهٔ نصب معتبر نیست."));
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    if (!String.IsNullOrEmpty(entry.Name))
                    {
                        Progress(I18n.T("نصب ") + entry.FullName, false);
                        entry.ExtractToFile(target, false);
                    }
                }
            }
            foreach (var name in new[] {App, "bin\\ffmpeg.exe", "bin\\mediamtx.exe", "bin\\mediamtx.yml"})
                if (!File.Exists(Path.Combine(staging, name))) throw new FileNotFoundException(name);
            string manager = Path.Combine(Programs, "ZRMM-Studio-Setup.exe");
            string current = Assembly.GetExecutingAssembly().Location;
            if (!String.Equals(current, manager, StringComparison.OrdinalIgnoreCase)) File.Copy(current, manager, true);
            if (Directory.Exists(Backup)) Directory.Delete(Backup, true);
            if (Directory.Exists(Root)) Directory.Move(Root, Backup);
            try
            {
                Directory.Move(staging, Root);
                Register(manager);
                var preferences = Settings.Load(); preferences.Language = I18n.Current; preferences.Save();
                Progress(I18n.T("فایل‌ها و میان‌برهای برنامه نصب شدند."), false);
            }
            catch
            {
                if (Directory.Exists(Root)) Directory.Delete(Root, true);
                if (Directory.Exists(Backup)) Directory.Move(Backup, Root);
                throw;
            }
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
    }

    private static void Register(string manager)
    {
        string app = Path.Combine(Root, App);
        using (var key = Registry.CurrentUser.CreateSubKey(Key + "Run"))
        {
            if (Settings.Load().RunAtLogin) key.SetValue("ZRMM Studio", "\"" + app + "\" --tray");
            else key.DeleteValue("ZRMM Studio", false);
        }
        using (var key = Registry.CurrentUser.CreateSubKey(Key + "Uninstall\\ZRMM Studio"))
        {
            key.SetValue("DisplayName", "ZRMM Studio");
            key.SetValue("DisplayVersion", FileVersionInfo.GetVersionInfo(app).FileVersion);
            key.SetValue("Publisher", "Amir Rahimi");
            key.SetValue("URLInfoAbout", "https://github.com/aa70027/obs-media-relay-studio");
            key.SetValue("DisplayIcon", app);
            key.SetValue("UninstallString", "\"" + manager + "\" --uninstall");
            key.SetValue("InstallLocation", Root);
        }
        var shell = Type.GetTypeFromProgID("WScript.Shell");
        dynamic shortcut = ((dynamic)Activator.CreateInstance(shell)).CreateShortcut(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Programs), "ZRMM Studio.lnk"));
        shortcut.TargetPath = app;
        shortcut.WorkingDirectory = Root;
        shortcut.Save();
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);

    private static void Remove()
    {
        Progress(I18n.T("حذف فایل‌های برنامه و میان‌برها…"), false);
        using (var key = Registry.CurrentUser.OpenSubKey(Key + "Run", true))
            if (key != null) key.DeleteValue("ZRMM Studio", false);
        Registry.CurrentUser.DeleteSubKeyTree(Key + "Uninstall\\ZRMM Studio", false);
        File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "ZRMM Studio.lnk"));
        if (Directory.Exists(Root)) Directory.Delete(Root, true);
        if (Directory.Exists(Backup)) Directory.Delete(Backup, true);
        Progress(I18n.T("حذف نصب پایان یافت."), false);
    }

    private static void Rollback()
    {
        if (!Directory.Exists(Backup)) throw new InvalidOperationException(I18n.T("نسخهٔ قبلی پیدا نشد."));
        string displaced = Root + ".displaced-" + Guid.NewGuid().ToString("N");
        if (Directory.Exists(Root)) Directory.Move(Root, displaced);
        try { Directory.Move(Backup, Root); }
        catch
        {
            if (Directory.Exists(displaced)) Directory.Move(displaced, Root);
            throw;
        }
        if (Directory.Exists(displaced)) Directory.Move(displaced, Backup);
        Register(Assembly.GetExecutingAssembly().Location);
    }

    internal static bool Installed { get { return File.Exists(Path.Combine(Root, App)); } }
    internal static string InstalledVersion { get { return Installed ? FileVersionInfo.GetVersionInfo(Path.Combine(Root, App)).FileVersion : I18n.T("نصب نشده"); } }
    internal static bool Previous { get { return Directory.Exists(Backup); } }
    internal static void Operate(string action)
    {
        Progress(I18n.T("بررسی وضعیت اجرای برنامه…"), false);
        WaitForStudio();
        if (action == "remove") Remove();
        else if (action == "rollback") Rollback();
        else Install();
    }
    internal static void Launch() { Process.Start(Path.Combine(Root, App)); }
}

internal sealed class SetupWindow : Form
{
    private readonly Label version, status;
    private readonly RichTextBox log;
    private readonly Button install, reinstall, remove, rollback, exit;
    private readonly ProgressBar progress;
    private readonly CheckBox launch;
    private bool busy;
    internal int Result = 0;
    private readonly Color navy = Color.FromArgb(20, 46, 66);

    internal SetupWindow()
    {
        Text = I18n.T("نصب ZRMM Studio");
        Size = new Size(880, 650);
        MinimumSize = new Size(740, 560);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 10);
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = true;
        BackColor = Color.FromArgb(237, 244, 248);
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("StudioIcon.ico"))
        using (var icon = new Icon(stream, new Size(64, 64))) Icon = (Icon)icon.Clone();
        var layout = new TableLayoutPanel {Dock = DockStyle.Fill, Padding = new Padding(22), ColumnCount = 1, RowCount = 7};
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 86));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        Controls.Add(layout);
        var header = new Panel {Dock = DockStyle.Fill, BackColor = navy};
        var picture = new PictureBox {Dock = DockStyle.Right, Width = 80, Image = Icon.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom};
        var title = new Label {Text = I18n.T("ZRMM STUDIO\nنصب و مدیریت برنامهٔ ویندوز"), Dock = DockStyle.Fill,
            ForeColor = Color.White, Font = new Font("Segoe UI", 15, FontStyle.Bold), TextAlign = ContentAlignment.MiddleRight,
            Padding = new Padding(18, 0, 18, 0)};
        header.Controls.Add(title); header.Controls.Add(picture);
        layout.Controls.Add(header, 0, 0);
        var credit = new LinkLabel {Text = "Amir Rahimi · github.com/aa70027", Dock = DockStyle.Bottom,
            Height = 25, RightToLeft = RightToLeft.No, LinkColor = navy};
        credit.LinkClicked += (s, e) => Process.Start("https://github.com/aa70027");
        layout.Controls.Add(credit, 0, 6);
        version = new Label {Text = I18n.T("در حال بررسی آخرین نسخه از سایت…"), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight};
        layout.Controls.Add(version, 0, 1);
        log = new RichTextBox {Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None,
            Font = new Font("Segoe UI", 10), RightToLeft = RightToLeft.Yes};
        layout.Controls.Add(log, 0, 2);
        progress = new ProgressBar {Dock = DockStyle.Fill, Style = ProgressBarStyle.Blocks};
        layout.Controls.Add(progress, 0, 3);
        status = new Label {Text = I18n.T("در حال بررسی…"), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight};
        layout.Controls.Add(status, 0, 4);
        var actions = new FlowLayoutPanel {Dock = DockStyle.Fill, WrapContents = false};
        install = Button(I18n.T("نصب / آپدیت"), async () => await Operate("install"));
        reinstall = Button(I18n.T("نصب مجدد"), async () => await Operate("reinstall"));
        remove = Button(I18n.T("حذف نصب"), async () => await Operate("remove"));
        rollback = Button(I18n.T("نسخهٔ قبلی"), async () => await Operate("rollback"));
        exit = Button(I18n.T("خروج"), () => { Close(); return Task.FromResult(0); });
        launch = new CheckBox {Text = I18n.T("اجرای برنامه"), Checked = true, AutoSize = true, Margin = new Padding(8, 12, 0, 0)};
        actions.Controls.AddRange(new Control[] {install, reinstall, remove, rollback, exit, launch});
        layout.Controls.Add(actions, 0, 5);
        Setup.Progress = (message, failed) => {
            if (IsDisposed) return;
            BeginInvoke((Action)(() => Write(message, failed)));
        };
        Shown += async (s, e) => {
            Zrmm.StartupDiagnostics.Stage("Installer window shown; starting online version check");
            await CheckVersion();
        };
        FormClosing += (s, e) => { if (busy) e.Cancel = true; };
        Enable(false);
        I18n.Apply(this);
    }

    private Button Button(string label, Func<Task> action)
    {
        var button = new Button {Text = label, Width = 105, Height = 38, BackColor = navy, ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat};
        button.FlatAppearance.BorderSize = 0;
        button.Click += async (s, e) => await action();
        return button;
    }

    private void Enable(bool available)
    {
        install.Enabled = available;
        reinstall.Enabled = remove.Enabled = available && Setup.Installed;
        rollback.Enabled = available && Setup.Previous;
        exit.Enabled = !busy;
    }

    private void Write(string message, bool failed)
    {
        log.SelectionStart = log.TextLength;
        log.SelectionColor = failed ? Color.FromArgb(190, 35, 49) : Color.FromArgb(25, 71, 77);
        log.AppendText(DateTime.Now.ToString("HH:mm:ss") + "  " + message + Environment.NewLine);
        log.ScrollToCaret();
        try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "ZRMM-Studio-Setup.log"),
            DateTime.Now.ToString("s") + (failed ? " ERROR " : " ") + message + Environment.NewLine); } catch (Exception) {}
    }

    private async Task CheckVersion()
    {
        string bundled = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
        try
        {
            {
                var release = await Updates.Latest(Settings.Load());
                string remote = release.version;
                version.Text = I18n.T("نسخهٔ نصب‌شده ") + Setup.InstalledVersion + I18n.T(" · نسخهٔ این بسته ") + bundled +
                    I18n.T("\nآخرین نسخهٔ سایت ") + remote + (new Version(remote) > new Version(bundled) ? I18n.T(" · بستهٔ جدیدتری منتشر شده است") : I18n.T(" · این بسته به‌روز است"));
                Write(I18n.T("بررسی نسخهٔ سایت انجام شد."), false);
            }
        }
        catch (Exception error)
        {
            version.Text = I18n.T("نسخهٔ نصب‌شده ") + Setup.InstalledVersion + I18n.T(" · نسخهٔ بسته ") + bundled + I18n.T("\nبررسی اینترنتی نسخه انجام نشد.");
            Write(I18n.T("بررسی نسخه: ") + error.Message, true);
        }
        status.Text = Setup.Installed ? I18n.T("برای ادامه یکی از گزینه‌ها را انتخاب کنید.") : I18n.T("آمادهٔ نصب");
        Enable(true);
    }

    private async Task Operate(string action)
    {
        if (busy) return;
        busy = true;
        Enable(false);
        progress.Style = ProgressBarStyle.Marquee;
        status.Text = action == "remove" ? I18n.T("در حال حذف نصب…") : I18n.T("در حال نصب…");
        try
        {
            await Task.Run(() => Setup.Operate(action));
            progress.Style = ProgressBarStyle.Blocks;
            progress.Value = 100;
            status.Text = I18n.T("عملیات با موفقیت پایان یافت.");
            Result = 0;
            Write(status.Text, false);
            if (action != "remove" && launch.Checked) Setup.Launch();
        }
        catch (Exception error)
        {
            Result = 1;
            progress.Style = ProgressBarStyle.Blocks;
            status.Text = I18n.T("عملیات با خطا متوقف شد.");
            Write(error.Message, true);
        }
        finally { busy = false; Enable(true); }
    }
}

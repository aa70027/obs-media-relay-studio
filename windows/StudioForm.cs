using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("ZRMM Studio")]
[assembly: AssemblyProduct("ZRMM Studio")]
[assembly: AssemblyCompany("ZRMM")]

namespace Zrmm
{
    internal static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                StartupDiagnostics.Initialize("Studio", true);
                Run(args);
                return 0;
            }
            catch (Exception error)
            {
                StartupDiagnostics.Report(error);
                return 1;
            }
        }

        private static void Run(string[] args)
        {
            bool created;
            using (var guard = new Mutex(true, "Local\\ZRMM-Studio-Desktop", out created))
            using (var activate = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\ZRMM-Studio-Activate"))
            {
                if (!created)
                {
                    if (!args.Contains("--tray")) activate.Set();
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new StudioForm(args.Contains("--tray"), activate));
            }
        }
    }

    internal sealed class StudioForm : Form
    {
        private readonly Color ink = Color.FromArgb(23, 47, 54), muted = Color.FromArgb(67, 92, 97);
        private readonly Color mint = Color.FromArgb(174, 225, 197), blush = Color.FromArgb(245, 166, 174);
        private readonly Color navy = Color.FromArgb(20, 46, 66);
        private readonly Color danger = Color.FromArgb(176, 26, 47), success = Color.FromArgb(13, 121, 67);
        private readonly Settings settings = Settings.Load();
        private readonly Engine engine;
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer {Interval = 1000};
        private readonly Label summary, network, banner, issue;
        private readonly RichTextBox audio, video;
        private readonly PictureBox preview;
        private readonly DataGridView logTable;
        private readonly ComboBox logFilter;
        private readonly Label logSummary;
        private int logRevision = -1;
        private readonly TabControl tabs;
        private readonly ComboBox source, encoder, duration;
        private readonly TextBox endpoint, token;
        private readonly NumericUpDown sync;
        private readonly CheckBox launch, radio, picture;
        private readonly Button start, pause, stop, save, update;
        private readonly Icon playIcon, pauseIcon, stopIcon, appIcon, errorIcon;
        private readonly bool trayOnly;
        private readonly EventWaitHandle activate;
        private readonly List<string> gpu = new List<string>();
        private string previewStamp;
        private bool detected, closing, full, stopInProgress;
        private FormWindowState beforeFull;
        private Rectangle windowBounds;
        private bool previousFailure, polling;
        private DateTime lastNotification, lastPoll;
        private string lastIssue = "";
        private string lastRemoteFailure = "";

        public StudioForm(bool trayOnly, EventWaitHandle activate)
        {
            this.trayOnly = trayOnly;
            this.activate = activate;
            engine = new Engine(settings);
            playIcon = StatusIcon("play", Color.FromArgb(35, 122, 90));
            pauseIcon = StatusIcon("pause", Color.FromArgb(164, 104, 34));
            stopIcon = StatusIcon("stop", Color.FromArgb(67, 84, 101));
            errorIcon = StatusIcon("stop", danger);
            appIcon = LoadAppIcon();
            Text = "ZRMM Studio";
            Icon = appIcon;
            Font = new Font("Segoe UI", 10);
            ForeColor = ink;
            BackColor = mint;
            MinimumSize = new Size(760, 600);
            Size = new Size(1090, 742);
            StartPosition = FormStartPosition.CenterScreen;
            RightToLeft = RightToLeft.Yes;
            RightToLeftLayout = true;
            KeyPreview = true;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(18) };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 78));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 62));
            Controls.Add(layout);
            var header = new Panel {Dock = DockStyle.Fill, BackColor = navy, Padding = new Padding(14, 0, 14, 0)};
            var brand = LabelOf("ZRMM STUDIO", 23, true);
            brand.Dock = DockStyle.Right;
            brand.Width = 290;
            brand.TextAlign = ContentAlignment.MiddleRight;
            brand.ForeColor = Color.White;
            header.Controls.Add(brand);
            var logo = new PictureBox {Image = appIcon.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, Width = 54, Dock = DockStyle.Right};
            header.Controls.Add(logo);
            var buttons = new FlowLayoutPanel {Dock = DockStyle.Left, Width = 405, FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false, Padding = new Padding(0, 17, 0, 0), RightToLeft = RightToLeft.No};
            start = ButtonOf("شروع", 77, async (s, e) => await StartStream());
            pause = ButtonOf("مکث", 67, async (s, e) => await StopStream(true));
            stop = ButtonOf("توقف", 71, async (s, e) => await StopStream(false));
            buttons.Controls.AddRange(new Control[] {start, pause, stop, ButtonOf("تمام‌صفحه", 106, (s, e) => Fullscreen())});
            header.Controls.Add(buttons);
            layout.Controls.Add(header, 0, 0);

            tabs = new TabControl {Dock = DockStyle.Fill, RightToLeftLayout = true};
            var home = new TabPage("وضعیت زنده") {BackColor = mint, Padding = new Padding(11)};
            var options = new TabPage("تنظیمات") {BackColor = Color.White, AutoScroll = true, Padding = new Padding(15)};
            tabs.TabPages.AddRange(new[] {home, options});
            layout.Controls.Add(tabs, 0, 1);
            var logPage = new TabPage("گزارش‌ها") {BackColor = Color.White, Padding = new Padding(10)};
            var logLayout = new TableLayoutPanel {Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3};
            logLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            logLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            logLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            var logTools = new FlowLayoutPanel {Dock = DockStyle.Fill, WrapContents = false};
            logFilter = new ComboBox {DropDownStyle = ComboBoxStyle.DropDownList, Width = 150};
            logFilter.Items.AddRange(new object[] {"همهٔ رویدادها", "خطاها", "هشدارها"});
            logFilter.SelectedIndex = 0;
            logFilter.SelectedIndexChanged += (s, e) => logRevision = -1;
            logTools.Controls.AddRange(new Control[] {logFilter,
                ButtonOf("خروجی فایل", 110, (s, e) => ExportLogs()),
                ButtonOf("پوشهٔ لاگ", 110, (s, e) => Process.Start("explorer.exe", Engine.Quote(Settings.Folder)))});
            logTable = new DataGridView {Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
                AllowUserToDeleteRows = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCells, BackgroundColor = Color.White,
                BorderStyle = BorderStyle.None, AllowUserToResizeRows = false};
            logTable.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            logTable.Columns.Add(new DataGridViewTextBoxColumn {Name = "time", HeaderText = "زمان", Width = 145});
            logTable.Columns.Add(new DataGridViewTextBoxColumn {Name = "level", HeaderText = "نوع", Width = 65});
            logTable.Columns.Add(new DataGridViewTextBoxColumn {Name = "source", HeaderText = "بخش", Width = 110});
            logTable.Columns.Add(new DataGridViewTextBoxColumn {Name = "message", HeaderText = "رویداد",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 180});
            logSummary = LabelOf("", 9, false);
            logLayout.Controls.Add(logTools, 0, 0);
            logLayout.Controls.Add(logTable, 0, 1);
            logLayout.Controls.Add(logSummary, 0, 2);
            logPage.Controls.Add(logLayout);
            tabs.TabPages.Add(logPage);

            var dashboard = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3 };
            dashboard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
            dashboard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
            dashboard.RowStyles.Add(new RowStyle(SizeType.Absolute, 78));
            dashboard.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            dashboard.RowStyles.Add(new RowStyle(SizeType.Absolute, 92));
            home.Controls.Add(dashboard);
            summary = LabelOf("در انتظار شروع", 16, true);
            dashboard.Controls.Add(Card("وضعیت پخش", summary), 0, 0);
            dashboard.SetColumnSpan(dashboard.GetControlFromPosition(0, 0), 2);
            var tracks = new TableLayoutPanel {Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2};
            tracks.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            tracks.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            audio = TrackBox();
            video = TrackBox();
            tracks.Controls.Add(Card("صدا  /  رادیو", audio), 0, 0);
            tracks.Controls.Add(Card("تصویر  /  OBS", video), 0, 1);
            dashboard.Controls.Add(tracks, 0, 1);
            preview = new PictureBox {Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.FromArgb(18, 34, 41), Margin = new Padding(10)};
            dashboard.Controls.Add(Card("آخرین تصویر تأییدشده", preview), 1, 1);
            network = LabelOf("", 10, false);
            dashboard.Controls.Add(Card("ارسال و بافر", network), 0, 2);
            dashboard.SetColumnSpan(dashboard.GetControlFromPosition(0, 2), 2);

            endpoint = new TextBox {Text = settings.Server, RightToLeft = RightToLeft.No};
            token = new TextBox {Text = settings.Token, UseSystemPasswordChar = true, RightToLeft = RightToLeft.No};
            source = new ComboBox {DropDownStyle = ComboBoxStyle.DropDown};
            source.Items.Add("OBS");
            source.Text = settings.AudioSource;
            encoder = new ComboBox {DropDownStyle = ComboBoxStyle.DropDownList};
            encoder.Items.AddRange(new object[] {"Auto", "libx264"});
            encoder.FormattingEnabled = true;
            encoder.Format += (s, e) => e.Value = EncoderName(Convert.ToString(e.ListItem));
            encoder.SelectedItem = "Auto";
            duration = new ComboBox {DropDownStyle = ComboBoxStyle.DropDownList};
            duration.Items.AddRange(Engine.SegmentOptions.Cast<object>().ToArray());
            duration.SelectedItem = Engine.SegmentOptions.Contains(settings.Seconds) ? settings.Seconds : 5;
            sync = new NumericUpDown {Minimum = -1500, Maximum = 1500, Increment = 10,
                Value = Math.Max(-1500, Math.Min(1500, settings.AudioDelay))};
            launch = new CheckBox {Text = "شروع پخش هنگام اجرای خودکار ویندوز", Checked = settings.AutoStart, AutoSize = true};
            radio = new CheckBox {Text = "رادیو / صدای مستقل", Checked = settings.Radio, AutoSize = true};
            picture = new CheckBox {Text = "پخش ویدئویی", Checked = settings.Video, AutoSize = true};
            save = ButtonOf("ذخیره", 90, async (s, e) => { if (SaveSettings()) await CheckBuffer(); });
            update = ButtonOf("بررسی آپدیت", 130, async (s, e) => await CheckUpdate(true));
            var fields = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 205));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Row(fields, "آدرس HTTPS سرور", endpoint);
            Row(fields, "کلید ارسال", token);
            Row(fields, "ورودی صدا", source);
            Row(fields, "انکودر تصویر", encoder);
            Row(fields, "طول قطعه (ثانیه)", duration);
            Row(fields, "تنظیم سینک صدا (ms)", sync);
            var outputs = new FlowLayoutPanel {Dock = DockStyle.Fill, WrapContents = false};
            outputs.Controls.AddRange(new Control[] {radio, picture});
            Row(fields, "خروجی‌ها", outputs);
            Row(fields, "اجرای خودکار", launch);
            var obs = new TextBox {ReadOnly = true, RightToLeft = RightToLeft.No, Text = Engine.Obs};
            Row(fields, "مقصد OBS · Stream / Custom", obs);
            var actions = new FlowLayoutPanel {Dock = DockStyle.Fill, WrapContents = false};
            actions.Controls.AddRange(new Control[] {save, update,
                ButtonOf("مرکز کنترل", 116, (s, e) => Open("control")),
                ButtonOf("گزارش", 80, (s, e) => Process.Start("explorer.exe", Engine.Quote(Settings.Folder)))});
            Row(fields, "نسخه " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3), actions, 50);
            var tools = new FlowLayoutPanel {Dock = DockStyle.Fill, WrapContents = false};
            tools.Controls.AddRange(new Control[] {
                ButtonOf("تست اتصال و ورودی", 170, async (s, e) => await TestInputs()),
                ButtonOf("بازگشت نسخه", 130, (s, e) => Rollback())});
            Row(fields, "عیب‌یابی", tools, 50);
            options.Controls.Add(fields);
            banner = LabelOf("", 10, false);
            banner.ForeColor = muted;
            var footer = new TableLayoutPanel {Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2};
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            issue = LabelOf("", 10, true);
            issue.ForeColor = danger;
            footer.Controls.Add(issue, 0, 0);
            footer.Controls.Add(banner, 0, 1);
            layout.Controls.Add(footer, 0, 2);

            var menu = new ContextMenuStrip();
            menu.Items.Add("نمایش برنامه", null, (s, e) => RestoreWindow());
            menu.Items.Add("شروع", null, async (s, e) => await StartStream());
            menu.Items.Add("مکث", null, async (s, e) => await StopStream(true));
            menu.Items.Add("توقف", null, async (s, e) => await StopStream(false));
            menu.Items.Add("خروج", null, (s, e) => Exit());
            tray.Icon = stopIcon;
            tray.Text = "ZRMM Studio - Stopped";
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += (s, e) => RestoreWindow();
            tray.Visible = true;
            Resize += (s, e) => { if (WindowState == FormWindowState.Minimized) Hide(); };
            KeyDown += (s, e) => { if (e.KeyCode == Keys.F11 || (full && e.KeyCode == Keys.Escape)) Fullscreen(); };
            Shown += async (s, e) => await Initialize();
            timer.Tick += async (s, e) =>
            {
                if (this.activate.WaitOne(0)) RestoreWindow();
                PaintStatus();
                await PollRemote();
            };
            timer.Start();
            PaintStatus();
        }

        private Label LabelOf(string value, float size, bool bold)
        {
            return new Label {Text = value, Dock = DockStyle.Fill, ForeColor = ink, AutoEllipsis = true,
                Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
                TextAlign = ContentAlignment.MiddleRight};
        }

        private Button ButtonOf(string name, int width, EventHandler handler)
        {
            var button = new Button {Text = name, Width = width, Height = 36, ForeColor = Color.White,
                BackColor = navy, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand};
            button.FlatAppearance.BorderSize = 0;
            button.Click += handler;
            return button;
        }

        private Panel Card(string title, Control content)
        {
            var panel = new StudioCard { Dock = DockStyle.Fill, BackColor = Color.White, Margin = new Padding(7),
                Padding = new Padding(16, 8, 16, 8) };
            var heading = LabelOf(title, 10, true);
            heading.Dock = DockStyle.Top;
            heading.Height = 24;
            heading.ForeColor = muted;
            panel.Controls.Add(content);
            panel.Controls.Add(heading);
            return panel;
        }

        private RichTextBox TrackBox()
        {
            return new RichTextBox {Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None,
                BackColor = Color.White, Font = new Font("Segoe UI", 10), TabStop = false,
                ScrollBars = RichTextBoxScrollBars.None, DetectUrls = false, RightToLeft = RightToLeft.Yes};
        }

        private static string EncoderName(string value)
        {
            switch (value) {
                case "Auto": return "انتخاب خودکار GPU / CPU";
                case "h264_nvenc": return "کارت گرافیک NVIDIA";
                case "h264_qsv": return "گرافیک Intel Quick Sync";
                case "h264_amf": return "کارت گرافیک AMD";
                default: return "پردازندهٔ اصلی CPU";
            }
        }

        private void PaintTrack(RichTextBox box, Track track, string extra)
        {
            string text = "ضبط " + track.Recording + "  ·  ارسال " + track.Sending +
                "\nصف " + track.Pending + " قطعه  ·  قدیمی‌ترین " + track.Oldest + " ثانیه" +
                "\nآخرین تأیید " + (track.LastAck.HasValue ? track.LastAck.Value.ToString("HH:mm:ss") : "—") +
                "  ·  منقضی " + track.Expired + "\n" + extra +
                (track.Error == null ? "" : "\n" + track.Error);
            if (box.Text == text) return;
            box.Text = text;
            box.SelectAll();
            box.SelectionColor = ink;
            bool[] red = {track.Error != null || track.State == "priority_audio", QueueAlert(track), false, false};
            string[] lines = box.Lines;
            int offset = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                box.Select(offset, lines[i].Length);
                if (i < red.Length && red[i] || i == lines.Length - 1 && track.Error != null) box.SelectionColor = danger;
                offset += lines[i].Length + 1;
            }
            box.Select(0, 0);
        }

        private bool QueueAlert(Track track)
        {
            return track.Active && (track.Pending >= 3 || track.Oldest >= settings.Seconds * 3);
        }

        private async Task PollRemote()
        {
            if (!detected || polling || closing || settings.Token.Length == 0 || (DateTime.UtcNow - lastPoll).TotalSeconds < 4) return;
            polling = true;
            lastPoll = DateTime.UtcNow;
            try
            {
                RemoteCommand command = await engine.PollCommand();
                lastRemoteFailure = "";
                if (command == null) return;
                var applied = RemoteCommand.Load();
                if (applied != null && applied.id == command.id) { await engine.AcknowledgeCommand(applied); return; }
                engine.Log("فرمان تحت وب: " + command.action, "info", "remote");
                if (command.action == "start") await StartStream();
                else await StopStream(command.action == "pause");
                command.ok = command.action == "start" ? engine.Running : !engine.Busy;
                command.message = command.ok ? (command.action == "start" ? "ارسال در ویندوز شروع شد." : "ارسال در ویندوز متوقف شد.") :
                    engine.GeneralError ?? "فرمان در برنامه اجرا نشد.";
                command.Save();
                await engine.AcknowledgeCommand(command);
            }
            catch (Exception error)
            {
                engine.ServerOnline = false;
                if (!closing && lastRemoteFailure != error.Message)
                {
                    lastRemoteFailure = error.Message;
                    engine.Log("کنترل تحت وب: " + error.Message, "warning", "remote");
                }
            }
            finally { polling = false; }
        }

        private void Row(TableLayoutPanel table, string title, Control input, int height = 38)
        {
            int row = table.RowCount++;
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            table.Controls.Add(LabelOf(title, 10, true), 0, row);
            input.Dock = DockStyle.Fill;
            table.Controls.Add(input, 1, row);
        }

        private async Task Initialize()
        {
            if (trayOnly) Hide();
            banner.Text = "در حال بررسی انکودرها و ورودی‌های صدا…";
            Task buffer = CheckBuffer();
            try
            {
                var devices = Task.Run(() => Engine.AudioDevices());
                var codecs = Task.Run(() => Engine.Encoders());
                foreach (var name in await devices) source.Items.Add(name);
                gpu.AddRange(await codecs);
                engine.Log("ورودی‌های صدا: " + String.Join(" | ", source.Items.Cast<object>()));
                engine.Log("انکودرهای سخت‌افزاری تأییدشده: " + (gpu.Count == 0 ? "CPU" : String.Join(", ", gpu)));
                foreach (var name in gpu) encoder.Items.Add(name);
                encoder.SelectedItem = encoder.Items.Contains(settings.Encoder) ? settings.Encoder : "Auto";
                if (settings.Video || settings.AudioSource == "OBS") engine.PrepareReceiver();
                await buffer;
                detected = true;
                if (trayOnly && settings.AutoStart && settings.Token.Length != 0) await StartStream();
                await CheckUpdate(false);
            }
            catch (Exception error)
            { banner.Text = error.Message; engine.GeneralError = error.Message; engine.Log(error.ToString(), "error", "startup"); }
        }

        private async Task CheckBuffer()
        {
            try
            {
                await engine.RefreshBuffer();
                banner.Text = "بافر سرور دریافت شد.";
            }
            catch (Exception error)
            {
                banner.Text = "تنظیم بافر هنوز از سرور تأیید نشده است. آخرین مقدار معتبر فعال است.";
                engine.Log("دریافت تنظیمات سرور: " + error.Message, "error", "server");
            }
        }

        private bool SaveSettings()
        {
            if (engine.Busy)
            {
                banner.Text = "برای تغییر تنظیمات ابتدا پخش را متوقف کنید.";
                return false;
            }
            try
            {
                Uri validated;
                if (!Uri.TryCreate(endpoint.Text.Trim(), UriKind.Absolute, out validated) ||
                    (validated.Scheme != "https" && !(validated.IsLoopback && validated.Scheme == "http")))
                    throw new InvalidOperationException("آدرس سرور باید HTTPS باشد.");
                settings.Server = endpoint.Text.Trim();
                settings.Token = token.Text.Trim();
                settings.AudioSource = source.Text.Trim();
                settings.Encoder = Convert.ToString(encoder.SelectedItem);
                settings.Seconds = Convert.ToInt32(duration.SelectedItem);
                settings.AudioDelay = (int)sync.Value;
                settings.AutoStart = launch.Checked;
                settings.Radio = radio.Checked;
                settings.Video = picture.Checked;
                settings.Save();
                banner.Text = "تنظیمات ذخیره شد.";
                engine.Log("تنظیمات ذخیره شد؛ صدا=" + settings.AudioSource + "؛ تصویر=" + settings.Video +
                    "؛ انکودر=" + settings.Encoder + "؛ طول قطعه=" + settings.Seconds);
                return true;
            }
            catch (Exception error) { banner.Text = error.Message; engine.Log(error.Message, "error", "settings"); return false; }
        }

        private Task StartStream()
        {
            if (!detected || engine.Busy) return Task.FromResult(0);
            if (!SaveSettings()) return Task.FromResult(0);
            try { engine.Start(gpu); tabs.SelectedIndex = 0; }
            catch (Exception error)
            { engine.GeneralError = error.Message; banner.Text = error.Message; engine.Log(error.Message, "error", "start"); }
            PaintStatus();
            return Task.FromResult(0);
        }

        private async Task StopStream(bool hold)
        {
            if (stopInProgress) return;
            stopInProgress = true;
            PaintStatus();
            try { await engine.Stop(hold); }
            finally { stopInProgress = false; PaintStatus(); }
        }

        private void PaintStatus()
        {
            PaintLogs();
            bool running = engine.Running;
            var causes = new List<string>();
            if (engine.GeneralError != null) causes.Add(engine.GeneralError);
            else if (detected && settings.Token.Length > 0 && !engine.ServerOnline) causes.Add("ارتباط با سرور برقرار نیست.");
            if (running)
            {
                if (engine.Audio.Error != null) causes.Add(FriendlyError(engine.Audio));
                if (engine.Video.Error != null) causes.Add(FriendlyError(engine.Video));
                if (QueueAlert(engine.Audio)) causes.Add("صف صدا در حال افزایش است.");
                if (QueueAlert(engine.Video)) causes.Add("صف تصویر در حال افزایش است.");
                if (engine.Video.State == "priority_audio") causes.Add("ارسال تصویر برای تخلیهٔ صف صدا مکث شده است.");
            }
            bool failure = causes.Count > 0;
            BackColor = failure ? blush : mint;
            tabs.TabPages[0].BackColor = BackColor;
            summary.Text = running ? "پخش فعال" : engine.Paused ? "پخش در مکث" : "پخش متوقف";
            summary.ForeColor = running ? success : danger;
            issue.Text = failure ? String.Join(" · ", causes) : "سرویس آماده است";
            issue.ForeColor = failure ? danger : success;
            string cause = failure ? causes[0] : "";
            if (failure && (!previousFailure || cause != lastIssue && (DateTime.UtcNow - lastNotification).TotalSeconds > 30))
            {
                tray.ShowBalloonTip(7000, "اختلال در ZRMM Studio", cause.Length > 240 ? cause.Substring(0, 240) : cause, ToolTipIcon.Error);
                lastNotification = DateTime.UtcNow;
            }
            previousFailure = failure;
            lastIssue = cause;
            if (engine.GeneralError != null) banner.Text = engine.GeneralError;
            PaintTrack(audio, engine.Audio, "ورودی " + settings.AudioSource + " · سطح " + engine.AudioPeak);
            PaintTrack(video, engine.Video, engine.Quality + " · " + EncoderName(engine.Encoder) + "\n" + engine.QualityReason);
            network.Text = (engine.ServerOnline ? "ارتباط با سرور برقرار است" : "ارتباط با سرور برقرار نیست") +
                " · بافر " + settings.Buffer + " ثانیه\nسرعت ارسال اخیر صدا " + Rate(engine.AudioKbps) +
                " · تصویر " + Rate(engine.UploadKbps) + " · زمان تأیید " + engine.ResponseMs + " میلی‌ثانیه";
            network.ForeColor = engine.ServerOnline ? ink : danger;
            start.Enabled = detected && !engine.Busy && !stopInProgress;
            pause.Enabled = running && !stopInProgress;
            stop.Enabled = (running || engine.Paused) && !stopInProgress;
            save.Enabled = !engine.Busy;
            Icon status = failure ? errorIcon : running ? playIcon : engine.Paused ? pauseIcon : stopIcon;
            if (tray.Icon != status) tray.Icon = status;
            tray.Text = "ZRMM Studio - " + (failure ? "Error" : running ? "Play" : engine.Paused ? "Pause" : "Stop");
            var file = new FileInfo(engine.PreviewFile);
            if (file.Exists)
            {
                string stamp = file.LastWriteTimeUtc.Ticks.ToString();
                if (stamp != previewStamp)
                {
                    try
                    {
                        using (var input = new MemoryStream(File.ReadAllBytes(file.FullName)))
                        using (var image = Image.FromStream(input))
                        {
                            var old = preview.Image;
                            preview.Image = new Bitmap(image);
                            if (old != null) old.Dispose();
                        }
                        previewStamp = stamp;
                    }
                    catch (Exception) { }
                }
            }
        }

        private void PaintLogs()
        {
            logSummary.Text = "۲۰۰۰ رویداد اخیر · ۵۰۰ خطای جداگانه · خطاهای منتظر ارسال " + engine.Logs.PendingCount +
                "\n" + engine.ReportState + (engine.Logs.StorageError == null ? "" : " · خطای ذخیرهٔ لاگ " + engine.Logs.StorageError);
            int revision = engine.Logs.Revision;
            if (revision == logRevision) return;
            int scroll = logTable.FirstDisplayedScrollingRowIndex;
            logTable.SuspendLayout();
            logTable.Rows.Clear();
            foreach (var entry in logFilter.SelectedIndex == 1 ? engine.Logs.Errors() : engine.Logs.Snapshot())
            {
                if (logFilter.SelectedIndex == 1 && entry.level != "error") continue;
                if (logFilter.SelectedIndex == 2 && entry.level != "warning") continue;
                DateTime date;
                string time = DateTime.TryParse(entry.time, null, System.Globalization.DateTimeStyles.RoundtripKind, out date)
                    ? date.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : entry.time;
                string level = entry.level == "error" ? "خطا" : entry.level == "warning" ? "هشدار" : "رویداد";
                int row = logTable.Rows.Add(time, level, entry.source, entry.message);
                if (entry.level == "error") logTable.Rows[row].DefaultCellStyle.BackColor = blush;
                else if (entry.level == "warning") logTable.Rows[row].DefaultCellStyle.BackColor = Color.FromArgb(255, 245, 215);
            }
            if (scroll > 0 && logTable.Rows.Count > scroll) logTable.FirstDisplayedScrollingRowIndex = scroll;
            logTable.ResumeLayout();
            logRevision = revision;
        }

        private void ExportLogs()
        {
            using (var picker = new SaveFileDialog {Filter = "Text files (*.txt)|*.txt",
                FileName = "ZRMM-Studio-logs-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt"})
            {
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    File.WriteAllLines(picker.FileName, engine.Logs.Snapshot().Select(entry => entry.ToString()),
                        new System.Text.UTF8Encoding(true));
                }
                catch (Exception error) { banner.Text = error.Message; }
            }
        }

        private void Fullscreen()
        {
            if (!full)
            {
                beforeFull = WindowState;
                windowBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                WindowState = FormWindowState.Normal;
                FormBorderStyle = FormBorderStyle.None;
                Bounds = Screen.FromControl(this).Bounds;
            }
            else
            {
                FormBorderStyle = FormBorderStyle.Sizable;
                Bounds = windowBounds;
                WindowState = beforeFull;
            }
            full = !full;
        }

        private void RestoreWindow()
        { Show(); WindowState = FormWindowState.Normal; Activate(); }

        private void Open(string route)
        {
            try { Process.Start(engine.Url(route).AbsoluteUri); }
            catch (Exception error) { banner.Text = error.Message; }
        }

        private async Task TestInputs()
        {
            banner.Text = "در حال بررسی سرور، ورودی و فضای دیسک…";
            try
            {
                if (engine.Busy) { banner.Text = "تست ورودی را قبل از شروع پخش اجرا کنید."; return; }
                if (!SaveSettings()) return;
                await engine.RefreshBuffer();
                string input = settings.AudioSource == "OBS" ? Engine.Obs : "audio=" + settings.AudioSource;
                string args = settings.AudioSource == "OBS" ? "-rw_timeout 3500000 -i " + input :
                    "-f dshow -i " + Engine.Quote(input);
                string probe = await Task.Run(() =>
                {
                    bool success;
                    string detail = Engine.ToolOutput("-hide_banner -loglevel error " + args + " -map 0:a:0 -t 1 -f null -", 5500, out success);
                    engine.Log("تست ورودی صدا: " + (success ? "موفق" : detail), success ? "info" : "error", "audio");
                    var audioState = success ? "صدا آماده" : "صدا در دسترس نیست";
                    if (!settings.Video) return audioState;
                    detail = Engine.ToolOutput("-hide_banner -loglevel error -rw_timeout 3500000 -i " + Engine.Obs +
                        " -map 0:v:0 -frames:v 1 -f null -", 5500, out success);
                    engine.Log("تست ورودی تصویر: " + (success ? "موفق" : detail), success ? "info" : "error", "video");
                    return audioState + (success ? " · تصویر OBS آماده" : " · تصویر OBS در دسترس نیست");
                });
                var disk = new DriveInfo(Path.GetPathRoot(Settings.Folder));
                banner.Text = "سرور متصل · " + probe + " · فضای آزاد " +
                    (disk.AvailableFreeSpace / 1073741824.0).ToString("0.0") + " GB";
                if (settings.Token.Length != 0)
                    banner.Text += " · تست آپلود " + await engine.Probe() + " kbps";
            }
            catch (Exception error)
            { banner.Text = "تست: " + error.Message; engine.Log(error.ToString(), "error", "test"); }
        }

        private void Rollback()
        {
            if (engine.Busy) { banner.Text = "بعد از پایان پخش نسخه را عوض کنید."; return; }
            string installer = Path.Combine(Directory.GetParent(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\')).FullName,
                "ZRMM-Studio-Setup.exe");
            try { Process.Start(installer, "--rollback"); Exit(); }
            catch (Exception error) { banner.Text = error.Message; }
        }

        private async Task CheckUpdate(bool interactive)
        {
            update.Enabled = false;
            try
            {
                var release = await Updates.Check();
                if (release == null)
                {
                    if (interactive) banner.Text = "آخرین نسخه نصب است.";
                    return;
                }
                if (engine.Busy) { banner.Text = "نصب آپدیت بعد از پایان پخش امکان‌پذیر است."; return; }
                banner.Text = "در حال دریافت و بررسی امضای آپدیت…";
                string installer = await Updates.Download(release, settings.Token);
                if (engine.Busy) { banner.Text = "آپدیت دریافت شد. بعد از پایان پخش آن را نصب کنید."; return; }
                Process.Start(installer, "--update");
                Exit();
            }
            catch (Exception error)
            { if (interactive) banner.Text = "آپدیت: " + error.Message; engine.Log(error.Message, "error", "update"); }
            finally { update.Enabled = true; }
        }

        private static Icon StatusIcon(string state, Color color)
        {
            using (var bitmap = new Bitmap(32, 32))
            using (var graphics = Graphics.FromImage(bitmap))
            using (var background = new SolidBrush(color))
            {
                graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var brand = LoadAppIcon()) graphics.DrawIcon(brand, new Rectangle(0, 0, 32, 32));
                graphics.FillEllipse(background, 14, 14, 18, 18);
                graphics.ScaleTransform(0.55f, 0.55f);
                graphics.TranslateTransform(27, 27);
                if (state == "play") graphics.FillPolygon(Brushes.White,
                    new[] {new Point(12, 8), new Point(24, 16), new Point(12, 24)});
                else if (state == "pause")
                { graphics.FillRectangle(Brushes.White, 10, 9, 4, 14); graphics.FillRectangle(Brushes.White, 18, 9, 4, 14); }
                else graphics.FillRectangle(Brushes.White, 10, 10, 12, 12);
                IntPtr handle = bitmap.GetHicon();
                using (var icon = Icon.FromHandle(handle))
                {
                    var copy = (Icon)icon.Clone();
                    DestroyIcon(handle);
                    return copy;
                }
            }
        }

        private static string Rate(int kbps)
        { return kbps > 0 ? (kbps / 1000.0).ToString("0.00") + " مگابیت‌برثانیه" : "در انتظار ارسال"; }

        private static string FriendlyError(Track track)
        {
            string name = track.Name == "audio" ? "صدا" : "تصویر";
            if (track.CaptureError != null) return "دریافت یا فشرده‌سازی " + name + " متوقف شده است؛ جزئیات در گزارش‌هاست.";
            if ((track.UploadError ?? "").Contains("401")) return "کلید اتصال پذیرفته نشد؛ تنظیمات را بررسی کنید.";
            return "ارسال " + name + " به سرور دچار خطا شده است.";
        }

        private static Icon LoadAppIcon()
        {
            using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("StudioIcon.ico"))
            using (var icon = new Icon(source, new Size(64, 64))) return (Icon)icon.Clone();
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);

        private void Exit() { closing = true; Close(); }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!closing && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            timer.Stop();
            engine.Shutdown();
            tray.Visible = false;
            tray.Dispose();
            playIcon.Dispose();
            pauseIcon.Dispose();
            stopIcon.Dispose();
            errorIcon.Dispose();
            appIcon.Dispose();
            base.OnFormClosing(e);
        }
    }

    internal sealed class StudioCard : Panel
    {
        public StudioCard() { DoubleBuffered = true; }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(Color.FromArgb(205, 219, 226)))
                e.Graphics.DrawRectangle(pen, 0, 0, Math.Max(0, Width - 1), Math.Max(0, Height - 1));
            using (var brush = new SolidBrush(Color.FromArgb(34, 157, 130)))
                e.Graphics.FillRectangle(brush, Math.Max(0, Width - 4), 0, 4, Height);
        }
    }
}

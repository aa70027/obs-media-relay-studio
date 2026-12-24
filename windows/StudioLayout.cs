using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace Zrmm
{
    internal sealed partial class StudioForm
    {
        private readonly TabControl settingsTabs;
        private readonly StatusTile receiverTile, inputTile, websocketTile, serverTile, audioTile, videoTile;
        private readonly Label recentEvents, bufferInfo, previewEmpty;
        private readonly TextBox ingestPreview;
        private readonly FlowLayoutPanel settingsActions;
        private volatile string controlWarning;
        private bool controllingObs;
        private CancellationTokenSource controlRun;

        public StudioForm(bool trayOnly, EventWaitHandle activate)
        {
            this.trayOnly = trayOnly; this.activate = activate;
            I18n.Current = settings.Language;
            engine = new Engine(settings) {ReadObsStreamStatus = () => obsClient.StreamStatus};
            playIcon = StatusIcon("play", success); pauseIcon = StatusIcon("pause", Color.DarkGoldenrod);
            stopIcon = StatusIcon("stop", navy); errorIcon = StatusIcon("stop", danger); appIcon = LoadAppIcon();
            Text = "ZRMM Studio"; Icon = appIcon; Font = new Font("Segoe UI", 10);
            ForeColor = ink; BackColor = Color.FromArgb(239, 244, 249);
            MinimumSize = new Size(1000, 680);
            var area = Screen.PrimaryScreen.WorkingArea;
            Size = new Size(Math.Min(1280, area.Width - 36), Math.Min(850, area.Height - 36));
            StartPosition = FormStartPosition.CenterScreen;
            RightToLeft = RightToLeft.Yes; RightToLeftLayout = true; KeyPreview = true;

            var shell = new TableLayoutPanel {Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4, Padding = new Padding(0)};
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190)); shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 76)); shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 42)); shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
            Controls.Add(shell);
            var sidebar = new Panel {Dock = DockStyle.Fill, BackColor = navy, Margin = new Padding(0), Padding = new Padding(12)};
            shell.Controls.Add(sidebar, 0, 0); shell.SetRowSpan(sidebar, 4);
            var identity = new Label {Text = "ZRMM\nSTUDIO", ForeColor = Color.White, Font = new Font("Segoe UI", 24, FontStyle.Bold),
                Dock = DockStyle.Top, Height = 108, TextAlign = ContentAlignment.MiddleCenter, RightToLeft = RightToLeft.No};
            var navigation = new FlowLayoutPanel {Dock = DockStyle.Top, Height = 292, FlowDirection = FlowDirection.TopDown, WrapContents = false};
            sidebar.Controls.Add(navigation); sidebar.Controls.Add(identity);
            var credit = new LinkLabel {Text = "Amir Rahimi\ngithub.com/aa70027\nv" + Assembly.GetExecutingAssembly().GetName().Version.ToString(3),
                Dock = DockStyle.Bottom, Height = 84, LinkColor = Color.FromArgb(184, 222, 239), ForeColor = Color.White,
                RightToLeft = RightToLeft.No, TextAlign = ContentAlignment.MiddleCenter};
            credit.LinkClicked += (s, e) => Process.Start("https://github.com/aa70027"); sidebar.Controls.Add(credit);

            var header = new Panel {Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(22, 12, 22, 12), Margin = new Padding(0)};
            var title = LabelOf(I18n.T("مرکز پخش زنده"), 22, true); title.Dock = DockStyle.Fill;
            summary = LabelOf(I18n.T("پخش متوقف"), 14, true); summary.Dock = DockStyle.Right; summary.Width = 210;
            header.Controls.Add(title); header.Controls.Add(summary); shell.Controls.Add(header, 1, 0);
            tabs = HiddenTabs(); shell.Controls.Add(tabs, 1, 1);
            var home = new TabPage(I18n.T("داشبورد")) {Padding = new Padding(12), BackColor = BackColor};
            var options = new TabPage(I18n.T("تنظیمات")) {Padding = new Padding(8), BackColor = Color.White};
            var logPage = new TabPage(I18n.T("گزارش‌ها")) {Padding = new Padding(12), BackColor = Color.White};
            var sourcePage = new TabPage(I18n.T("سورس‌های تصویر")) {Padding = new Padding(12), BackColor = Color.White};
            tabs.TabPages.AddRange(new[] {home, options, logPage, sourcePage, new TabPage(I18n.T("دوربین‌های عکس")) {Padding = new Padding(12), BackColor = Color.White}});
            string[] navTitles = {I18n.T("داشبورد"), I18n.T("تنظیمات"), I18n.T("گزارش‌ها"), I18n.T("سورس‌های تصویر"), I18n.T("دوربین‌های عکس")};
            for (int i = 0; i < navTitles.Length; i++)
            {
                int index = i; var button = NavigationButton(navTitles[i], 156);
                button.BackColor = i == 0 ? Color.FromArgb(43, 101, 125) : navy;
                button.Click += (s, e) => { if (index == 1 && settings.ManagedByServer) { CanEditManagedSettings(); settingsTabs.SelectedIndex = 0; } tabs.SelectedIndex = index; logRevision = -1; foreach (Button item in navigation.Controls) item.BackColor = item == button ? Color.FromArgb(43, 101, 125) : navy; };
                navigation.Controls.Add(button);
            }
            tabs.SelectedIndexChanged += (s, e) => { for (int i = 0; i < navigation.Controls.Count; i++) navigation.Controls[i].BackColor = i == tabs.SelectedIndex ? Color.FromArgb(43, 101, 125) : navy; PaintStatus(); };

            var dashboard = new TableLayoutPanel {Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3};
            dashboard.RowStyles.Add(new RowStyle(SizeType.Absolute, 224)); dashboard.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            dashboard.RowStyles.Add(new RowStyle(SizeType.Absolute, 83)); home.Controls.Add(dashboard);
            var tiles = new TableLayoutPanel {Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2};
            for (int i = 0; i < 3; i++) tiles.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.333f));
            for (int i = 0; i < 2; i++) tiles.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            receiverTile = new StatusTile(I18n.T("گیرندهٔ RTMP")); inputTile = new StatusTile(I18n.T("دریافت تصویر"));
            websocketTile = new StatusTile(I18n.T("کنترل WebSocket")); serverTile = new StatusTile(I18n.T("اتصال به سرور ارسال"));
            audioTile = new StatusTile(I18n.T("ارسال صدا")); videoTile = new StatusTile(I18n.T("ارسال تصویر"));
            tiles.Controls.Add(receiverTile, 0, 0); tiles.Controls.Add(inputTile, 1, 0); tiles.Controls.Add(websocketTile, 2, 0);
            tiles.Controls.Add(serverTile, 0, 1); tiles.Controls.Add(audioTile, 1, 1); tiles.Controls.Add(videoTile, 2, 1);
            obsStatus = websocketTile.StateLabel;
            dashboard.Controls.Add(tiles, 0, 0);
            var media = new TableLayoutPanel {Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1};
            media.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48)); media.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));
            var previewHost = new Panel {Dock = DockStyle.Fill, BackColor = Color.FromArgb(19, 34, 48)};
            preview = new PictureBox {Dock = DockStyle.Fill, BackColor = previewHost.BackColor, SizeMode = PictureBoxSizeMode.Zoom};
            previewEmpty = new Label {Text = I18n.T("هنوز تصویری برای پیش‌نمایش دریافت نشده است."), ForeColor = Color.FromArgb(168, 189, 205),
                Dock = DockStyle.Bottom, Height = 30, TextAlign = ContentAlignment.MiddleCenter};
            previewHost.Controls.Add(preview); previewHost.Controls.Add(previewEmpty);
            media.Controls.Add(Card(I18n.T("پیش‌نمایش سورس تصویر"), previewHost), 0, 0);
            var details = new TabControl {Dock = DockStyle.Fill};
            audio = TrackBox(); video = TrackBox();
            var audioDetails = new TabPage(I18n.T("صدا")) {Padding = new Padding(10)};
            var videoDetails = new TabPage(I18n.T("تصویر")) {Padding = new Padding(10)};
            audioDetails.Controls.Add(audio); videoDetails.Controls.Add(video); details.TabPages.AddRange(new[] {audioDetails, videoDetails});
            media.Controls.Add(Card(I18n.T("جزئیات ضبط و صف ارسال"), details), 1, 0);
            dashboard.Controls.Add(media, 0, 1);
            recentEvents = LabelOf("", 9, false);
            network = LabelOf("", 9, false);
            var activity = new TableLayoutPanel {Dock = DockStyle.Fill, ColumnCount = 2};
            activity.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55)); activity.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
            activity.Controls.Add(recentEvents, 0, 0); activity.Controls.Add(network, 1, 0);
            dashboard.Controls.Add(Card(I18n.T("رویدادهای زنده و وضعیت اینترنت"), activity), 0, 2);

            // A fixed footer belongs to the settings page, outside every scrolling category.
            var settingsRoot = new TableLayoutPanel {Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2};
            settingsRoot.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); settingsRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 65));
            var settingsBody = new TableLayoutPanel {Dock = DockStyle.Fill, ColumnCount = 2};
            settingsBody.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 158)); settingsBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var categories = new FlowLayoutPanel {Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
                AutoScroll = true, BackColor = Color.FromArgb(242, 246, 250), Padding = new Padding(5, 10, 5, 0)};
            settingsTabs = HiddenTabs();
            categories.ClientSizeChanged += (s, e) => { foreach (Control item in categories.Controls) item.Width = Math.Max(95, categories.ClientSize.Width - categories.Padding.Horizontal - item.Margin.Horizontal - 2); };
            settingsTabs.SelectedIndexChanged += (s, e) => { for (int i = 0; i < categories.Controls.Count; i++) categories.Controls[i].BackColor = i == settingsTabs.SelectedIndex ? Color.FromArgb(34, 112, 149) : Color.FromArgb(49, 73, 96); };
            settingsBody.Controls.Add(categories, 0, 0); settingsBody.Controls.Add(settingsTabs, 1, 0);
            settingsRoot.Controls.Add(settingsBody, 0, 0); options.Controls.Add(settingsRoot);
            var connectionFields = SettingsCategory(categories, I18n.T("سرور و اتصال"));
            var audioFields = SettingsCategory(categories, I18n.T("صدا و ورودی‌ها"));
            var videoFields = SettingsCategory(categories, I18n.T("تصویر و کیفیت"));
            var receiverFields = SettingsCategory(categories, I18n.T("دریافت از OBS"));
            var websocketFields = SettingsCategory(categories, I18n.T("کنترل اختیاری OBS"));
            var preferences = SettingsCategory(categories, I18n.T("برنامه و اعلان‌ها"));
            var updateFields = SettingsCategory(categories, I18n.T("به‌روزرسانی"));

            endpoint = Input(settings.Server); token = Input(settings.Token, true);
            Row(connectionFields, I18n.T("آدرس HTTPS سرور"), endpoint); Row(connectionFields, I18n.T("کلید ارسال"), token);
            duration = new ComboBox {DropDownStyle = ComboBoxStyle.DropDownList}; duration.Items.AddRange(Engine.SegmentOptions.Cast<object>().ToArray());
            duration.SelectedItem = Engine.SegmentOptions.Contains(settings.Seconds) ? settings.Seconds : 5;
            Row(connectionFields, I18n.T("طول قطعه (ثانیه)"), duration);
            bufferInfo = LabelOf("", 10, false); Row(connectionFields, I18n.T("بافر پخش"), bufferInfo);
            radio = new CheckBox {Text = I18n.T("ارسال صدا"), Checked = settings.Radio, AutoSize = true};
            picture = new CheckBox {Text = I18n.T("ارسال تصویر"), Checked = settings.Video, AutoSize = true};
            Row(audioFields, I18n.T("کانال صدا"), radio);
            source = new ComboBox {DropDownStyle = ComboBoxStyle.DropDown}; source.Items.Add("OBS"); source.Text = settings.AudioSource;
            Row(audioFields, I18n.T("ورودی صدا"), source);
            sync = new NumericUpDown {Minimum = -1500, Maximum = 1500, Increment = 10, Value = Math.Max(-1500, Math.Min(1500, settings.AudioDelay))};
            Row(audioFields, I18n.T("تنظیم سینک صدا (ms)"), sync);
            SettingsHelp(audioFields, I18n.T("برای ادامهٔ صدا هنگام خطای OBS، کارت صدا یا میکروفون مستقل را انتخاب کنید. صدای انتخاب‌شده از OBS به دریافت صدای OBS نیاز دارد."));
            audioPriority = new CheckBox {Text = I18n.T("توقف آپلود تصویر برای اولویت صدا"), Checked = settings.AudioPriorityEnabled, AutoSize = true};
            pauseVideoQueue = new NumericUpDown {Minimum = 1, Maximum = 10000, Value = Math.Max(1, Math.Min(10000, settings.AudioPauseVideoQueue))};
            resumeVideoQueue = new NumericUpDown {Minimum = 0, Maximum = 9999, Value = Math.Max(0, Math.Min(9999, settings.AudioResumeVideoQueue))};
            Row(audioFields, I18n.T("اولویت ارسال صدا"), audioPriority, 45);
            Row(audioFields, I18n.T("توقف تصویر با این تعداد قطعهٔ صدا"), pauseVideoQueue, 48);
            Row(audioFields, I18n.T("شروع مجدد تصویر با حداکثر این تعداد"), resumeVideoQueue, 48);
            audioPriority.CheckedChanged += (s, e) => { pauseVideoQueue.Enabled = resumeVideoQueue.Enabled = audioPriority.Checked; };
            pauseVideoQueue.Enabled = resumeVideoQueue.Enabled = audioPriority.Checked;
            Row(videoFields, I18n.T("کانال تصویر"), picture);
            encoder = Choice(new[] {"Auto", "libx264"}, "Auto"); encoder.Format += (s, e) => e.Value = EncoderName(Convert.ToString(e.ListItem));
            Row(videoFields, I18n.T("انکودر تصویر"), encoder);
            qualityMode = Choice(new[] {"Auto", "Auto1080", "360p", "480p", "720p", "1080p", "Original"}, settings.VideoQuality);
            qualityMode.Format += (s, e) => e.Value = Convert.ToString(e.ListItem) == "Auto" ? I18n.T("خودکار تا 720p") : Convert.ToString(e.ListItem) == "Auto1080" ? I18n.T("خودکار تا 1080p") : Convert.ToString(e.ListItem) == "Original" ? I18n.T("بدون تغییر") : e.ListItem;
            Row(videoFields, I18n.T("کیفیت تصویر"), qualityMode);
            videoRetention = new NumericUpDown {Minimum = 0, Maximum = 3600, Value = Math.Max(0, Math.Min(3600, settings.VideoRetentionSeconds))};
            Row(videoFields, I18n.T("نگهداری تصویر پس از بافر (ثانیه)"), videoRetention, 48);
            SettingsHelp(videoFields, I18n.T("این زمان به بافر سرور اضافه می‌شود تا مهلت نگهداری تصویر در صف تعیین شود. سرور قطعه‌های مربوط به زمان پخش گذشته را کنار می‌گذارد."));
            SettingsHelp(videoFields, I18n.T("بدون تغییر: حفظ ویدئوی فشردهٔ OBS. فاصلهٔ فریم کلیدی OBS را ۱ ثانیه بگذارید. سایر کیفیت‌ها ثابت‌اند؛ Auto کیفیت را تطبیق می‌دهد."));
            manageReceiver = new CheckBox {Text = I18n.T("مدیریت گیرندهٔ محلی"), Checked = settings.ManageReceiver, AutoSize = true};
            receiverPort = Number(settings.ReceiverPort); obsPath = Input(settings.ObsPath); ingest = Input(settings.IngestUrl);
            ingestPreview = Input(settings.InputUrl); ingestPreview.ReadOnly = true;
            Row(receiverFields, I18n.T("گیرندهٔ تصویر"), manageReceiver); Row(receiverFields, I18n.T("پورت RTMP محلی"), receiverPort);
            Row(receiverFields, I18n.T("مسیر RTMP محلی"), obsPath); Row(receiverFields, I18n.T("مقصد RTMP برای OBS"), ingestPreview);
            Row(receiverFields, I18n.T("ورودی با گیرندهٔ خارجی"), ingest);
            SettingsHelp(receiverFields, I18n.T("پورت لینک RTMP باید با پورت گیرنده یکی باشد. در OBS همین مقصد را با Stream Key خالی وارد کنید. پورت WebSocket جداست."));
            autoLaunchObs = new CheckBox {Text = I18n.T("اجرای OBS در پس‌زمینه اگر بسته باشد"), Checked = settings.AutoLaunchObs, AutoSize = true};
            obsExecutable = Input(settings.ObsExecutable);
            Row(receiverFields, I18n.T("اجرای خودکار OBS"), autoLaunchObs);
            Row(receiverFields, I18n.T("مسیر فایل OBS؛ خالی یعنی تشخیص خودکار"), obsExecutable, 48);
            receiverPort.ValueChanged += (s, e) => UpdateIngestPreview(); obsPath.TextChanged += (s, e) => UpdateIngestPreview();
            manageReceiver.CheckedChanged += (s, e) => UpdateIngestPreview(); ingest.TextChanged += (s, e) => UpdateIngestPreview();
            obsControl = new CheckBox {Text = I18n.T("کنترل خودکار استریم OBS"), Checked = settings.ObsControl, AutoSize = true};
            obsHost = Input(settings.ObsHost); obsPort = Number(settings.ObsPort); obsPassword = Input(settings.ObsPassword, true);
            Row(websocketFields, I18n.T("کنترل WebSocket"), obsControl); Row(websocketFields, I18n.T("میزبان WebSocket"), obsHost);
            Row(websocketFields, I18n.T("پورت WebSocket"), obsPort); Row(websocketFields, I18n.T("رمز WebSocket"), obsPassword);
            Row(websocketFields, I18n.T("آزمایش OBS"), ButtonOf(I18n.T("تست WebSocket"), 150, async (s, e) => await TestObs()));
            SettingsHelp(websocketFields, I18n.T("WebSocket اختیاری است. می‌توانید استریم OBS را دستی روشن کنید. خطای کنترل OBS ارسال صدا و تصویر آماده را متوقف نمی‌کند."));
            language = Choice(new[] {"fa", "en", "ar"}, settings.Language);
            language.Format += (s, e) => e.Value = Convert.ToString(e.ListItem) == "fa" ? I18n.T("فارسی") : Convert.ToString(e.ListItem) == "ar" ? I18n.T("العربية") : "English";
            Row(preferences, I18n.T("زبان برنامه"), language);
            notifications = new CheckBox {Text = I18n.T("نمایش اعلان‌های ویندوز"), Checked = settings.Notifications, AutoSize = true};
            runAtLogin = new CheckBox {Text = I18n.T("اجرای برنامه هنگام ورود به ویندوز"), Checked = settings.RunAtLogin, AutoSize = true};
            launch = new CheckBox {Text = I18n.T("شروع پخش هنگام اجرای خودکار ویندوز"), Checked = settings.AutoStart, AutoSize = true};
            Row(preferences, I18n.T("اعلان‌ها"), notifications); Row(preferences, I18n.T("شروع با ویندوز"), runAtLogin); Row(preferences, I18n.T("اجرای خودکار"), launch);
            updateSource = Choice(new[] {"Auto", "GitHub", "Server"}, settings.UpdateSource);
            updateSource.Format += (s, e) => e.Value = Convert.ToString(e.ListItem) == "Auto" ? I18n.T("گیت‌هاب و سرور") : Convert.ToString(e.ListItem) == "Server" ? I18n.T("سرور") : "GitHub";
            githubRepo = Input(settings.GithubRepository); githubToken = Input(settings.GithubToken, true); updateServer = Input(settings.UpdateServer);
            Row(updateFields, I18n.T("منبع آپدیت"), updateSource); Row(updateFields, I18n.T("مخزن GitHub"), githubRepo);
            Row(updateFields, I18n.T("توکن GitHub اختیاری"), githubToken); Row(updateFields, I18n.T("آدرس پوشهٔ آپدیت"), updateServer);
            SettingsHelp(updateFields, I18n.T("آدرس خالی: releases/ روی سرور انتخابی. مخزن خصوصی به توکن خواندن Contents نیاز دارد؛ کلید خصوصی امضا در برنامه نیست."));
            settingsActions = new FlowLayoutPanel {Dock = DockStyle.Fill, BackColor = Color.FromArgb(234, 241, 247), Padding = new Padding(10, 13, 10, 4), WrapContents = false};
            save = ButtonOf(I18n.T("ذخیره"), 106, async (s, e) => { if (SaveSettings()) await CheckBuffer(); });
            updateStatus = LabelOf(I18n.T("بررسی آپدیت در پس‌زمینه…"), 9, false);
            Row(updateFields, I18n.T("وضعیت آپدیت"), updateStatus, 64);
            update = ButtonOf(I18n.T("بررسی آپدیت"), 132, async (s, e) => await CheckUpdate(true));
            settingsActions.Controls.AddRange(new Control[] {save, update, ButtonOf(I18n.T("تست اتصال و ورودی"), 180, async (s, e) => await TestInputs()),
                ButtonOf(I18n.T("بازگشت نسخه"), 130, (s, e) => Rollback()), ButtonOf(I18n.T("مرکز کنترل"), 130, (s, e) => Open("control"))});
            settingsRoot.Controls.Add(settingsActions, 0, 1);

            var logRoot = new TableLayoutPanel {Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1};
            logRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 48)); logRoot.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); logRoot.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            var logTools = new FlowLayoutPanel {Dock = DockStyle.Fill};
            logFilter = new ComboBox {DropDownStyle = ComboBoxStyle.DropDownList, Width = 160};
            logFilter.Items.AddRange(new[] {I18n.T("همهٔ رویدادها"), I18n.T("خطاها"), I18n.T("هشدارها")}); logFilter.SelectedIndex = 0;
            logFilter.SelectedIndexChanged += (s, e) => logRevision = -1;
            logTools.Controls.AddRange(new Control[] {logFilter, ButtonOf(I18n.T("خروجی فایل"), 130, (s, e) => ExportLogs()),
                ButtonOf(I18n.T("پوشهٔ لاگ"), 130, (s, e) => Process.Start("explorer.exe", Engine.Quote(engine.Logs.Folder))),
                ButtonOf(I18n.T("پاک‌کردن سوابق"), 145, (s, e) => ClearLogs()),
                ButtonOf(I18n.T("جزئیات خطا"), 130, (s, e) => ShowLogDetails())});
            logTable = new DataGridView {Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                RowHeadersVisible = false, BackgroundColor = Color.White, BorderStyle = BorderStyle.None, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCells, AllowUserToResizeRows = false};
            logTable.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            logTable.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) ShowLogDetails(); };
            logTable.Columns.Add(new DataGridViewTextBoxColumn {Name = "time", HeaderText = I18n.T("زمان"), Width = 145});
            logTable.Columns.Add(new DataGridViewTextBoxColumn {Name = "level", HeaderText = I18n.T("نوع"), Width = 70});
            logTable.Columns.Add(new DataGridViewTextBoxColumn {Name = "source", HeaderText = I18n.T("بخش"), Width = 115});
            logTable.Columns.Add(new DataGridViewTextBoxColumn {Name = "message", HeaderText = I18n.T("رویداد"), AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill});
            logSummary = LabelOf("", 9, false); logRoot.Controls.Add(logTools, 0, 0); logRoot.Controls.Add(logTable, 0, 1); logRoot.Controls.Add(logSummary, 0, 2); logPage.Controls.Add(logRoot);
            issue = LabelOf("", 10, true); issue.Padding = new Padding(20, 0, 20, 0); shell.Controls.Add(issue, 1, 2);
            var commandBar = new FlowLayoutPanel {Dock = DockStyle.Fill, BackColor = Color.White, WrapContents = false, Padding = new Padding(14, 14, 14, 8)};
            start = ButtonOf(I18n.T("ضبط و ارسال"), 146, async (s, e) => await StartStream()); start.BackColor = success;
            pause = ButtonOf(I18n.T("مکث"), 86, async (s, e) => await StopStream(true)); stop = ButtonOf(I18n.T("توقف"), 86, async (s, e) => await StopStream(false));
            banner = LabelOf("", 9, false); banner.Width = 280; banner.Dock = DockStyle.None; banner.Height = 36;
            BuildSourcePage(sourcePage);
            commandBar.Controls.AddRange(new Control[] {start, pause, stop, ButtonOf(I18n.T("تمام‌صفحه"), 122, (s, e) => Fullscreen()), dashboardSource, banner});
            shell.Controls.Add(commandBar, 1, 3);
            var menu = new ContextMenuStrip();
            menu.Items.Add(I18n.T("نمایش برنامه"), null, (s, e) => RestoreWindow());
            menu.Items.Add(I18n.T("شروع"), null, async (s, e) => await StartStream()); menu.Items.Add(I18n.T("مکث"), null, async (s, e) => await StopStream(true));
            menu.Items.Add(I18n.T("توقف"), null, async (s, e) => await StopStream(false)); menu.Items.Add(I18n.T("خروج"), null, (s, e) => Exit());
            tray.Icon = stopIcon; tray.Text = "ZRMM Studio"; tray.ContextMenuStrip = menu; tray.Visible = true;
            tray.DoubleClick += (s, e) => RestoreWindow();
            Resize += (s, e) => { if (WindowState == FormWindowState.Minimized) Hide(); };
            KeyDown += (s, e) => { if (e.KeyCode == Keys.F11 || full && e.KeyCode == Keys.Escape) Fullscreen(); };
            BuildCameraPage(tabs.TabPages[4]); UpdateManagedControls();
            Shown += async (s, e) => await Initialize();
            timer.Tick += async (s, e) => { if (this.activate.WaitOne(0)) RestoreWindow(); PaintStatus(); await PollObs(); await PollRemote(); await SyncClientSettings(); await UpdateTick(); };
            I18n.Apply(this); UpdateIngestPreview(); PaintStatus(); timer.Start();
        }

        private static TabControl HiddenTabs()
        { return new StudioPageHost {Dock = DockStyle.Fill, Appearance = TabAppearance.FlatButtons, ItemSize = new Size(1, 1), SizeMode = TabSizeMode.Fixed, Padding = new Point(0, 0)}; }
        private Button NavigationButton(string text, int width)
        { var button = ButtonOf(text, width, (s, e) => {}); button.Height = 46; button.Margin = new Padding(3, 5, 3, 5); return button; }
        private TableLayoutPanel SettingsCategory(FlowLayoutPanel navigation, string title)
        {
            int index = settingsTabs.TabCount;
            var page = new TabPage(title) {AutoScroll = true, BackColor = Color.White, Padding = new Padding(18)};
            var fields = new TableLayoutPanel {Dock = DockStyle.Top, ColumnCount = 2, AutoSize = true};
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 178)); fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            SettingsHelp(fields, title, 52, true); page.Controls.Add(fields); settingsTabs.TabPages.Add(page);
            var button = NavigationButton(title, 140); button.BackColor = index == 0 ? Color.FromArgb(34, 112, 149) : Color.FromArgb(49, 73, 96);
            button.Font = new Font("Segoe UI", 9.5f);
            button.Click += (s, e) => { settingsTabs.SelectedIndex = index; foreach (Button item in navigation.Controls) item.BackColor = item == button ? Color.FromArgb(34, 112, 149) : Color.FromArgb(49, 73, 96); }; navigation.Controls.Add(button); return fields;
        }
        private void SettingsHelp(TableLayoutPanel table, string message, int height = 88, bool heading = false)
        {
            int row = table.RowCount++; table.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            var label = LabelOf(message, heading ? 17 : 10, heading); label.Padding = new Padding(8);
            label.ForeColor = heading ? navy : muted; table.Controls.Add(label, 0, row); table.SetColumnSpan(label, 2);
        }
        private void UpdateIngestPreview()
        {
            ingestPreview.Text = manageReceiver.Checked ? "rtmp://127.0.0.1:" + receiverPort.Value + "/" + obsPath.Text.Trim() : ingest.Text.Trim();
            ingest.Enabled = !manageReceiver.Checked; receiverPort.Enabled = obsPath.Enabled = manageReceiver.Checked;
        }
    }

    internal sealed class StatusTile : Panel
    {
        public readonly Label StateLabel;
        private readonly Label detail;
        private readonly ToolTip hint = new ToolTip {AutoPopDelay = 15000, InitialDelay = 300};
        private Color tone = Color.Gray;
        public StatusTile(string title)
        {
            DoubleBuffered = true; Dock = DockStyle.Fill; Margin = new Padding(6); Padding = new Padding(12, 9, 12, 9); BackColor = Color.White;
            var layout = new TableLayoutPanel {Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3};
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 22)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var caption = new Label {Text = title, Dock = DockStyle.Fill, ForeColor = Color.FromArgb(83, 106, 126), Font = new Font("Segoe UI", 9), AutoEllipsis = true};
            StateLabel = new Label {Dock = DockStyle.Fill, Font = new Font("Segoe UI", 14, FontStyle.Bold), AutoEllipsis = true};
            detail = new Label {Dock = DockStyle.Fill, Font = new Font("Segoe UI", 8.5f), ForeColor = Color.FromArgb(83, 106, 126), AutoEllipsis = true};
            layout.Controls.Add(caption, 0, 0); layout.Controls.Add(StateLabel, 0, 1); layout.Controls.Add(detail, 0, 2); Controls.Add(layout);
        }
        public void Set(string state, string description, Color color)
        {
            if (detail.Text != description) { hint.SetToolTip(detail, description); hint.SetToolTip(StateLabel, state + "\n" + description); }
            StateLabel.Text = state; detail.Text = description; StateLabel.ForeColor = color; if (tone != color) { tone = color; Invalidate(); }
        }
        protected override void Dispose(bool disposing) { if (disposing) hint.Dispose(); base.Dispose(disposing); }
        protected override void OnPaint(PaintEventArgs e)
        { base.OnPaint(e); using (var pen = new Pen(Color.FromArgb(215, 225, 233))) e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1); using (var brush = new SolidBrush(tone)) e.Graphics.FillRectangle(brush, 0, 0, 4, Height); }
    }

    internal sealed class StudioButton : Button
    {
        private bool hovered;
        public StudioButton() { DoubleBuffered = true; SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true); }
        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Color fill = !Enabled ? Color.FromArgb(224, 232, 239) : hovered ? ControlPaint.Light(BackColor, .15f) : BackColor;
            using (var shape = new GraphicsPath())
            {
                int w = Width - 1, h = Height - 1, r = 10;
                shape.AddArc(0, 0, r, r, 180, 90); shape.AddArc(w-r, 0, r, r, 270, 90);
                shape.AddArc(w-r, h-r, r, r, 0, 90); shape.AddArc(0, h-r, r, r, 90, 90); shape.CloseFigure();
                using (var brush = new SolidBrush(fill)) e.Graphics.FillPath(brush, shape);
            }
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Enabled ? ForeColor : Color.FromArgb(103, 122, 140),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, new Rectangle(5, 5, Width - 10, Height - 10));
        }
    }
    internal sealed class StudioPageHost : TabControl
    {
        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x1328 && !DesignMode) { message.Result = new IntPtr(1); return; }
            base.WndProc(ref message);
        }
    }
    internal sealed class TrackDetailView : Panel
    {
        private readonly FlowLayoutPanel rows = new FlowLayoutPanel {Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false};
        public TrackDetailView() { DoubleBuffered = true; Controls.Add(rows); rows.SizeChanged += (s, e) => FitRows(); }
        public void SetText(string text, bool[] errors, bool hasError)
        {
            if (Text == text) return;
            Text = text; rows.SuspendLayout();
            foreach (Control old in rows.Controls.Cast<Control>().ToArray()) { rows.Controls.Remove(old); old.Dispose(); }
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                bool failed = i < errors.Length && errors[i] || i == lines.Length - 1 && hasError;
                rows.Controls.Add(new Label {Text = lines[i], AutoSize = false, Font = new Font("Segoe UI", 10),
                    ForeColor = failed ? Color.FromArgb(176, 26, 47) : Color.FromArgb(23, 47, 54), Padding = new Padding(3), Margin = new Padding(0, 0, 0, 3)});
            }
            FitRows(); rows.ResumeLayout();
        }
        private void FitRows()
        {
            foreach (Control row in rows.Controls)
            {
                row.Width = Math.Max(100, rows.ClientSize.Width - 22);
                row.Height = Math.Max(25, TextRenderer.MeasureText(row.Text, row.Font, new Size(row.Width - 6, 300), TextFormatFlags.WordBreak).Height + 8);
            }
        }
    }
}

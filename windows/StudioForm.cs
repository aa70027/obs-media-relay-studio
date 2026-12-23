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

    internal sealed partial class StudioForm : Form
    {
        private readonly Color ink = Color.FromArgb(23, 47, 54), muted = Color.FromArgb(67, 92, 97);
        private readonly Color mint = Color.FromArgb(232, 245, 238), blush = Color.FromArgb(253, 231, 234);
        private readonly Color navy = Color.FromArgb(20, 46, 66);
        private readonly Color danger = Color.FromArgb(176, 26, 47), success = Color.FromArgb(13, 121, 67);
        private readonly Settings settings = Settings.Load();
        private readonly Engine engine;
        private readonly ObsControl obsClient = new ObsControl();
        private readonly Label obsStatus;
        private readonly ComboBox language, qualityMode, updateSource;
        private readonly TextBox obsHost, obsPassword, ingest, obsPath, githubRepo, githubToken, updateServer;
        private readonly NumericUpDown obsPort, receiverPort;
        private readonly CheckBox notifications, obsControl, manageReceiver, runAtLogin, autoLaunchObs;
        private readonly TextBox obsExecutable;
        private bool obsPolling;
        private DateTime lastObsPoll;
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer {Interval = 1000};
        private readonly Label summary, network, banner, issue;
        private readonly TrackDetailView audio, video;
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

        private static TextBox Input(string value, bool secret = false)
        { return new TextBox {Text = value, UseSystemPasswordChar = secret, RightToLeft = RightToLeft.No}; }
        private static NumericUpDown Number(int value)
        { return new NumericUpDown {Minimum = 1, Maximum = 65535, Value = Math.Max(1, Math.Min(65535, value))}; }
        private static ComboBox Choice(string[] values, string selected)
        {
            var input = new ComboBox {DropDownStyle = ComboBoxStyle.DropDownList, FormattingEnabled = true};
            input.Items.AddRange(values); input.SelectedItem = selected; if (input.SelectedIndex < 0) input.SelectedIndex = 0;
            return input;
        }
        private bool UsesObs { get { return engine.NeedsObs; } }
        private async Task PollObs()
        {
            if (closing || obsPolling || stopInProgress || controllingObs || !settings.ObsControl || !UsesObs || (DateTime.UtcNow - lastObsPoll).TotalSeconds < 4) return;
            obsPolling = true; lastObsPoll = DateTime.UtcNow;
            string previous = obsClient.Error;
            try { await obsClient.Refresh(settings); controlWarning = null; }
            catch (Exception error) { if (previous != obsClient.Error) engine.Log(error.Message, "warning", "obs-control"); }
            finally { obsPolling = false; }
        }
        private async Task TestObs()
        {
            if (!SaveSettings()) return;
            try { await obsClient.Refresh(settings); banner.Text = I18n.T("اتصال WebSocket موفق بود."); }
            catch (Exception error) { banner.Text = error.Message; engine.LogException(error, "ui.obs-control", "obs-control"); }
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
            var button = new StudioButton {Text = name, Width = width, Height = 36, ForeColor = Color.White,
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

        private TrackDetailView TrackBox()
        {
            return new TrackDetailView {Dock = DockStyle.Fill, BackColor = Color.White, Font = new Font("Segoe UI", 10)};
        }

        private static string EncoderName(string value)
        {
            switch (value) {
                case "Auto": return I18n.T("انتخاب خودکار GPU / CPU");
                case "h264_nvenc": return I18n.T("کارت گرافیک NVIDIA");
                case "h264_qsv": return I18n.T("گرافیک Intel Quick Sync");
                case "h264_amf": return I18n.T("کارت گرافیک AMD");
                default: return I18n.T("پردازندهٔ اصلی CPU");
            }
        }

        private void PaintTrack(TrackDetailView box, Track track, string extra)
        {
            string text = I18n.T("ضبط ") + I18n.T(track.Recording) + I18n.T("  ·  ارسال ") + I18n.T(track.Sending) +
                I18n.T("\nصف ") + track.Pending + I18n.T(" قطعه  ·  قدیمی‌ترین ") + track.Oldest + I18n.T(" ثانیه") +
                I18n.T("\nآخرین تأیید ") + (track.LastAck.HasValue ? track.LastAck.Value.ToString("HH:mm:ss") : "—") +
                I18n.T("  ·  منقضی ") + track.Expired + "\n" + extra +
                (track.Error == null ? "" : "\n" + track.Error);
            bool[] red = {track.Error != null || track.State == "priority_audio", QueueAlert(track), false, false};
            box.SetText(text, red, track.Error != null);
        }

        private bool QueueAlert(Track track)
        {
            return track.Active && (track.Pending >= 3 || track.Oldest >= settings.Seconds * 3);
        }

        private async Task PollRemote()
        {
            if (!detected || polling || stopInProgress || closing || settings.Token.Length == 0 || (DateTime.UtcNow - lastPoll).TotalSeconds < 4) return;
            polling = true;
            lastPoll = DateTime.UtcNow;
            try
            {
                RemoteCommand command = await engine.PollCommand();
                lastRemoteFailure = "";
                if (command == null) return;
                var applied = RemoteCommand.Load();
                if (applied != null && applied.id == command.id) { await engine.AcknowledgeCommand(applied); return; }
                engine.Log(I18n.T("فرمان تحت وب: ") + command.action, "info", "remote");
                if (command.action == "obs-panel")
                {
                    try
                    {
                        var selected = settings.VideoSources.Active;
                        if (selected == null || selected.Kind != "obs")
                            throw new InvalidOperationException(I18n.T("سورس تصویر جاری OBS نیست."));
                        command.response = await obsClient.Panel(settings, command.payload);
                        if (System.Text.Encoding.UTF8.GetByteCount(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(command.response)) > 96 * 1024)
                            throw new InvalidDataException(I18n.T("فهرست OBS برای ارسال بیش از حد بزرگ است."));
                        command.ok = true;
                    }
                    catch (Exception error)
                    {
                        command.ok = false;
                        command.response = null;
                        command.message = error.Message;
                    }
                }
                else if (command.action == "video-source")
                {
                    command.ok = SelectVideoSource(command.source_id);
                    command.message = command.ok ? I18n.T("سورس تصویر انتخاب شد.") : I18n.T("سورس انتخاب‌شده در دسترس نیست.");
                }
                else if (command.action == "start" || command.action == "stop" || command.action == "pause")
                {
                    command.ok = command.action == "start" ? await StartStream(false) : await StopStream(command.action == "pause");
                    command.message = command.ok ? (command.action == "start" ? I18n.T("ارسال در ویندوز شروع شد.") : I18n.T("ارسال در ویندوز متوقف شد.")) :
                        engine.GeneralError ?? I18n.T("فرمان در برنامه اجرا نشد.");
                }
                command.Save();
                await engine.AcknowledgeCommand(command);
            }
            catch (Exception error)
            {
                engine.ServerOnline = false;
                engine.ServerError = error.Message;
                if (!closing && lastRemoteFailure != error.Message)
                {
                    lastRemoteFailure = error.Message;
                    engine.Log(I18n.T("کنترل تحت وب: ") + error.Message, "warning", "remote");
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
            banner.Text = I18n.T("در حال بررسی انکودرها و ورودی‌های صدا…");
            engine.BeginMonitoring();
            try { await Task.Run(() => engine.EnsureObsRunning()); }
            catch (Exception error) { engine.Log(error.Message, "warning", "obs-launch"); }
            Task buffer = CheckBuffer();
            try
            {
                var devices = Task.Run(() => Engine.AudioDevices());
                var codecs = Task.Run(() => Engine.Encoders());
                foreach (var name in await devices) source.Items.Add(name);
                gpu.AddRange(await codecs);
                engine.Log(I18n.T("ورودی‌های صدا: ") + String.Join(" | ", source.Items.Cast<object>()));
                engine.Log(I18n.T("انکودرهای سخت‌افزاری تأییدشده: ") + (gpu.Count == 0 ? "CPU" : String.Join(", ", gpu)));
                foreach (var name in gpu) encoder.Items.Add(name);
                encoder.SelectedItem = encoder.Items.Contains(settings.Encoder) ? settings.Encoder : "Auto";
                engine.BeginMonitoring();
                await buffer;
                detected = true;
                if (trayOnly && settings.AutoStart && settings.Token.Length != 0) await StartStream();
                await CheckUpdate(false);
            }
            catch (Exception error)
            { banner.Text = error.Message; engine.LogException(error, "ui.startup", "startup"); }
            finally { detected = true; }
        }

        private async Task CheckBuffer()
        {
            try
            {
                await engine.RefreshBuffer();
                banner.Text = I18n.T("بافر سرور دریافت شد.");
            }
            catch (Exception error)
            {
                engine.ServerOnline = false; engine.ServerError = error.Message;
                banner.Text = I18n.T("تنظیم بافر هنوز از سرور تأیید نشده است. آخرین مقدار معتبر فعال است.");
                engine.Log(I18n.T("دریافت تنظیمات سرور: ") + error.Message, "error", "server");
            }
        }

        private bool SaveSettings()
        {
            if (engine.Busy)
            {
                banner.Text = I18n.T("برای تغییر تنظیمات ابتدا پخش را متوقف کنید.");
                return false;
            }
            var previous = settings.Copy();
            try
            {
                Uri validated;
                if (!Uri.TryCreate(endpoint.Text.Trim(), UriKind.Absolute, out validated) ||
                    (validated.Scheme != "https" && !(validated.IsLoopback && validated.Scheme == "http")))
                    throw new InvalidOperationException(I18n.T("آدرس سرور باید HTTPS باشد."));
                settings.Server = endpoint.Text.Trim();
                settings.Token = token.Text.Trim();
                settings.AudioSource = source.Text.Trim();
                settings.Encoder = Convert.ToString(encoder.SelectedItem);
                settings.Seconds = Convert.ToInt32(duration.SelectedItem);
                settings.AudioDelay = (int)sync.Value;
                settings.AutoStart = launch.Checked;
                settings.Radio = radio.Checked;
                settings.Video = picture.Checked;
                bool receiverChanged = settings.ManageReceiver != manageReceiver.Checked || settings.ReceiverPort != (int)receiverPort.Value || settings.ObsPath != obsPath.Text.Trim();
                bool controlChanged = settings.ObsControl != obsControl.Checked || settings.ObsHost != obsHost.Text.Trim() || settings.ObsPort != (int)obsPort.Value || settings.ObsPassword != obsPassword.Text;
                settings.Language = Convert.ToString(language.SelectedItem);
                settings.VideoQuality = Convert.ToString(qualityMode.SelectedItem);
                settings.Notifications = notifications.Checked; settings.ObsControl = obsControl.Checked;
                settings.AutoLaunchObs = autoLaunchObs.Checked; settings.ObsExecutable = obsExecutable.Text.Trim();
                settings.RunAtLogin = runAtLogin.Checked;
                settings.ObsHost = obsHost.Text.Trim(); settings.ObsPort = (int)obsPort.Value; settings.ObsPassword = obsPassword.Text;
                settings.ManageReceiver = manageReceiver.Checked; settings.ReceiverPort = (int)receiverPort.Value; settings.ObsPath = obsPath.Text.Trim();
                settings.IngestUrl = ingest.Text.Trim(); settings.GithubRepository = githubRepo.Text.Trim(); settings.GithubToken = githubToken.Text.Trim();
                settings.UpdateServer = updateServer.Text.Trim(); settings.UpdateSource = Convert.ToString(updateSource.SelectedItem);
                settings.Validate();
                settings.Save();
                if (controlChanged) { var disconnected = obsClient.Disconnect(); controlWarning = null; }
                if (settings.Server != previous.Server || settings.Token != previous.Token) engine.ResetServerStatus();
                using (var startup = Registry.CurrentUser.CreateSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run"))
                {
                    if (settings.RunAtLogin) startup.SetValue("ZRMM Studio", Engine.Quote(Application.ExecutablePath) + " --tray");
                    else startup.DeleteValue("ZRMM Studio", false);
                }
                if (receiverChanged) engine.ResetReceiver();
                I18n.Current = settings.Language; I18n.Apply(this); logRevision = -1;
                foreach (ToolStripItem item in tray.ContextMenuStrip.Items) item.Text = I18n.T(item.Text);
                banner.Text = I18n.T("تنظیمات ذخیره شد.");
                engine.Log(I18n.T("تنظیمات ذخیره شد؛ صدا=") + settings.AudioSource + I18n.T("؛ تصویر=") + settings.Video +
                    I18n.T("؛ انکودر=") + settings.Encoder + I18n.T("؛ طول قطعه=") + settings.Seconds);
                return true;
            }
            catch (Exception error) { settings.Restore(previous); banner.Text = error.Message; engine.LogException(error, "ui.settings", "settings"); return false; }
        }

        private Task<bool> StartStream(bool applyInputs = true)
        {
            if (engine.Running)
            {
                if (settings.ObsControl && UsesObs) BeginObsControl(true);
                return Task.FromResult(true);
            }
            if (!detected || engine.Busy || stopInProgress || applyInputs && !SaveSettings()) return Task.FromResult(false);
            stopInProgress = true;
            try
            {
                controlWarning = null;
                engine.Start(gpu); tabs.SelectedIndex = 0;
                if (settings.ObsControl && UsesObs) BeginObsControl(true);
                return Task.FromResult(engine.Running);
            }
            catch (Exception error)
            { engine.GeneralError = error.Message; banner.Text = error.Message; engine.LogException(error, "ui.start", "start"); return Task.FromResult(false); }
            finally { stopInProgress = false; PaintStatus(); }
        }

        private void BeginObsControl(bool active)
        {
            if (controllingObs || closing) return;
            var pending = ControlObs(active);
        }
        private async Task ControlObs(bool active)
        {
            var operation = new CancellationTokenSource();
            var previous = Interlocked.Exchange(ref controlRun, operation);
            if (previous != null) { try { previous.Cancel(); } catch (ObjectDisposedException) { } }
            controllingObs = true;
            try
            {
                if (active && settings.ManageReceiver && engine.NeedsObs)
                {
                    for (int i = 0; i < 50 && !engine.ReceiverListening && engine.ReceiverError == null; i++)
                        await Task.Delay(100, operation.Token);
                    if (!engine.ReceiverListening) throw new IOException(engine.ReceiverError ?? I18n.T("گیرندهٔ RTMP هنوز آماده نیست."));
                }
                if (active && !engine.Running || operation.IsCancellationRequested) return;
                await obsClient.SetStreaming(settings, active, operation.Token);
                if (!closing) controlWarning = null;
            }
            catch (Exception error)
            {
                if (!closing && !operation.IsCancellationRequested) { controlWarning = error.Message; engine.LogException(error, "ui.obs-control", "obs-control"); }
            }
            finally
            {
                if (Interlocked.CompareExchange(ref controlRun, null, operation) == operation) controllingObs = false;
                operation.Dispose();
            }
        }
        private async Task<bool> StopStream(bool hold)
        {
            if (stopInProgress) return false;
            stopInProgress = true;
            try
            {
                await engine.Stop(hold);
                if (!hold && settings.ObsControl && UsesObs) await ControlObs(false);
                return !engine.Busy;
            }
            catch (Exception error)
            { engine.GeneralError = error.Message; banner.Text = error.Message; engine.LogException(error, "ui.stop", "stop"); return false; }
            finally { stopInProgress = false; PaintStatus(); }
        }

        private void PaintStatus()
        {
            PaintLogs();
            bool running = engine.Running;
            var causes = new List<string>();
            if (engine.GeneralError != null) causes.Add(engine.GeneralError);
            if (engine.ServerError != null) causes.Add(engine.ServerError);
            if (engine.NeedsObs && engine.ReceiverError != null) causes.Add(engine.ReceiverError);
            if (running)
            {
                if (engine.Audio.Active && engine.Audio.Error != null) causes.Add(FriendlyError(engine.Audio));
                if (engine.AudioArchive.Pending > 0 && engine.AudioArchive.UploadError != null)
                    causes.Add(I18n.T("خطای ارسال صدای معوق: ") + engine.AudioArchive.UploadError);
                if (engine.Video.Active && engine.Video.Error != null) causes.Add(FriendlyError(engine.Video));
                if (QueueAlert(engine.Audio)) causes.Add(I18n.T("صف صدا در حال افزایش است."));
                if (QueueAlert(engine.Video)) causes.Add(I18n.T("صف تصویر در حال افزایش است."));
                if (engine.Video.State == "priority_audio") causes.Add(I18n.T("ارسال تصویر برای تخلیهٔ صف صدا مکث شده است."));
                if (settings.ObsControl && controlWarning != null) causes.Add(controlWarning);
            }
            bool failure = causes.Count > 0;
            BackColor = failure ? blush : mint;
            tabs.TabPages[0].BackColor = BackColor;
            summary.Text = running ? I18n.T("پخش فعال") : engine.Paused ? I18n.T("پخش در مکث") : I18n.T("پخش متوقف");
            summary.ForeColor = running ? success : danger;
            string cause = failure ? String.Join(" · ", causes) : I18n.T("سرویس آماده است");
            issue.Text = cause; issue.ForeColor = failure ? danger : success; issue.BackColor = BackColor;
            if (settings.Notifications && failure && (!previousFailure || cause != lastIssue && (DateTime.UtcNow - lastNotification).TotalSeconds > 30))
            { tray.ShowBalloonTip(7000, I18n.T("اختلال در ZRMM Studio"), cause.Length > 240 ? cause.Substring(0, 240) : cause, ToolTipIcon.Error); lastNotification = DateTime.UtcNow; }
            previousFailure = failure; lastIssue = cause;
            PaintTrack(audio, engine.Audio, I18n.T("ورودی ") + settings.AudioSource + I18n.T(" · سطح ") + engine.AudioPeak +
                " · " + I18n.T("صدای معوق محفوظ: ") + engine.AudioArchive.Pending);
            PaintTrack(video, engine.Video, engine.Quality + " · " + (settings.VideoQuality == "Original" ? "OBS" : EncoderName(engine.Encoder)) + "\n" + I18n.T(engine.QualityReason));
            network.Text = I18n.T("صدا") + " " + Rate(engine.AudioKbps) + " · " + I18n.T("تصویر") + " " + Rate(engine.UploadKbps) +
                "\n" + I18n.T("بافر پخش") + " " + settings.Buffer + " s · " + engine.ResponseMs + " ms";
            bufferInfo.Text = settings.Buffer + " s · " + (engine.BufferConfirmed ? I18n.T("تأییدشده از سرور") : I18n.T("در انتظار تأیید سرور"));
            receiverTile.Set(!engine.NeedsObs ? I18n.T("غیرفعال") : !settings.ManageReceiver ? I18n.T("گیرندهٔ خارجی") : engine.ReceiverListening ? I18n.T("پورت باز است") : engine.ReceiverError != null ? I18n.T("خطای گیرنده") : I18n.T("در حال آماده‌سازی"),
                engine.ReceiverError ?? settings.InputUrl, engine.ReceiverError != null ? danger : engine.ReceiverListening ? success : muted);
            var selectedSource = settings.VideoSources.Active;
            var lastPicture = selectedSource != null && selectedSource.Kind == "obs" ? engine.LastObsInput : engine.Video.LastInput;
            bool receiving = lastPicture.HasValue && (DateTime.UtcNow - lastPicture.Value).TotalSeconds < 8;
            inputTile.Set(!settings.Video || selectedSource == null ? I18n.T("غیرفعال") : receiving ? I18n.T("تصویر دریافت می‌شود") : I18n.T("در انتظار تصویر"),
                selectedSource == null ? "—" : selectedSource.Name + (lastPicture.HasValue ? " · " + lastPicture.Value.ToLocalTime().ToString("HH:mm:ss") : ""),
                !settings.Video || selectedSource == null ? muted : receiving ? success : running ? danger : Color.DarkGoldenrod);
            websocketTile.Set(!settings.ObsControl ? I18n.T("اختیاری؛ غیرفعال") : controllingObs || obsClient.Stage == "connecting" ? I18n.T("در حال اتصال") : obsClient.Connected ? I18n.T("متصل") : obsClient.Error != null ? I18n.T("اتصال ناموفق") : I18n.T("در انتظار"),
                !settings.ObsControl ? I18n.T("استریم OBS را می‌توانید دستی روشن کنید.") : obsClient.Error ?? settings.ObsHost + ":" + settings.ObsPort + " · " + (obsClient.Streaming ? I18n.T("OBS: استریم فعال") : I18n.T("OBS: استریم متوقف")),
                !settings.ObsControl ? muted : obsClient.Connected ? success : obsClient.Error != null ? danger : muted);
            bool serverFresh = engine.ServerOnline && engine.LastServerReply.HasValue && (DateTime.UtcNow - engine.LastServerReply.Value).TotalSeconds < 25;
            serverTile.Set(settings.Token.Length == 0 ? I18n.T("کلید ارسال لازم است") : serverFresh ? I18n.T("متصل") : engine.ServerError != null ? I18n.T("اتصال ناموفق") : I18n.T("در حال بررسی"),
                engine.ServerError ?? (engine.UploadAuthorized && serverFresh ? I18n.T("ارتباط احراز هویت‌شده برقرار است") : I18n.T("تأیید آپلود هنوز دریافت نشده است")), serverFresh && settings.Token.Length > 0 ? success : engine.ServerError != null ? danger : muted);
            PaintUploadTile(audioTile, engine.Audio, settings.Radio); PaintUploadTile(videoTile, engine.Video, settings.Video);
            start.Enabled = detected && !engine.Busy && !stopInProgress; pause.Enabled = running && !stopInProgress;
            stop.Enabled = (running || engine.Paused || obsClient.Streaming || engine.GeneralError != null) && !stopInProgress;
            save.Enabled = !engine.Busy;
            Icon status = failure ? errorIcon : running ? playIcon : engine.Paused ? pauseIcon : stopIcon;
            if (tray.Icon != status) tray.Icon = status;
            tray.Text = "ZRMM Studio - " + (failure ? "Error" : running ? "Play" : engine.Paused ? "Pause" : "Stop");
            PaintVideoPreviews(selectedSource);
        }
        private void PaintUploadTile(StatusTile tile, Track track, bool enabled)
        {
            bool recent = track.LastAck.HasValue && track.LastAck.Value.ToUniversalTime() >= engine.SessionStarted && (DateTime.Now - track.LastAck.Value).TotalSeconds <= Math.Max(20, settings.Seconds * 3);
            string state = !enabled ? I18n.T("غیرفعال") : !engine.Running ? I18n.T("متوقف") : track.UploadError != null ? I18n.T("خطای ارسال") : track.State == "priority_audio" ? I18n.T("اولویت با صدا") : track.State == "uploading" ? I18n.T("در حال ارسال") : track.CaptureError != null ? I18n.T("خطای ورودی") : recent ? I18n.T("ارسال تأییدشده") : I18n.T("در انتظار قطعه");
            string detail = I18n.T("صف ") + track.Pending + " · " + I18n.T("آخرین تأیید ") + (track.LastAck.HasValue ? track.LastAck.Value.ToString("HH:mm:ss") : "—");
            tile.Set(state, detail, !enabled || !engine.Running ? muted : track.Error != null ? danger : recent ? success : Color.DarkGoldenrod);
        }

        private void PaintLogs()
        {
            logSummary.Text = I18n.T("۲۰۰۰ رویداد اخیر · ۵۰۰ خطای جداگانه · خطاهای منتظر ارسال ") + engine.Logs.PendingCount +
                "\n" + engine.ReportState + (engine.Logs.StorageError == null ? "" : I18n.T(" · خطای ذخیرهٔ لاگ ") + engine.Logs.StorageError);
            var recent = engine.Logs.Snapshot().Take(2).ToArray();
            recentEvents.Text = String.Join("\n", recent.Select(entry => entry.source + " · " + entry.message));
            int revision = engine.Logs.Revision;
            if (tabs.SelectedIndex != 2 || revision == logRevision) return;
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
                string level = entry.level == "error" ? I18n.T("خطا") : entry.level == "warning" ? I18n.T("هشدار") : I18n.T("رویداد");
                int row = logTable.Rows.Add(time, level, entry.source, entry.message);
                logTable.Rows[row].Tag = entry;
                if (entry.level == "error") logTable.Rows[row].DefaultCellStyle.BackColor = blush;
                else if (entry.level == "warning") logTable.Rows[row].DefaultCellStyle.BackColor = Color.FromArgb(255, 245, 215);
            }
            if (scroll > 0 && logTable.Rows.Count > scroll) logTable.FirstDisplayedScrollingRowIndex = scroll;
            logTable.ResumeLayout();
            logRevision = revision;
        }

        private void ClearLogs()
        {
            try { engine.Logs.Clear(); logRevision = -1; PaintLogs(); banner.Text = I18n.T("سوابق محلی پاک شد؛ سوابق سرور حفظ می‌شود."); }
            catch (Exception error) { banner.Text = error.Message; }
        }

        private void ShowLogDetails()
        {
            var entry = logTable.CurrentRow == null ? null : logTable.CurrentRow.Tag as StudioLogEntry;
            if (entry == null) return;
            using (var dialog = new Form {Text = I18n.T("جزئیات کامل رویداد"), Width = 900, Height = 650,
                StartPosition = FormStartPosition.CenterParent, MinimizeBox = false})
            {
                string text = entry.ToString();
                var content = new TextBox {Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both,
                    WordWrap = false, Dock = DockStyle.Fill, Text = text, RightToLeft = RightToLeft.No,
                    Font = new Font("Consolas", 10)};
                var copy = ButtonOf(I18n.T("کپی جزئیات"), 140, (s, e) => Clipboard.SetText(text)); copy.Dock = DockStyle.Bottom;
                dialog.Controls.Add(content); dialog.Controls.Add(copy); dialog.ShowDialog(this);
            }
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
            banner.Text = I18n.T("در حال بررسی سرور، ورودی و فضای دیسک…");
            try
            {
                if (engine.Busy) { banner.Text = I18n.T("تست ورودی را قبل از شروع پخش اجرا کنید."); return; }
                if (!SaveSettings()) return;
                await engine.RefreshBuffer();
                string input = settings.AudioSource == "OBS" ? settings.InputUrl : "audio=" + settings.AudioSource;
                string args = settings.AudioSource == "OBS" ? "-rw_timeout 3500000 -i " + input :
                    "-f dshow -i " + Engine.Quote(input);
                string probe = await Task.Run(() =>
                {
                    bool success;
                    string detail = Engine.ToolOutput("-hide_banner -loglevel error " + args + " -map 0:a:0 -t 1 -f null -", 5500, out success);
                    engine.Log(I18n.T("تست ورودی صدا: ") + (success ? I18n.T("موفق") : detail), success ? "info" : "error", "audio");
                    var audioState = success ? I18n.T("صدا آماده") : I18n.T("صدا در دسترس نیست");
                    if (!settings.Video) return audioState;
                    detail = Engine.ToolOutput("-hide_banner -loglevel error -rw_timeout 3500000 -i " + Engine.Quote(settings.InputUrl) +
                        " -map 0:v:0 -frames:v 1 -f null -", 5500, out success);
                    engine.Log(I18n.T("تست ورودی تصویر: ") + (success ? I18n.T("موفق") : detail), success ? "info" : "error", "video");
                    return audioState + (success ? I18n.T(" · تصویر OBS آماده") : I18n.T(" · تصویر OBS در دسترس نیست"));
                });
                var disk = new DriveInfo(Path.GetPathRoot(Settings.Folder));
                banner.Text = I18n.T("سرور متصل · ") + probe + I18n.T(" · فضای آزاد ") +
                    (disk.AvailableFreeSpace / 1073741824.0).ToString("0.0") + " GB";
                if (settings.Token.Length != 0)
                    banner.Text += I18n.T(" · تست آپلود ") + await engine.Probe() + " kbps";
            }
            catch (Exception error)
            { banner.Text = I18n.T("تست: ") + error.Message; engine.LogException(error, "ui.test", "test"); }
        }

        private void Rollback()
        {
            if (engine.Busy) { banner.Text = I18n.T("بعد از پایان پخش نسخه را عوض کنید."); return; }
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
                var release = await Updates.Check(settings);
                if (release == null)
                {
                    if (interactive) banner.Text = I18n.T("آخرین نسخه نصب است.");
                    return;
                }
                if (engine.Busy) { banner.Text = I18n.T("نصب آپدیت بعد از پایان پخش امکان‌پذیر است."); return; }
                banner.Text = I18n.T("در حال دریافت و بررسی امضای آپدیت…");
                string installer = await Updates.Download(release);
                if (engine.Busy) { banner.Text = I18n.T("آپدیت دریافت شد. بعد از پایان پخش آن را نصب کنید."); return; }
                Process.Start(installer, "--update --language=" + settings.Language);
                Exit();
            }
            catch (Exception error)
            { if (interactive) banner.Text = I18n.T("آپدیت: ") + error.Message; engine.LogException(error, "ui.update", "update"); }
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
        { return kbps > 0 ? (kbps / 1000.0).ToString("0.00") + I18n.T(" مگابیت‌برثانیه") : I18n.T("در انتظار ارسال"); }

        private static string FriendlyError(Track track)
        {
            string name = track.Name == "audio" ? I18n.T("صدا") : I18n.T("تصویر");
            if (track.CaptureError != null) return I18n.T("دریافت یا فشرده‌سازی ") + name + I18n.T(" متوقف شده است؛ جزئیات در گزارش‌هاست.");
            if ((track.UploadError ?? "").Contains("401")) return I18n.T("کلید اتصال پذیرفته نشد؛ تنظیمات را بررسی کنید.");
            return I18n.T("ارسال ") + name + I18n.T(" به سرور دچار خطا شده است.");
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
            if (controlRun != null) { try { controlRun.Cancel(); } catch (ObjectDisposedException) { } }
            obsClient.Dispose();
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

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Zrmm
{
    internal sealed class ProgressContent : HttpContent
    {
        private readonly Stream input;
        private readonly long length;
        private readonly Action<int> progress;
        private readonly CancellationToken token;
        public ProgressContent(Stream input, Action<int> progress, CancellationToken token)
        { this.input = input; length = input.Length; this.progress = progress; this.token = token; }
        protected override bool TryComputeLength(out long value) { value = length; return true; }
        protected override async Task SerializeToStreamAsync(Stream output, TransportContext context)
        {
            byte[] buffer = new byte[16384]; int count;
            while ((count = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
            {
                await output.WriteAsync(buffer, 0, count, token).ConfigureAwait(false);
                progress(count);
            }
        }
    }

    internal sealed class ProcessLifetime : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] private struct BasicLimits
        {
            public long ProcessTime, JobTime; public uint Flags;
            public UIntPtr MinWorking, MaxWorking; public uint ActiveProcesses;
            public UIntPtr Affinity; public uint Priority, Scheduling;
        }
        [StructLayout(LayoutKind.Sequential)] private struct Limits
        {
            public BasicLimits Basic;
            public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
            public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(IntPtr job, int kind, ref Limits information, uint length);
        [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        private IntPtr job;
        public ProcessLifetime()
        {
            job = CreateJobObject(IntPtr.Zero, null);
            if (job != IntPtr.Zero)
            {
                var limits = new Limits(); limits.Basic.Flags = 0x2000; // KILL_ON_JOB_CLOSE
                if (!SetInformationJobObject(job, 9, ref limits, (uint)Marshal.SizeOf(typeof(Limits))))
                { CloseHandle(job); job = IntPtr.Zero; }
            }
        }
        public bool Own(Process process)
        { try { return job != IntPtr.Zero && AssignProcessToJobObject(job, process.Handle); } catch (InvalidOperationException) { return false; } }
        public void Dispose() { IntPtr previous = Interlocked.Exchange(ref job, IntPtr.Zero); if (previous != IntPtr.Zero) CloseHandle(previous); GC.SuppressFinalize(this); }
        ~ProcessLifetime() { Dispose(); }
    }

    internal sealed class Track
    {
        public readonly string Name, Queue;
        public volatile string Recording = I18n.T("متوقف");
        public volatile string Sending = I18n.T("متوقف");
        public volatile string State = "stopped";
        public volatile string CaptureError, UploadError;
        public string Error { get { return CaptureError ?? UploadError; } }
        public volatile bool Active;
        public volatile bool Fresh;
        public volatile int Pending, Expired, Oldest;
        public DateTime? LastAck;
        public readonly object FileGate = new object();
        public volatile string LastFailureCode, LastFailure;
        public int Attempts;
        public long SentBytes;
        public DateTime LastFailureAt, LastQueueReport;
        public int LastReportedQueue;
        private long inputTicks;
        public void MarkInput() { Interlocked.Exchange(ref inputTicks, DateTime.UtcNow.Ticks); }
        public DateTime? LastInput { get { long value = Interlocked.Read(ref inputTicks); return value == 0 ? (DateTime?)null : new DateTime(value, DateTimeKind.Utc); } }
        public bool Receiving { get { var time = LastInput; return Active && time.HasValue && (DateTime.UtcNow - time.Value).TotalSeconds < 8; } }
        public void ClearInput() { Interlocked.Exchange(ref inputTicks, 0); }
        public Track(string name)
        {
            Name = name;
            Queue = Path.Combine(Settings.Folder, "Queue", name);
            Directory.CreateDirectory(Queue);
        }
    }

    internal sealed class Engine
    {
        public static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        public static readonly string Ffmpeg = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bin", "ffmpeg.exe");
        private static readonly string Ffprobe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bin", "ffprobe.exe");
        private static readonly string MediaMtx = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bin", "mediamtx.exe");
        public static readonly string Obs = "rtmp://127.0.0.1:1935/program";
        public static readonly int[] SegmentOptions = {2, 3, 4, 5, 6, 8, 10, 12, 15, 20, 30};
        public static readonly string[] QualityNames = {"360p", "480p", "720p", "1080p"};
        private static readonly int[] VideoRates = {550, 1200, 2800, 5000};
        public readonly Track Audio = new Track("audio"), Video = new Track("video");
        public readonly Track AudioArchive = new Track("audio-archive");
        public readonly string PreviewFile = Path.Combine(Settings.Folder, "preview.jpg");
        private Process previewProcess;
        private long obsInputTicks;
        internal Func<string> ReadObsStreamStatus { get; set; }
        public volatile string PreviewError;
        public DateTime? LastObsInput { get { long value = Interlocked.Read(ref obsInputTicks); return value == 0 ? (DateTime?)null : new DateTime(value, DateTimeKind.Utc); } }
        public bool ObsReceiving { get { var time = LastObsInput; return NeedsObs && time.HasValue && (DateTime.UtcNow - time.Value).TotalSeconds < 8; } }
        private readonly HttpClient http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            { Timeout = TimeSpan.FromSeconds(16) };
        private readonly HttpClient uploadHttp = new HttpClient(new HttpClientHandler {AllowAutoRedirect = false})
            {Timeout = Timeout.InfiniteTimeSpan};
        private readonly object processLock = new object(), priorityLock = new object();
        private readonly CancellationTokenSource diagnostics = new CancellationTokenSource();
        private readonly HttpClient reportHttp = new HttpClient(new HttpClientHandler {AllowAutoRedirect = false})
            {Timeout = TimeSpan.FromSeconds(30)};
        public readonly StudioLogs Logs;
        public volatile string ReportState = I18n.T("در انتظار");
        private readonly HashSet<Process> children = new HashSet<Process>();
        private CancellationTokenSource run, videoUpload, archiveUpload;
        private Process receiver;
        private readonly ProcessLifetime lifetime = new ProcessLifetime();
        private int monitoring;
        public volatile bool ReceiverListening;
        public volatile string ReceiverError, ServerError, VideoSetupError;
        public volatile bool UploadAuthorized;
        private long serverTicks;
        public DateTime? LastServerReply { get { long value = Interlocked.Read(ref serverTicks); return value == 0 ? (DateTime?)null : new DateTime(value, DateTimeKind.Utc); } }
        private void ServerReply(bool authorized)
        { Interlocked.Exchange(ref serverTicks, DateTime.UtcNow.Ticks); ServerOnline = true; ServerError = null; if (authorized) UploadAuthorized = true; }
        public void ResetServerStatus()
        { Interlocked.Exchange(ref serverTicks, 0); ServerOnline = UploadAuthorized = BufferConfirmed = false; ServerError = null; }
        public bool UsesObsVideo { get { var source = Settings.VideoSources.Active; return Settings.Video && source != null && source.Kind == "obs"; } }
        public bool NeedsObs { get { return UsesObsVideo || Settings.Radio && Settings.AudioSource == "OBS"; } }
        private bool MonitorObs { get { var sources = Settings.VideoSources; return NeedsObs || sources.Items.Any(item =>
            item.Kind == "obs" && item.Enabled && item.Preview && (ShowSourcePreviews || item.Id == sources.Selected)); } }
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> videoDevices =
            new System.Collections.Concurrent.ConcurrentDictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        private volatile string captureDevice;
        public volatile bool ShowSourcePreviews = false;
        private Task workers;
        private volatile int quality = 2;
        private volatile int networkKbps, audioKbps, responseMs;
        private double clockOffset;
        private volatile bool holdVideo;
        private int congestionCount, recoveryCount;
        private string selectedEncoder = "libx264";
        public string ClientId { get; private set; }
        public volatile string QualityReason = I18n.T("کیفیت آغازین");
        public volatile bool BufferConfirmed;
        public volatile bool ServerOnline;
        public volatile string GeneralError;
        public volatile string AudioPeak = "—";
        public bool Paused { get; private set; }
        public bool Running { get { return workers != null && !workers.IsCompleted && run != null && !run.IsCancellationRequested; } }
        public bool Busy { get { return workers != null && !workers.IsCompleted; } }
        public int UploadKbps { get { return networkKbps; } }
        public int AudioKbps { get { return audioKbps; } }
        public int ResponseMs { get { return responseMs; } }
        public string Quality { get { return Settings.VideoQuality == "Original" ? I18n.T("بدون تغییر") : QualityNames[quality]; } }
        private bool AdaptiveQuality { get { return Settings.VideoQuality == "Auto" || Settings.VideoQuality == "Auto1080"; } }
        private int AutomaticCeiling { get { return Settings.VideoQuality == "Auto1080" ? 3 : 2; } }
        public string Encoder { get { return selectedEncoder; } }
        public Settings Settings;
        internal readonly CameraSnapshots Cameras;
        private readonly Func<string, string> inputArguments;
        public DateTime SessionStarted { get; private set; }

        public Engine(Settings settings, Func<string, string> inputArguments = null)
        {
            this.inputArguments = inputArguments;
            Settings = settings;
            Cameras = new CameraSnapshots(settings);
            string clientFile = Path.Combine(Settings.Folder, "client-id.txt");
            ClientId = File.Exists(clientFile) ? File.ReadAllText(clientFile).Trim() : "";
            if (!Regex.IsMatch(ClientId, "^[a-f0-9]{32}$"))
            {
                ClientId = Guid.NewGuid().ToString("N");
                File.WriteAllText(clientFile, ClientId);
            }
            ServicePointManager.DefaultConnectionLimit = Math.Max(8, ServicePointManager.DefaultConnectionLimit);
            Logs = new StudioLogs(Settings.Folder, () => Settings.Token);
            Logs.AdditionalSecrets = () => new[] {Settings.ObsPassword, Settings.GithubToken, Settings.IngestUrl}
                .Concat(Settings.VideoSources.Items.Where(item => item.Kind == "network").Select(item => item.Address))
                .Concat(Settings.Cameras.SelectMany(camera => new[] {camera.Url, camera.OriginalUrl, camera.Username, camera.Password})).ToArray();
            Log(I18n.T("برنامه اجرا شد. نسخه ") + System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
            Task.Run(() => ReportErrors(diagnostics.Token));
        }
        public static long Now() { return (long)(DateTime.UtcNow - Epoch).TotalSeconds; }
        private double ServerNow() { return (DateTime.UtcNow - Epoch).TotalSeconds + clockOffset; }

        public Uri Url(string route)
        {
            var root = new Uri(Settings.Server.TrimEnd('/') + "/");
            if (root.Scheme != "https" && !(root.IsLoopback && root.Scheme == "http"))
                throw new InvalidOperationException(I18n.T("آدرس سرور باید HTTPS باشد."));
            return new Uri(root, route);
        }

        private static Dictionary<string, object> Object(string json)
        { return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json); }

        public async Task RefreshBuffer()
        {
            BufferConfirmed = false;
            double requested = (DateTime.UtcNow - Epoch).TotalSeconds;
            using (var response = await http.GetAsync(Url("api/config")).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var data = Object(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                int value = Convert.ToInt32(data["buffer_seconds"]);
                if (value < 10 || value > 900) throw new InvalidDataException(I18n.T("مقدار بافر سرور نامعتبر است."));
                if (data.ContainsKey("server_time"))
                    clockOffset = Convert.ToDouble(data["server_time"]) - (requested + (DateTime.UtcNow - Epoch).TotalSeconds) / 2;
                if (Settings.Buffer != value)
                {
                    Settings.Buffer = value;
                    Settings.Save();
                }
                BufferConfirmed = true;
                ServerReply(false);
                Log(I18n.T("بافر سرور دریافت شد: ") + value + I18n.T(" ثانیه؛ اختلاف ساعت ") + clockOffset + I18n.T(" ثانیه."), "info", "server");
            }
        }

        public async Task<int> Probe()
        {
            const int size = 128 * 1024;
            var data = new byte[size];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(data);
            var time = Stopwatch.StartNew();
            using (var request = Request("api/probe", new ByteArrayContent(data)))
            using (var response = await http.SendAsync(request).ConfigureAwait(false))
                response.EnsureSuccessStatusCode();
            return (int)(size * 8 / Math.Max(100.0, time.Elapsed.TotalMilliseconds));
        }

        public void Log(string message, string level = "info", string source = "app")
        {
            Logs.Add(level, source, message);
        }

        public void LogException(Exception error, string operation, string source = "app", string context = null)
        {
            string code = Convert.ToString(error.Data["code"]);
            if (String.IsNullOrEmpty(code)) code = FailureCode(error);
            var detail = new StringBuilder();
            detail.AppendLine("Source: " + source).AppendLine("Operation: " + operation).AppendLine("Code: " + code)
                .AppendLine("UTC: " + DateTime.UtcNow.ToString("o")).AppendLine("Process: " + Process.GetCurrentProcess().Id)
                .AppendLine("Thread: " + Thread.CurrentThread.ManagedThreadId).AppendLine("OS: " + Environment.OSVersion)
                .AppendLine("CLR: " + Environment.Version).AppendLine("Context: " + context);
            for (Exception item = error; item != null; item = item.InnerException)
            {
                detail.AppendLine("Exception: " + item.GetType().FullName + "; HResult=0x" + item.HResult.ToString("X8") + "; message=" + item.Message);
                var web = item as WebException; if (web != null) detail.AppendLine("WebExceptionStatus: " + web.Status);
                var socket = item as SocketException; if (socket != null) detail.AppendLine("SocketError: " + socket.SocketErrorCode + "; native=" + socket.NativeErrorCode);
                foreach (System.Collections.DictionaryEntry value in item.Data) detail.AppendLine(Convert.ToString(value.Key) + ": " + Convert.ToString(value.Value));
            }
            detail.AppendLine("Full exception:").AppendLine(error.ToString());
            Logs.Add("error", source, error.Message + "; code=" + code + "; operation=" + operation, detail.ToString(), code, operation);
        }

        public void PrepareReceiver()
        {
            lock (processLock)
            {
                if (!Settings.ManageReceiver) return;
                Settings.ValidateInput();
                if (receiver != null && !receiver.HasExited && ReceiverListening) return;
                if (receiver != null) { Kill(receiver); receiver.Dispose(); receiver = null; }
                ReceiverListening = false;
                ReceiverError = null;
                if (PortAcceptsConnections(Settings.ReceiverPort))
                    throw new IOException(I18n.T("پورت RTMP محلی اشغال است: ") + Settings.ReceiverPort);
                string config = Path.Combine(Settings.Folder, "mediamtx.yml");
                File.WriteAllText(config, "logLevel: warn\nrtsp: false\nrtmp: true\nrtmpAddress: 127.0.0.1:" + Settings.ReceiverPort +
                    "\nhls: false\nwebrtc: false\nsrt: false\nmoq: false\npaths:\n  " + Settings.ObsPath + ":\n    source: publisher\n");
                Log(I18n.T("در حال آماده‌سازی دریافت OBS روی ") + Settings.InputUrl, "info", "obs");
                receiver = StartProcess(MediaMtx, Quote(config), false);
                lifetime.Own(receiver);
                receiver.OutputDataReceived += (s, e) => ReceiverLog(e.Data);
                receiver.ErrorDataReceived += (s, e) => ReceiverLog(e.Data);
                receiver.BeginOutputReadLine();
                receiver.BeginErrorReadLine();
                var deadline = DateTime.UtcNow.AddSeconds(4);
                while (DateTime.UtcNow < deadline)
                {
                    if (receiver.HasExited) throw new IOException(ReceiverError ?? I18n.T("گیرندهٔ RTMP متوقف شد."));
                    if (PortAcceptsConnections(Settings.ReceiverPort))
                    {
                        if (receiver.WaitForExit(60)) throw new IOException(ReceiverError ?? I18n.T("گیرندهٔ RTMP متوقف شد."));
                        ReceiverListening = true; ReceiverError = null;
                        Log(I18n.T("گیرندهٔ RTMP آماده است: ") + Settings.InputUrl, "info", "receiver");
                        return;
                    }
                    Thread.Sleep(40);
                }
                Kill(receiver);
                throw new IOException(I18n.T("باز شدن گیرندهٔ RTMP در مهلت مقرر تأیید نشد."));
            }
        }

        private static bool PortAcceptsConnections(int port)
        {
            using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            {
                try
                {
                    var pending = socket.BeginConnect(IPAddress.Loopback, port, null, null);
                    using (var ready = pending.AsyncWaitHandle) if (!ready.WaitOne(120)) return false;
                    socket.EndConnect(pending); return socket.Connected;
                }
                catch (SocketException) { return false; }
            }
        }

        public void BeginMonitoring()
        {
            if (Interlocked.Exchange(ref monitoring, 1) != 0) return;
            Task.Run(() => MonitorPreview(diagnostics.Token));
            Task.Run(() => MonitorSourcePreviews(diagnostics.Token));
            Task.Run(() => Cameras.Run(diagnostics.Token));
            Task.Run(async () => {
                string lastError = null;
                while (!diagnostics.IsCancellationRequested)
                {
                    try
                    {
                        if (MonitorObs && Settings.ManageReceiver)
                        {
                            PrepareReceiver();
                            lastError = null;
                        }
                        else { ResetReceiver(); ReceiverError = null; }
                    }
                    catch (Exception error)
                    {
                        ReceiverListening = false; ReceiverError = error.Message;
                        if (lastError != error.Message) { Log(error.Message, "error", "receiver"); lastError = error.Message; }
                    }
                    try { await Task.Delay(2500, diagnostics.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { break; }
                }
            });
        }

        public void ResetReceiver()
        {
            lock (processLock)
            {
                if (receiver != null) { Kill(receiver); receiver.Dispose(); receiver = null; }
                ReceiverListening = false;
            }
        }

        public void EnsureObsRunning()
        {
            if (!Settings.AutoLaunchObs || !NeedsObs) return;
            using (var guard = new Mutex(false, "Local\\ZRMM-OBS-Launch"))
            {
                if (!guard.WaitOne(0)) return;
                try
                {
                    foreach (var process in Process.GetProcessesByName("obs64").Concat(Process.GetProcessesByName("obs32")))
                    { process.Dispose(); return; }
                    string executable = Settings.ObsExecutable;
                    if (String.IsNullOrWhiteSpace(executable))
                        executable = new[] {Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)}
                            .Select(folder => Path.Combine(folder, "obs-studio", "bin", "64bit", "obs64.exe")).FirstOrDefault(File.Exists);
                    if (String.IsNullOrEmpty(executable) || !File.Exists(executable))
                        throw new FileNotFoundException(I18n.T("OBS پیدا نشد؛ مسیر فایل اجرایی را در تنظیمات وارد کنید."));
                    using (var process = Process.Start(new ProcessStartInfo(executable, "--minimize-to-tray") {
                        WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(executable)), UseShellExecute = false,
                        CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden }))
                        Log(I18n.T("OBS در پس‌زمینه اجرا شد."), "info", "obs-launch");
                }
                finally { guard.ReleaseMutex(); }
            }
        }

        private void ReceiverLog(string text)
        {
            if (String.IsNullOrEmpty(text)) return;
            bool failed = Regex.IsMatch(text, "ERR|error|failed|address already in use", RegexOptions.IgnoreCase);
            if (failed) { ReceiverListening = false; ReceiverError = text; }
            Log(text, failed ? "error" : "info", "obs");
        }

        public static string Quote(string text)
        {
            // Windows doubles backslashes before quotes and a closing quote.
            return "\"" + Regex.Replace(text, "(\\\\*)\"|(\\\\+)$", m =>
                m.Groups[2].Success ? m.Groups[2].Value + m.Groups[2].Value :
                m.Groups[1].Value + m.Groups[1].Value + "\\\"") + "\"";
        }

        private static Process StartProcess(string file, string arguments, bool input)
        {
            return Process.Start(new ProcessStartInfo(file, arguments)
            {
                CreateNoWindow = true, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = input,
                StandardErrorEncoding = Encoding.UTF8, StandardOutputEncoding = Encoding.UTF8
            });
        }

        public static string ToolOutput(string args, int wait, out bool success)
        {
            using (var process = StartProcess(Ffmpeg, args, false))
            {
            var output = process.StandardOutput.ReadToEndAsync();
                var errors = process.StandardError.ReadToEndAsync();
                success = process.WaitForExit(wait) && process.ExitCode == 0;
                if (!process.HasExited) process.Kill();
                Task.WaitAll(new Task[] {output, errors}, 2500);
                return (output.IsCompleted ? output.Result : "") + (errors.IsCompleted ? errors.Result : "");
            }
        }

        public static List<string> AudioDevices()
        {
            bool ignored;
            string output = ToolOutput("-hide_banner -list_devices true -f dshow -i dummy", 7000, out ignored);
            return Regex.Matches(output, "\"([^\"]+)\"\\s*\\(audio\\)")
                .Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToList();
        }

        public static List<KeyValuePair<string, string>> VideoDevices()
        {
            bool ignored;
            string output = ToolOutput("-hide_banner -list_devices true -f dshow -i dummy", 7000, out ignored);
            return Regex.Matches(output, "\"([^\"]+)\"\\s*\\(video\\)[^\\r\\n]*\\r?\\n[^\\r\\n]*Alternative name \"([^\"]+)\"")
                .Cast<Match>().Select(match => new KeyValuePair<string, string>(match.Groups[2].Value, match.Groups[1].Value)).ToList();
        }

        public string SourcePreviewFile(VideoSource source)
        {
            if (source.Kind == "obs") return PreviewFile;
            // An edited endpoint never inherits an old preview from the previous endpoint.
            using (var digest = SHA256.Create())
            {
                string input = BitConverter.ToString(digest.ComputeHash(Encoding.UTF8.GetBytes(source.Kind + "\n" + source.Address))).Replace("-", "");
                return Path.Combine(Settings.Folder, "SourcePreviews", source.Id + "-" + input.Substring(0, 16) + ".jpg");
            }
        }

        private string VideoInput(VideoSource source)
        {
            switch (source.Kind)
            {
                case "obs": return "-rw_timeout 12000000 -i " + Quote(Settings.InputUrl);
                case "network":
                    bool rtsp = new Uri(source.Address).Scheme.StartsWith("rtsp", StringComparison.Ordinal);
                    return (rtsp ? "-rtsp_transport tcp -timeout 8000000 " : "-rw_timeout 8000000 ") + "-i " + Quote(source.Address);
                case "device": return "-thread_queue_size 256 -f dshow -i " + Quote("video=" + source.Address);
                case "screen":
                    var screen = System.Windows.Forms.Screen.AllScreens.FirstOrDefault(item => item.DeviceName == source.Address);
                    if (screen == null) throw new IOException(I18n.T("نمایشگر انتخاب‌شده در دسترس نیست."));
                    var bounds = screen.Bounds;
                    return "-f gdigrab -framerate 25 -offset_x " + bounds.X + " -offset_y " + bounds.Y +
                        " -video_size " + bounds.Width + "x" + bounds.Height + " -i desktop";
                default: throw new InvalidOperationException(I18n.T("ورودی تصویر معتبر نیست."));
            }
        }

        public static List<string> Encoders()
        {
            var result = new List<string>();
            Parallel.ForEach(new[] {"h264_nvenc", "h264_qsv", "h264_amf"}, encoder =>
            {
                bool works;
                ToolOutput("-hide_banner -loglevel error -f lavfi -i color=s=1280x720:r=25 -frames:v 75 " +
                    "-pix_fmt yuv420p -c:v " + encoder +
                    (encoder == "h264_qsv" ? " -look_ahead 0 -async_depth 1" : "") + " -f null -", 9000, out works);
                if (works) lock (result) result.Add(encoder);
            });
            return new[] {"h264_nvenc", "h264_qsv", "h264_amf"}.Where(result.Contains).ToList();
        }

        public void Start(IList<string> available)
        {
            if (Busy) return;
            if (String.IsNullOrWhiteSpace(Settings.Token))
                throw new InvalidOperationException(I18n.T("کلید ارسال را در تنظیمات وارد کنید."));
            if (!Settings.Radio && !Settings.Video)
                throw new InvalidOperationException(I18n.T("حداقل یکی از خروجی‌های صدا یا تصویر را فعال کنید."));
            if (Settings.Video && Settings.VideoSources.Active == null)
                throw new InvalidOperationException(I18n.T("یک سورس تصویر فعال انتخاب کنید."));
            Url("api/config");
            BeginMonitoring();
            selectedEncoder = Settings.Encoder == "Auto" ? available.FirstOrDefault() ?? "libx264" : Settings.Encoder;
            VideoSetupError = null;
            if (Settings.Video && Settings.VideoQuality != "Original" && selectedEncoder != "libx264" && !available.Contains(selectedEncoder))
            {
                selectedEncoder = "libx264";
                Log(I18n.T("انکودر انتخابی آماده نیست؛ استفاده از CPU."), "warning", "video");
            }
            Settings.Validate();
            ResetQuality();
            congestionCount = recoveryCount = networkKbps = audioKbps = responseMs = 0;
            holdVideo = false;
            Paused = false;
            GeneralError = Audio.CaptureError = Video.CaptureError = Audio.UploadError = Video.UploadError = null;
            Audio.Active = Settings.Radio;
            Video.Active = Settings.Video;
            SessionStarted = DateTime.UtcNow;
            Audio.ClearInput(); Video.ClearInput();
            run = new CancellationTokenSource();
            var token = run.Token;
            var tasks = new List<Task> {Heartbeat(token)};
            if (Settings.Radio) { tasks.Add(Task.Run(() => Capture(Audio, token))); tasks.Add(UploadLoop(Audio, token)); tasks.Add(ArchiveLoop(token)); }
            if (Settings.Video)
            {
                tasks.Add(Task.Run(() => Capture(Video, token)));
                tasks.Add(UploadLoop(Video, token));
            }
            workers = Task.WhenAll(tasks);
            foreach (var task in tasks)
                task.ContinueWith(failed => Log(failed.Exception.ToString(), "error", "workers"),
                    TaskContinuationOptions.OnlyOnFaulted);
            Log(I18n.T("شروع ضبط و ارسال؛ صدا=") + Settings.AudioSource + I18n.T("، تصویر=") + Settings.Video +
                I18n.T("، انکودر=") + selectedEncoder + I18n.T("، طول قطعه=") + Settings.Seconds + I18n.T(" ثانیه."));
        }

        public async Task Stop(bool pause)
        {
            Paused = pause;
            if (run != null) run.Cancel();
            StopChildren();
            if (workers != null)
            {
                try { await workers; } catch (OperationCanceledException) { }
                catch (Exception error) { Log(error.ToString(), "error", "workers"); }
            }
            Audio.Active = Video.Active = false;
            foreach (var track in new[] {Audio, Video})
            {
                track.Recording = track.Sending = pause ? I18n.T("مکث") : I18n.T("متوقف");
                track.State = pause ? "paused" : "stopped";
                track.Fresh = false;
                track.CaptureError = track.UploadError = null;
            }
            GeneralError = null;
            Log(pause ? I18n.T("پخش با درخواست اپراتور مکث شد.") : I18n.T("پخش با درخواست اپراتور متوقف شد."));
            try
            {
                using (var deadline = new CancellationTokenSource(1800))
                    await SendHeartbeat(deadline.Token);
            }
            catch (Exception) { }
        }

        public void Shutdown()
        {
            diagnostics.Cancel();
            Log(I18n.T("برنامه بسته شد."));
            if (run != null) run.Cancel();
            StopChildren();
            lock (processLock)
            {
                if (receiver != null) Kill(receiver);
                if (previewProcess != null) Kill(previewProcess);
            }
            lifetime.Dispose();
            Logs.Dispose();
        }

        private static void Kill(Process process)
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
        }

        private void StopChildren()
        {
            lock (processLock)
                foreach (var process in children) Kill(process);
        }

        private string CaptureArguments(Track track, string output, int level)
        { return CaptureArgumentsForSource(track, output, level, Settings.VideoSources.Active); }

        private string CaptureArgumentsForSource(Track track, string output, int level, VideoSource picture)
        {
            bool video = track == Video;
            string input = video ? VideoInput(picture) : Settings.AudioSource == "OBS" ? "-rw_timeout 12000000 -i " + Quote(Settings.InputUrl) :
                "-thread_queue_size 512 -f dshow -i " + Quote("audio=" + Settings.AudioSource);
            if (inputArguments != null) input = inputArguments(track.Name);
            string encode;
            if (video)
            {
                int height = new[] {360, 480, 720, 1080}[level], rate = VideoRates[level];
                encode = "-map 0:v:0 -an -vf scale=-2:" + height + ",fps=25 -pix_fmt yuv420p -c:v " + selectedEncoder +
                    (selectedEncoder == "libx264" ? " -preset veryfast -threads 4" : "") +
                    (selectedEncoder == "h264_qsv" ? " -look_ahead 0 -async_depth 1" : "") +
                    " -b:v " + rate + "k -maxrate " + rate + "k -bufsize " + (rate * 2) +
                    "k -g 25 -bf 0 -force_key_frames " + Quote("expr:if(isnan(prev_forced_t),1,gte(t,prev_forced_t+1))");
            }
            else
            {
                string delay = Settings.AudioDelay > 0 ? ",adelay=" + Settings.AudioDelay + ":all=1" : "";
                if (Settings.AudioDelay < 0) delay = ",asetpts=PTS-" +
                    (-Settings.AudioDelay / 1000.0).ToString(CultureInfo.InvariantCulture) + "/TB";
                encode = "-map 0:a:0 -vn -af " + Quote("aresample=48000:async=1000" + delay +
                    ",asetnsamples=n=1024:p=0,astats=metadata=1:reset=12,ametadata=print:key=lavfi.astats.Overall.Peak_level") +
                    " -c:a aac -b:a 128k -ac 2";
            }
            if (video && Settings.VideoQuality == "Original")
            {
                if (picture.Kind == "obs") encode = "-map 0:v:0 -an -c:v copy";
                else encode = "-map 0:v:0 -an -vf scale=trunc(iw/2)*2:trunc(ih/2)*2 -pix_fmt yuv420p -c:v libx264 -preset veryfast -threads 4 -crf 20 -bf 0" +
                    " -force_key_frames " + Quote("expr:if(isnan(prev_forced_t),1,gte(t,prev_forced_t+1))");
            }
            string previewOutput = video && picture.Kind == "device" && picture.Preview ?
                " -map 0:v:0 -an -vf " + Quote("setpts=PTS-STARTPTS,fps=1/5,scale=480:-2") +
                " -c:v mjpeg -threads 1 -q:v 4 -f image2 -update 1 -atomic_writing 1 " + Quote(SourcePreviewFile(picture)) : "";
            return "-hide_banner -nostats -loglevel info -progress pipe:2 -stats_period 1 -y -copyts -use_wallclock_as_timestamps 1 " + input + " " + encode +
                " -f segment -segment_time " + Settings.Seconds + (video ? " -segment_atclocktime 1" : "") +
                " -reset_timestamps 0 -segment_format mpegts -segment_format_options mpegts_copyts=1" +
                " -segment_list pipe:1 -segment_list_type csv" +
                " " + Quote(output) + previewOutput;
        }

        private bool SourceStillSelected(VideoSource source)
        {
            var selected = Settings.VideoSources.Active;
            return selected != null && source.Id == selected.Id && source.Kind == selected.Kind && source.Address == selected.Address &&
                (source.Kind != "device" || source.Preview == selected.Preview);
        }

        private void Capture(Track track, CancellationToken token)
        {
            string stageRoot = Path.Combine(Settings.Folder, "Capture", track.Name);
            Directory.CreateDirectory(stageRoot);
            int stalledEncoder = 0;
            foreach (string old in Directory.GetDirectories(stageRoot))
                if (track == Audio) RecoverAudio(old);
                else try { Directory.Delete(old, true); } catch (IOException) { }
            while (!token.IsCancellationRequested)
            {
                bool video = track == Video;
                var picture = video ? Settings.VideoSources.Active : null;
                if (video && picture == null)
                { track.State = "waiting"; token.WaitHandle.WaitOne(200); continue; }
                bool device = video && picture.Kind == "device";
                object deviceLock = device ? videoDevices.GetOrAdd(picture.Address, key => new object()) : null;
                if (video) track.ClearInput();
                string stage = Path.Combine(stageRoot, Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stage);
                // Freeze the server clock mapping for this capture run. Refreshing settings
                // must never move already captured media to a new point on the timeline.
                File.WriteAllText(Path.Combine(stage, "capture-clock.json"), new JavaScriptSerializer().Serialize(new {
                    timing = 3, clock_offset = clockOffset, started = (DateTime.UtcNow - Epoch).TotalSeconds}));
                int profile = quality, closed = 0;
                long changeAt = 0;
                bool outputOpened = false;
                long lastProgress = 0;
                var outputTail = new Queue<string>();
                var outputGate = new object();
                DateTime retriedFiles = DateTime.UtcNow;
                try
                {
                    if (device)
                    {
                        captureDevice = picture.Address;
                        Monitor.Enter(deviceLock);
                        if (token.IsCancellationRequested || !SourceStillSelected(picture)) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(SourcePreviewFile(picture)));
                    }
                    track.Recording = (video ? picture.Kind == "obs" : Settings.AudioSource == "OBS") ? I18n.T("در انتظار OBS") : I18n.T("در حال اتصال به ورودی");
                    track.State = "waiting";
                    Log(I18n.T("شروع FFmpeg؛ ورودی=") + (video ? picture.Name : Settings.AudioSource) +
                        (track == Video ? I18n.T("؛ انکودر=") + selectedEncoder + I18n.T("؛ کیفیت=") + Quality : ""), "info", track.Name);
                    using (var process = StartProcess(Ffmpeg,
                        CaptureArgumentsForSource(track, Path.Combine(stage, "segment-%09d.ts"), profile, picture), true))
                    {
                        lifetime.Own(process);
                        lock (processLock) children.Add(process);
                        try
                        {
                            var lastOutput = DateTime.UtcNow;
                            process.OutputDataReceived += (s, e) =>
                            {
                                if (String.IsNullOrEmpty(e.Data)) return;
                                try
                                {
                                    lastOutput = DateTime.UtcNow;
                                    track.Fresh = true;
                                    track.MarkInput();
                                    track.Recording = I18n.T("فعال");
                                    Interlocked.Increment(ref closed);
                                    QueueSegment(track, stage, e.Data);
                                    if (track == Video && profile != quality) Interlocked.Exchange(ref changeAt, Now());
                                }
                                catch (Exception error)
                                {
                                    track.CaptureError = error.Message;
                                    string tail; lock (outputGate) tail = String.Join(Environment.NewLine, outputTail);
                                    LogException(error, "capture.segment", track.Name, "pid=" + process.Id + "; csv=" + e.Data +
                                        "; input=" + (track == Video || Settings.AudioSource == "OBS" ? Settings.InputUrl : Settings.AudioSource) +
                                        "; encoder=" + (track == Video ? selectedEncoder : "aac") + "; stage=" + stage + "\nFFmpeg:\n" + tail);
                                }
                            };
                            process.ErrorDataReceived += (s, e) =>
                            {
                                if (String.IsNullOrEmpty(e.Data)) return;
                                string progressKey = track == Video ? "frame=" : "out_time_us=";
                                if (e.Data.StartsWith(progressKey, StringComparison.Ordinal))
                                {
                                    long value;
                                    if (Int64.TryParse(e.Data.Substring(progressKey.Length).Trim(), out value) && value > lastProgress)
                                    { lastProgress = value; track.MarkInput(); track.Recording = I18n.T("فعال"); }
                                    return;
                                }
                                if (Regex.IsMatch(e.Data, "^(fps|stream_[0-9]+_[0-9]+_q|bitrate|total_size|out_time|out_time_us|out_time_ms|dup_frames|drop_frames|speed|progress|frame)=")) return;
                                const string peak = "lavfi.astats.Overall.Peak_level=";
                                int index = e.Data.IndexOf(peak, StringComparison.Ordinal);
                                if (track == Audio && index >= 0)
                                    AudioPeak = e.Data.Substring(index + peak.Length).Trim() + " dB";
                                if (index >= 0 || e.Data.Contains("ametadata") || e.Data.Contains("astats")) return;
                                if (e.Data.Contains("Output #0")) outputOpened = true;
                                lock (outputGate)
                                {
                                    outputTail.Enqueue(e.Data);
                                    if (outputTail.Count > 60) outputTail.Dequeue();
                                }
                                if (Regex.IsMatch(e.Data, "error|failed|refused|timed out|could not", RegexOptions.IgnoreCase))
                                    LogException(new IOException(e.Data), "capture.ffmpeg", track.Name,
                                        "pid=" + process.Id + "; stage=" + stage + "; encoder=" + (track == Video ? selectedEncoder : "aac"));
                                else if (e.Data.Contains("Stream #") || e.Data.Contains("Input #") || e.Data.Contains("Output #"))
                                    Log(e.Data, "info", track.Name);
                            };
                            process.BeginOutputReadLine();
                            process.BeginErrorReadLine();
                            while (!token.IsCancellationRequested && !process.WaitForExit(250))
                            {
                                if (track == Audio && (DateTime.UtcNow - retriedFiles).TotalSeconds >= 2)
                                { retriedFiles = DateTime.UtcNow; RetryClosedAudio(stage); }
                                if (Interlocked.Read(ref changeAt) != 0 || video && !SourceStillSelected(picture))
                                {
                                    Interlocked.Exchange(ref changeAt, Now());
                                    process.StandardInput.WriteLine("q");
                                    break;
                                }
                                if ((DateTime.UtcNow - lastOutput).TotalSeconds > Math.Max(25, Settings.Seconds * 4 + 5))
                                {
                                    Log(I18n.T("FFmpeg در مهلت مقرر قطعهٔ کامل تولید نکرد؛ فرایند دوباره اجرا می‌شود."), "error", track.Name);
                                    Kill(process);
                                    break;
                                }
                            }
                            if (!process.WaitForExit(1800)) Kill(process);
                            process.WaitForExit();
                            if (!token.IsCancellationRequested && Interlocked.Read(ref changeAt) == 0)
                            {
                                string detail;
                                lock (outputGate) detail = String.Join(" | ", outputTail);
                                throw new IOException(I18n.T("FFmpeg متوقف شد؛ exit=") + process.ExitCode +
                                    I18n.T("؛ قطعه‌های کامل=") + closed + I18n.T("؛ ") + detail);
                            }
                        }
                        finally { lock (processLock) children.Remove(process); }
                    }
                }
                catch (Exception error)
                {
                    if (!token.IsCancellationRequested)
                    {
                        track.CaptureError = error.Message;
                        track.Fresh = false;
                        track.State = "error";
                        LogException(error, "capture.process", track.Name, "stage=" + stage + "; encoder=" + (track == Video ? selectedEncoder : "aac") +
                            "; closed_segments=" + closed + "; last_progress=" + lastProgress);
                        if (track == Video && Settings.Encoder == "Auto" && selectedEncoder != "libx264" &&
                            outputOpened && closed == 0 && ++stalledEncoder >= 2)
                        {
                            selectedEncoder = "libx264";
                            stalledEncoder = 0;
                            Log(I18n.T("انکودر گرافیکی قطعه تولید نکرد؛ ارسال تصویر با CPU ادامه پیدا می‌کند."), "warning", "video");
                        }
                        token.WaitHandle.WaitOne(1600);
                    }
                }
                finally
                {
                    if (device) { Monitor.Exit(deviceLock); captureDevice = null; }
                    track.Fresh = false;
                    if (track == Audio) RecoverAudio(stage);
                    else try { Directory.Delete(stage, true); } catch (IOException) { }
                }
            }
        }

        private void QueueSegment(Track track, string stage, string csv)
        { lock (track.FileGate) QueueSegmentCore(track, stage, csv); }

        private void QueueSegmentCore(Track track, string stage, string csv)
        {
            var fields = Regex.Match(csv, "(?:^|[/\\\\])((?:segment-[0-9]+|[0-9]{8}_[0-9]{6})\\.ts)\"?,([0-9.]+),([0-9.]+)$");
            if (!fields.Success) throw new InvalidDataException(I18n.T("فهرست قطعهٔ FFmpeg نامعتبر است."));
            double start = Double.Parse(fields.Groups[2].Value, CultureInfo.InvariantCulture);
            double end = Double.Parse(fields.Groups[3].Value, CultureInfo.InvariantCulture);
            string name = fields.Groups[1].Value, source = Path.Combine(stage, name);
            if (track == Audio) File.WriteAllText(source + ".closed.json", new JavaScriptSerializer().Serialize(new {csv = csv}));
            WaitForSegment(source, track.Name, 4000);
            double offset = clockOffset;
            string videoQuality = "";
            string captureClock = Path.Combine(stage, "capture-clock.json");
            if (File.Exists(captureClock))
            {
                var clock = Object(File.ReadAllText(captureClock));
                offset = Convert.ToDouble(clock["clock_offset"], CultureInfo.InvariantCulture);
                double measuredStart, measuredDuration;
                videoQuality = ProbeInterval(source, track == Video ? "v:0" : "a:0", out measuredStart, out measuredDuration);
                // MPEG-TS uses a wrapping 33-bit / 90 kHz clock. The CSV retains the
                // epoch, while the actual first packet supplies the accurate media start.
                start = UnwrapTimestamp(measuredStart, end > 1000000000 ? end : Convert.ToDouble(clock["started"]));
                end = start + measuredDuration;
            }
            // Legacy capture folders used reset timestamps and need their original recovery.
            else if (start == 0 && end > 1000000000)
            {
                double ignored, durationFromMedia;
                if (track == Audio) ProbeAudioPackets(source, out ignored, out durationFromMedia);
                else durationFromMedia = ProbeDuration(source, "v:0");
                start = end - durationFromMedia;
            }
            double duration = end - start;
            if (!(track == Audio ? PositiveDuration(duration) : ValidDuration(duration, Settings.Seconds)))
                throw new InvalidDataException(I18n.T("مدت قطعه نامعتبر است؛ مدت واقعی=") +
                    duration.ToString("0.000", CultureInfo.InvariantCulture) + I18n.T("؛ مدت تنظیم‌شده=") + Settings.Seconds);
            double stamp = start + offset;
            if (track == Audio)
            {
                File.WriteAllText(source + ".timing.json", new JavaScriptSerializer().Serialize(new {stamp = stamp, duration = duration}));
                if (duration > Settings.Seconds * 4 || new FileInfo(source).Length > 16 * 1024 * 1024)
                {
                    try { SplitAudio(source, stamp, duration); track.CaptureError = null; return; }
                    catch (Exception error) { LogException(error, "capture.audio_split", "audio-recovery", "source=" + source + "; original_retained=true"); }
                }
            }
            QueueFile(track, source, stamp, duration, videoQuality);
        }

        private void QueueFile(Track track, string source, double stamp, double duration, string videoQuality = "")
        {
            int seconds = Settings.Seconds;
            string name = Path.GetFileName(source);
            WaitForSegment(source, track.Name, 4000);
            long bytes = new FileInfo(source).Length;
            string destination = Path.Combine(track.Queue, stamp.ToString("F6", CultureInfo.InvariantCulture) + "-" +
                duration.ToString("F6", CultureInfo.InvariantCulture) + "-" + seconds + "-" + Guid.NewGuid().ToString("N") + "-" +
                Epoch.AddSeconds(stamp).ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture) + videoQuality + ".ts");
            MoveClosedSegment(source, destination);
            if (File.Exists(source + ".timing.json")) File.Delete(source + ".timing.json");
            if (File.Exists(source + ".closed.json")) File.Delete(source + ".closed.json");
            track.CaptureError = null;
            Log(I18n.T("قطعه وارد صف شد: ") + Path.GetFileName(destination) + I18n.T("؛ ") +
                bytes + I18n.T(" بایت."), "info", track.Name);
            if (track == Audio && Settings.AudioPriorityEnabled && Directory.EnumerateFiles(track.Queue, "*.ts").Take(Settings.AudioPauseVideoQueue).Count() >= Settings.AudioPauseVideoQueue)
                SetAudioPriority(true);
            if (track == Audio) lock (priorityLock) { if (archiveUpload != null) { AudioArchive.LastFailureCode = "live_audio_priority"; archiveUpload.Cancel(); } }
        }

        internal static bool PositiveDuration(double value)
        { return !Double.IsNaN(value) && !Double.IsInfinity(value) && value > 0; }

        internal static void WaitForSegment(string path, string track, int milliseconds)
        {
            var waited = Stopwatch.StartNew(); Exception last = null; long length = -1; string state = "missing";
            while (true)
            {
                try
                {
                    using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                    {
                        length = file.Length; state = length == 0 ? "empty" : length < 376 ? "too_short" : "ready";
                        if (length >= 376)
                        {
                            int first = file.ReadByte(); file.Position = 188; int next = file.ReadByte();
                            if (first == 0x47 && next == 0x47) return;
                            state = "invalid_transport_header";
                        }
                    }
                    last = new InvalidDataException("Transport stream is not ready: " + state);
                }
                catch (FileNotFoundException error) { state = "missing"; last = error; }
                catch (DirectoryNotFoundException error) { state = "directory_missing"; last = error; }
                catch (IOException error) { state = "locked_or_io_error"; last = error; }
                catch (UnauthorizedAccessException error) { state = "access_denied"; last = error; }
                if (waited.ElapsedMilliseconds >= milliseconds || state == "access_denied")
                {
                    var error = new IOException(I18n.T("آماده‌سازی فایل قطعه ناموفق بود؛ علت: ") + state + "; bytes=" + length +
                        "; waited_ms=" + waited.ElapsedMilliseconds + "; path=" + path, last);
                    error.Data["code"] = "segment_" + state;
                    error.Data["operation"] = "capture.file_ready";
                    error.Data["file"] = path; error.Data["track"] = track;
                    error.Data["bytes"] = length; error.Data["wait_ms"] = waited.ElapsedMilliseconds;
                    throw error;
                }
                Thread.Sleep(25);
            }
        }

        private void SplitAudio(string source, double stamp, double duration)
        {
            string split = Path.Combine(Settings.Folder, "RecoverySplit", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(split);
            try
            {
                string list = Path.Combine(split, "parts.csv");
                using (var process = StartProcess(Ffmpeg, "-hide_banner -loglevel error -nostdin -y -copyts -i " + Quote(source) +
                    " -map 0:a:0 -vn -c:a copy -f segment -segment_time " + Settings.Seconds +
                    " -reset_timestamps 0 -segment_format_options mpegts_copyts=1 -segment_list_type csv -segment_list " +
                    Quote(list) + " " + Quote(Path.Combine(split, "part-%06d.ts")), false))
                {
                    var output = process.StandardOutput.ReadToEndAsync(); var error = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(60000)) { Kill(process); throw new IOException("Audio recovery segmentation timed out"); }
                    if (process.ExitCode != 0) throw new IOException(error.Result);
                }
                var parts = new List<Tuple<string, double, double>>();
                double? firstPart = null;
                foreach (string line in File.ReadLines(list))
                {
                    var match = Regex.Match(line, "^\"?(part-[0-9]+\\.ts)\"?,(-?[0-9.]+),-?[0-9.]+$");
                    if (!match.Success) throw new InvalidDataException("Invalid recovery segment list");
                    string part = Path.Combine(split, match.Groups[1].Value);
                    double start, length;
                    ProbeAudioPackets(part, out start, out length);
                    double partStart = UnwrapTimestamp(start, firstPart ?? start);
                    if (!firstPart.HasValue) firstPart = partStart;
                    parts.Add(Tuple.Create(part, stamp + (partStart - firstPart.Value), length));
                }
                if (parts.Count == 0) throw new InvalidDataException("Audio recovery produced no media");
                foreach (var part in parts) QueueFile(Audio, part.Item1, part.Item2, part.Item3);
                File.Delete(source);
                if (File.Exists(source + ".timing.json")) File.Delete(source + ".timing.json");
                if (File.Exists(source + ".closed.json")) File.Delete(source + ".closed.json");
                Log("Long audio preserved and remuxed without re-encoding: " + duration.ToString("F3", CultureInfo.InvariantCulture) +
                    " s; queued=" + parts.Count, "info", "audio-recovery");
            }
            finally { try { Directory.Delete(split, true); } catch (IOException) { } }
        }

        private void RecoverAudio(string stage)
        {
            foreach (string source in Directory.GetFiles(stage, "*.ts"))
            {
                try
                {
                    if (File.Exists(source + ".closed.json"))
                    {
                        QueueSegment(Audio, stage, Convert.ToString(Object(File.ReadAllText(source + ".closed.json"))["csv"]));
                        continue;
                    }
                    double duration, stamp;
                    string timing = source + ".timing.json";
                    if (File.Exists(timing))
                    {
                        var metadata = Object(File.ReadAllText(timing)); stamp = Convert.ToDouble(metadata["stamp"]);
                        double ignored;
                        ProbeAudioPackets(source, out ignored, out duration);
                    }
                    else
                    {
                        string captureClock = Path.Combine(stage, "capture-clock.json");
                        if (File.Exists(captureClock))
                        {
                            var clock = Object(File.ReadAllText(captureClock)); double measuredStart;
                            ProbeInterval(source, "a:0", out measuredStart, out duration);
                            stamp = UnwrapTimestamp(measuredStart, (File.GetLastWriteTimeUtc(source) - Epoch).TotalSeconds) +
                                Convert.ToDouble(clock["clock_offset"], CultureInfo.InvariantCulture);
                        }
                        else
                        {
                            double ignored;
                            ProbeAudioPackets(source, out ignored, out duration);
                            stamp = (File.GetCreationTimeUtc(source) - Epoch).TotalSeconds + clockOffset;
                        }
                    }
                    if (!PositiveDuration(duration)) throw new InvalidDataException("Audio duration unavailable");
                    if (duration > Settings.Seconds * 4 || new FileInfo(source).Length > 16 * 1024 * 1024) SplitAudio(source, stamp, duration);
                    else QueueFile(Audio, source, stamp, duration);
                    Log("Recovered captured audio after interruption: " + Path.GetFileName(source), "info", "audio-recovery");
                }
                catch (Exception error) { LogException(error, "capture.recovery", "audio-recovery", "source=" + source + "; retained=true"); }
            }
            if (!Directory.EnumerateFiles(stage, "*.ts").Any())
            {
                string captureClock = Path.Combine(stage, "capture-clock.json");
                if (File.Exists(captureClock)) File.Delete(captureClock);
                if (!Directory.EnumerateFileSystemEntries(stage).Any()) Directory.Delete(stage);
            }
        }

        private void RetryClosedAudio(string stage)
        {
            foreach (string metadata in Directory.GetFiles(stage, "*.closed.json"))
            {
                try
                {
                    string source = metadata.Substring(0, metadata.Length - ".closed.json".Length);
                    lock (Audio.FileGate)
                    {
                        if (!File.Exists(metadata)) continue;
                        WaitForSegment(source, "audio", 0);
                        QueueSegment(Audio, stage, Convert.ToString(Object(File.ReadAllText(metadata))["csv"]));
                    }
                }
                catch (IOException) { /* Initial failure already has a detailed report. Retain the file for retry. */ }
                catch (UnauthorizedAccessException) { }
                catch (Exception error) { LogException(error, "capture.closed_retry", "audio-recovery", "metadata=" + metadata); }
            }
        }

        internal static void MoveClosedSegment(string source, string destination)
        {
            // FFmpeg can flush the CSV completion line immediately before Windows releases its file handle.
            // Keep the completed segment intact while that short sharing lock clears.
            var waiting = Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    if (!File.Exists(destination)) File.Move(source, destination);
                    return;
                }
                catch (IOException error)
                {
                    int code = error.HResult & 0xffff;
                    if ((code != 32 && code != 33) || waiting.ElapsedMilliseconds >= 3000) throw;
                    Thread.Sleep(25);
                }
            }
        }

        internal static bool ValidDuration(double duration, int target)
        { return !Double.IsNaN(duration) && !Double.IsInfinity(duration) && duration > 0 && duration - target <= 3 * target + 0.000001; }

        internal static double UnwrapTimestamp(double value, double reference)
        {
            const double period = 8589934592.0 / 90000;
            return value + Math.Round((reference - value) / period) * period;
        }

        private static string ProbeInterval(string path, string stream, out double start, out double duration)
        {
            if (stream == "a:0")
            {
                ProbeAudioPackets(path, out start, out duration);
                return "";
            }
            const string entries = "start_time,duration,width,height,avg_frame_rate";
            using (var probe = StartProcess(Ffprobe, "-v error -select_streams " + stream +
                " -show_entries stream=" + entries + " -of json " + Quote(path), false))
            {
                var output = probe.StandardOutput.ReadToEndAsync(); var error = probe.StandardError.ReadToEndAsync();
                if (!probe.WaitForExit(8000)) { Kill(probe); throw new IOException("Media interval probe timed out"); }
                try
                {
                    if (probe.ExitCode != 0) throw new InvalidDataException(error.Result);
                    var values = (System.Collections.IList)Object(output.Result)["streams"];
                    var media = (Dictionary<string, object>)values[0];
                    start = Double.Parse(Convert.ToString(media["start_time"]), CultureInfo.InvariantCulture);
                    duration = Double.Parse(Convert.ToString(media["duration"]), CultureInfo.InvariantCulture);
                    if (Double.IsNaN(start) || Double.IsInfinity(start) || !PositiveDuration(duration))
                        throw new InvalidDataException("Invalid packet interval");
                    object width, height, frameRate;
                    if (stream != "v:0" || !media.TryGetValue("width", out width) || !media.TryGetValue("height", out height))
                        return "";
                    media.TryGetValue("avg_frame_rate", out frameRate);
                    string rate = Convert.ToString(frameRate, CultureInfo.InvariantCulture) ?? "";
                    return "_V" + width + "x" + height +
                        (Regex.IsMatch(rate, @"\A[0-9]{1,9}/[0-9]{1,9}\z") ? "F" + rate.Replace('/', '_') : "");
                }
                catch (Exception failure)
                {
                    var failureDetail = new InvalidDataException("Media interval probe failed; file=" + path + "; stream=" + stream + "; stderr=" + error.Result, failure);
                    failureDetail.Data["code"] = "media_interval_unavailable"; throw failureDetail;
                }
            }
        }

        internal static void ReadAudioPacketInterval(TextReader input, out double start, out double duration)
        {
            const long clockPeriod = 1L << 33;
            long first = 0, previous = 0, last = 0, end = 0, lastDuration = 0, frameDuration = 0;
            bool found = false;
            string line;
            while ((line = input.ReadLine()) != null)
            {
                if (!line.StartsWith("pts=", StringComparison.Ordinal)) continue;
                int delimiter = line.IndexOf('|');
                long pts;
                if (delimiter < 0 || !Int64.TryParse(line.Substring(4, delimiter - 4), NumberStyles.Integer, CultureInfo.InvariantCulture, out pts))
                    throw new InvalidDataException("Audio packet timestamp unavailable");
                const string key = "|duration=";
                int offset = line.IndexOf(key, StringComparison.Ordinal);
                long length = 0;
                if (offset >= 0)
                {
                    offset += key.Length;
                    int next = line.IndexOf('|', offset);
                    Int64.TryParse(next < 0 ? line.Substring(offset) : line.Substring(offset, next - offset),
                        NumberStyles.Integer, CultureInfo.InvariantCulture, out length);
                }
                if (!found) { first = pts; found = true; }
                else pts += clockPeriod * (long)Math.Round((previous - pts) / (double)clockPeriod);
                long position = pts - first;
                if (length > 0) { frameDuration = length; end = Math.Max(end, position + length); }
                if (position >= last) { last = position; lastDuration = length; }
                previous = pts;
            }
            if (!found || frameDuration <= 0) throw new InvalidDataException("Audio packet duration unavailable");
            // MPEG-TS timestamps are 90 kHz. Keep real PTS gaps and include the final AAC frame.
            start = first / 90000.0;
            duration = Math.Max(end, last + (lastDuration > 0 ? lastDuration : frameDuration)) / 90000.0;
        }

        private static void ProbeAudioPackets(string path, out double start, out double duration)
        {
            using (var probe = StartProcess(Ffprobe, "-v error -select_streams a:0 -show_packets " +
                "-show_entries packet=pts,duration -of compact=p=0 " + Quote(path), false))
            {
                var errors = probe.StandardError.ReadToEndAsync();
                var interval = Task.Run(() => {
                    double first, span;
                    ReadAudioPacketInterval(probe.StandardOutput, out first, out span);
                    return Tuple.Create(first, span);
                });
                try
                {
                    if (!probe.WaitForExit(8000)) { Kill(probe); throw new IOException("Audio packet probe timed out"); }
                    if (probe.ExitCode != 0) throw new InvalidDataException(errors.Result);
                    var measured = interval.GetAwaiter().GetResult();
                    start = measured.Item1; duration = measured.Item2;
                }
                catch (Exception failure)
                {
                    var error = new InvalidDataException("Audio packet interval unavailable; file=" + path, failure);
                    error.Data["code"] = "media_interval_unavailable";
                    throw error;
                }
            }
        }

        private static double ProbeDuration(string path, string stream)
        {
            using (var probe = StartProcess(Ffprobe, "-v error -select_streams " + stream +
                " -show_entries stream=duration -of default=noprint_wrappers=1:nokey=1 " + Quote(path), false))
            {
                var output = probe.StandardOutput.ReadToEndAsync();
                var error = probe.StandardError.ReadToEndAsync();
                if (!probe.WaitForExit(8000)) { Kill(probe); throw new IOException("Media timing probe timed out"); }
                double value;
                if (probe.ExitCode != 0 || !Double.TryParse(output.Result.Split(new[] {'\r', '\n'}, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out value) || value <= 0)
                    throw new InvalidDataException("Media timing probe failed: " + error.Result);
                return value;
            }
        }

        private HttpRequestMessage Request(string route, HttpContent body)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, Url(route));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Settings.Token);
            request.Content = body;
            return request;
        }

        private async Task UploadLoop(Track track, CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                int retryDelay = 300;
                try
                {
                    var files = new DirectoryInfo(track.Queue).GetFiles("*.ts").OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
                    double now = ServerNow();
                    var pending = new List<FileInfo>();
                    foreach (var file in files)
                    {
                        double stamp;
                        if (!Double.TryParse(file.Name.Split('-')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out stamp)) continue;
                        double duration = Double.Parse(Path.GetFileNameWithoutExtension(file.Name).Split('-')[1], CultureInfo.InvariantCulture);
                        if (now - (track == Audio ? stamp + duration : stamp) >= Settings.Buffer + (track == Audio ? 30 : Settings.VideoRetentionSeconds))
                        {
                            if (track == Audio)
                            {
                                MoveClosedSegment(file.FullName, Path.Combine(AudioArchive.Queue, file.Name));
                                Log(I18n.T("مهلت پخش زندهٔ صدا گذشته؛ فایل برای ارسال معوق محفوظ است: ") + file.Name, "error", "audio-backlog");
                            }
                            else
                            {
                                file.Delete(); track.Expired++;
                                Log("Video not uploaded before live deadline; expired: " + file.Name + "; last_reason=" + track.LastFailureCode + "; " + track.LastFailure,
                                    "error", "video-upload");
                            }
                        }
                        else pending.Add(file);
                    }
                    track.Pending = pending.Count;
                    track.Oldest = pending.Count == 0 ? 0 : Math.Max(0, (int)(now - Double.Parse(pending[0].Name.Split('-')[0], CultureInfo.InvariantCulture)));
                    ReportQueue(track);
                    if (track == Audio) SetAudioPriority(ShouldPauseVideo(pending.Count));
                    if (track == Video && Settings.AudioPriorityEnabled && (holdVideo || archiveUpload != null))
                    {
                        track.Sending = I18n.T("اولویت با صدا");
                        track.State = "priority_audio";
                        ReportFailure(track, "audio_priority", "Video upload paused to prioritize audio", null);
                    }
                    else if (pending.Count != 0)
                    {
                        await Upload(track, pending[0], token).ConfigureAwait(false);
                        continue;
                    }
                    else
                    {
                        track.Sending = I18n.T("در انتظار قطعه");
                        track.State = track.Error != null ? "error" : track.Fresh ? "recording" : "waiting";
                    }
                }
                catch (OperationCanceledException) { if (token.IsCancellationRequested) return; }
                catch (Exception error)
                {
                    track.UploadError = error.Message;
                    track.Sending = I18n.T("خطای ارسال");
                    track.State = "error";
                    if (track == Video) Adapt(true);
                    if (!error.Data.Contains("upload_logged")) ReportFailure(track, FailureCode(error), error.Message, null, error);
                    retryDelay = 1200;
                }
                await Task.Delay(retryDelay, token).ConfigureAwait(false);
            }
        }

        private void ReportQueue(Track track)
        {
            if (track.Pending == 0) { track.LastReportedQueue = 0; return; }
            bool noAck = !track.LastAck.HasValue || (DateTime.Now - track.LastAck.Value).TotalSeconds > Math.Max(20, Settings.Seconds * 3);
            if ((track.Pending >= 3 && track.Pending > track.LastReportedQueue || noAck && track.Oldest > 20) && (DateTime.UtcNow - track.LastQueueReport).TotalSeconds >= 15)
            {
                track.LastQueueReport = DateTime.UtcNow; track.LastReportedQueue = track.Pending;
                Log(I18n.T("صف آپلود در انتظار یا در حال افزایش است؛ ") + "track=" + track.Name + "; queue=" + track.Pending + "; oldest=" + track.Oldest +
                    " s; last_reason=" + (track.LastFailureCode ?? "awaiting_ack") + "; detail=" + track.LastFailure,
                    "error", track.Name + "-queue");
            }
        }

        private void ReportFailure(Track track, string code, string detail, string context, Exception error = null)
        {
            bool changed = track.LastFailureCode != code;
            track.LastFailureCode = code; track.LastFailure = detail;
            if (changed || (DateTime.UtcNow - track.LastFailureAt).TotalSeconds >= 15)
            {
                track.LastFailureAt = DateTime.UtcNow;
                if (error == null)
                    Log(I18n.T("آپلود انجام نشد؛ علت: ") + FailureText(code) + "; reason=" + code + "; " + detail + "; queue=" + track.Pending +
                        "; oldest=" + track.Oldest + " s; " + context, "error", track.Name + "-upload");
                else
                {
                    error.Data["code"] = code;
                    LogException(error, "upload." + code, track.Name + "-upload", "reason=" + code + "; " + context +
                        "; queue=" + track.Pending + "; oldest=" + track.Oldest);
                }
            }
        }

        private static string FailureText(string code)
        {
            if (code.StartsWith("http_")) return I18n.T("سرور خطا داد: ") + code.Substring(5);
            if (code == "upload_stalled") return I18n.T("ارسال داده پیشرفت نکرد؛ اتصال یا سرعت ارتباط را بررسی کنید.");
            if (code == "server_ack_timeout") return I18n.T("داده ارسال شد ولی تأیید سرور در مهلت مقرر نرسید.");
            if (code == "network_interface_offline") return I18n.T("اتصال شبکه در دسترس نیست.");
            if (code == "audio_priority" || code == "live_audio_priority") return I18n.T("ارسال موقتاً برای اولویت صدای زنده مکث شد.");
            return code;
        }

        internal static string FailureCode(Exception error)
        {
            for (Exception current = error; current != null; current = current.InnerException)
            {
                var web = current as WebException;
                if (web != null) return "network_" + web.Status.ToString();
                var socket = current as SocketException;
                if (socket != null) return "socket_" + socket.SocketErrorCode.ToString();
            }
            if (!NetworkInterface.GetIsNetworkAvailable()) return "network_interface_offline";
            if (error is UnauthorizedAccessException) return "local_file_access_denied";
            if (error is HttpRequestException) return "destination_unreachable_or_connection_failed";
            return "local_or_protocol_error";
        }

        private async Task ArchiveLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var files = new DirectoryInfo(AudioArchive.Queue).GetFiles("*.ts").OrderBy(file => file.Name, StringComparer.Ordinal).ToArray();
                    AudioArchive.Pending = files.Length;
                    AudioArchive.Oldest = files.Length == 0 ? 0 : Math.Max(0, (int)(ServerNow() - Double.Parse(files[0].Name.Split('-')[0], CultureInfo.InvariantCulture)));
                    if (files.Length > 0 && Audio.Pending <= 1 && Audio.State != "uploading")
                    { await Upload(AudioArchive, files[0], token).ConfigureAwait(false); }
                    else if (files.Length > 0) ReportQueue(AudioArchive);
                }
                catch (OperationCanceledException) { if (token.IsCancellationRequested) return; }
                catch (Exception error) { if (!error.Data.Contains("upload_logged")) ReportFailure(AudioArchive, FailureCode(error), error.Message, "deferred audio retained locally", error); }
                await Task.Delay(1500, token).ConfigureAwait(false);
            }
        }

        private void SetAudioPriority(bool hold)
        {
            lock (priorityLock)
            {
                hold = hold && Settings.AudioPriorityEnabled;
                if (holdVideo == hold) return;
                holdVideo = hold;
                if (hold)
                {
                    ChangeQuality(Math.Max(0, quality - 1), I18n.T("اولویت ارسال صدا"));
                    if (videoUpload != null) videoUpload.Cancel();
                    Log(I18n.T("ارسال تصویر برای تخلیهٔ صف صدا مکث شده است."));
                }
                else Log(I18n.T("ارسال تصویر از سر گرفته شد."));
            }
        }

        internal bool ShouldPauseVideo(int audioQueue)
        {
            return Settings.AudioPriorityEnabled && (audioQueue >= Settings.AudioPauseVideoQueue ||
                holdVideo && audioQueue > Settings.AudioResumeVideoQueue);
        }

        private void ResetQuality()
        {
            quality = AdaptiveQuality ? AutomaticCeiling : Settings.VideoQuality == "Original" ? 2 : Array.IndexOf(QualityNames, Settings.VideoQuality);
            QualityReason = Settings.VideoQuality == "Original" ? I18n.T("ارسال مستقیم ویدئوی فشردهٔ OBS؛ بدون تغییر بیت‌ریت و ابعاد") : AdaptiveQuality ? I18n.T("کیفیت آغازین؛ تنظیم خودکار متناسب با سرعت ارسال") : I18n.T("کیفیت ثابت انتخاب‌شده");
        }

        private void Adapt(bool slow)
        {
            if (!AdaptiveQuality) return;
            if (slow)
            {
                recoveryCount = 0;
                if (++congestionCount >= 2) { ChangeQuality(Math.Max(0, quality - 1), I18n.T("کاهش سرعت ارسال یا رشد صف تصویر")); congestionCount = 0; }
            }
            else
            {
                congestionCount = 0;
                if (quality < AutomaticCeiling && networkKbps > (VideoRates[quality + 1] + 128) * 1.35 &&
                    Video.Pending <= 1 && Audio.Pending <= 1 && ++recoveryCount >= 5)
                { ChangeQuality(quality + 1, I18n.T("پایداری ارتباط و افزایش ظرفیت ارسال")); recoveryCount = 0; }
            }
        }

        private void ChangeQuality(int value, string reason)
        {
            if (!AdaptiveQuality || quality == value) return;
            quality = value;
            QualityReason = reason;
            Log(I18n.T("کیفیت تصویر به ") + Quality + I18n.T(" تغییر کرد؛ ") + reason, "info", "quality");
        }

        private async Task Upload(Track track, FileInfo file, CancellationToken runToken)
        {
            string[] fields = Path.GetFileNameWithoutExtension(file.Name).Split('-');
            bool archive = track == AudioArchive, audio = track != Video;
            if (audio && file.Length > 16 * 1024 * 1024)
            {
                await Task.Run(() => SplitAudio(file.FullName, Double.Parse(fields[0], CultureInfo.InvariantCulture), Double.Parse(fields[1], CultureInfo.InvariantCulture))).ConfigureAwait(false);
                return;
            }
            var stopwatch = Stopwatch.StartNew();
            var linked = CancellationTokenSource.CreateLinkedTokenSource(runToken);
            string interrupted = null;
            long sent = 0, progressAt = DateTime.UtcNow.Ticks;
            int status = 0;
            string uploadId = Guid.NewGuid().ToString("N");
            double stamp = Double.Parse(fields[0], CultureInfo.InvariantCulture);
            int stallSeconds = audio ? 90 : 45;
            track.Attempts++; track.SentBytes = 0;
            using (var watchdog = new Timer(_ => {
                try
                {
                    string reason = !audio && ServerNow() - stamp >= Settings.Buffer + Settings.VideoRetentionSeconds ? "live_deadline_exceeded" :
                        (DateTime.UtcNow - new DateTime(Interlocked.Read(ref progressAt), DateTimeKind.Utc)).TotalSeconds >= stallSeconds ?
                        (Interlocked.Read(ref sent) >= file.Length ? "server_ack_timeout" : "upload_stalled") : null;
                    if (reason != null) { Interlocked.CompareExchange(ref interrupted, reason, null); linked.Cancel(); }
                }
                catch (ObjectDisposedException) { }
            }, null, 1000, 1000))
            {
                lock (priorityLock)
                {
                    if (track == Video) { videoUpload = linked; if (Settings.AudioPriorityEnabled && (holdVideo || archiveUpload != null)) linked.Cancel(); }
                    if (archive) { archiveUpload = linked; if (Settings.AudioPriorityEnabled && videoUpload != null) { Video.LastFailureCode = "audio_priority"; videoUpload.Cancel(); } }
                }
                try
                {
                    track.Sending = I18n.T("در حال ارسال"); track.State = "uploading";
                    using (var input = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read))
                    using (var request = Request("api/upload", new ProgressContent(input, count => {
                        Interlocked.Add(ref sent, count); Interlocked.Exchange(ref progressAt, DateTime.UtcNow.Ticks);
                        Interlocked.Exchange(ref track.SentBytes, Interlocked.Read(ref sent));
                    }, linked.Token)))
                    {
                        request.Content.Headers.ContentType = new MediaTypeHeaderValue("video/mp2t");
                        request.Headers.Add("X-Track", audio ? "audio" : "video");
                        if (!audio) request.Headers.Add("X-Video-Retention", Settings.VideoRetentionSeconds.ToString(CultureInfo.InvariantCulture));
                        request.Headers.Add("X-Start", fields[0]); request.Headers.Add("X-Duration", fields[1]);
                        request.Headers.Add("X-Upload-ID", uploadId);
                        if (!audio && fields.Length == 5)
                        {
                            var quality = Regex.Match(fields[4], @"_V([0-9]{1,5}x[0-9]{1,5})(?:F([0-9]{1,9})_([0-9]{1,9}))?\z");
                            if (quality.Success)
                                request.Headers.Add("X-Video-Quality", quality.Groups[1].Value +
                                    (quality.Groups[2].Success ? "@" + quality.Groups[2].Value + "/" + quality.Groups[3].Value : ""));
                        }
                        if (archive) request.Headers.Add("X-Archive-Only", "1");
                        if (fields.Length >= 3) { request.Headers.Add("X-Timing", "2"); request.Headers.Add("X-Target-Duration", fields[2]); }
                        using (var response = await uploadHttp.SendAsync(request, linked.Token).ConfigureAwait(false))
                        {
                            status = (int)response.StatusCode;
                            if (!response.IsSuccessStatusCode)
                            {
                                string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                                throw new IOException("HTTP " + status + "; " + body.Substring(0, Math.Min(400, body.Length)) + "; file retained");
                            }
                            var receipt = Object(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                            if (Convert.ToBoolean(receipt["accepted"]))
                            {
                                ServerReply(true); track.LastAck = DateTime.Now; track.UploadError = null;
                                track.LastFailure = track.LastFailureCode = null; track.Attempts = 0;
                                int measured = (int)(file.Length * 8 / Math.Max(100.0, stopwatch.Elapsed.TotalMilliseconds));
                                responseMs = (int)stopwatch.ElapsedMilliseconds;
                                if (track == Video)
                                {
                                    networkKbps = networkKbps == 0 ? measured : (networkKbps * 2 + measured) / 3;
                                    Adapt(stopwatch.Elapsed.TotalSeconds > Settings.Seconds * 0.85 || track.Pending > 3);
                                }
                                else if (!archive) audioKbps = audioKbps == 0 ? measured : (audioKbps * 2 + measured) / 3;
                                Log(I18n.T("سرور دریافت را تأیید کرد: ") + file.Name + "; id=" + uploadId + "; " + stopwatch.ElapsedMilliseconds +
                                    " ms; archived=" + (receipt.ContainsKey("archived") && Convert.ToBoolean(receipt["archived"])), "info", track.Name + "-upload");
                            }
                            else
                            {
                                string reason = receipt.ContainsKey("reason") ? Convert.ToString(receipt["reason"]) : "invalid_receipt";
                                ReportFailure(track, "server_" + reason, "Server did not accept upload", "file=" + file.Name + "; id=" + uploadId);
                                if (audio) throw new IOException("Audio not acknowledged; retained for retry: " + reason);
                                if (reason != "expired" && reason != "published") throw new IOException("Invalid upload receipt");
                                track.Expired++;
                            }
                        }
                    }
                    // This is reached only after a durable positive server acknowledgment (or explicit video expiry).
                    file.Delete();
                }
                catch (Exception error)
                {
                    if (runToken.IsCancellationRequested) return;
                    string reason = interrupted ?? (archive && linked.IsCancellationRequested ? "live_audio_priority" :
                        track == Video && linked.IsCancellationRequested && (holdVideo || archiveUpload != null || track.LastFailureCode == "audio_priority") ? "audio_priority" :
                        status >= 400 ? "http_" + status : FailureCode(error));
                    string detail = "file=" + file.Name + "; id=" + uploadId + "; attempt=" + track.Attempts +
                        "; elapsed=" + stopwatch.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) +
                        " s; bytes_sent=" + Interlocked.Read(ref sent) + "/" + file.Length + "; destination=" + Url("api/upload").GetLeftPart(UriPartial.Path);
                    track.UploadError = reason + "; " + error.Message;
                    ReportFailure(track, reason, error.Message, detail, error);
                    if (reason == "audio_priority" || reason == "live_audio_priority") return;
                    var failure = new IOException(reason + "; " + detail + "; " + error.Message, error);
                    failure.Data["upload_logged"] = true;
                    throw failure;
                }
                finally
                {
                    lock (priorityLock) { if (videoUpload == linked) videoUpload = null; if (archiveUpload == linked) archiveUpload = null; }
                    linked.Dispose();
                }
            }
        }

        private void MonitorPreview(CancellationToken token)
        {
            string reported = null;
            while (!token.IsCancellationRequested)
            {
                if (!MonitorObs || Settings.ManageReceiver && !ReceiverListening)
                { token.WaitHandle.WaitOne(500); continue; }
                string input = Settings.InputUrl;
                try
                {
                    Settings.ValidateInput();
                    Process process;
                    lock (processLock)
                    {
                        if (token.IsCancellationRequested) return;
                        process = StartProcess(Ffmpeg, "-hide_banner -loglevel error -nostdin -y -rw_timeout 8000000 -i " + Quote(input) +
                            " -map 0:v:0 -an -sn -dn -vf fps=1/5,scale=480:-2 -c:v mjpeg -threads 1 -q:v 4 -update 1 -atomic_writing 1 -progress pipe:2 -stats_period 1 " + Quote(PreviewFile), false);
                        previewProcess = process; lifetime.Own(process);
                    }
                    using (process)
                    {
                        string lastError = null; long lastFrame = 0;
                        process.OutputDataReceived += (s, e) => { };
                        process.ErrorDataReceived += (s, e) => {
                            string line = e.Data;
                            if (String.IsNullOrEmpty(line)) return;
                            long frame;
                            if (line.StartsWith("frame=") && Int64.TryParse(line.Substring(6).Trim(), out frame))
                            {
                                if (frame > lastFrame)
                                {
                                    lastFrame = frame; Interlocked.Exchange(ref obsInputTicks, DateTime.UtcNow.Ticks);
                                    PreviewError = null;
                                }
                            }
                            else if (!line.Contains("=")) lastError = line.Length > 350 ? line.Substring(0, 350) : line;
                        };
                        process.BeginOutputReadLine(); process.BeginErrorReadLine();
                        while (!process.HasExited && !token.IsCancellationRequested && MonitorObs && input == Settings.InputUrl)
                            token.WaitHandle.WaitOne(250);
                        if (!process.HasExited) Kill(process);
                        process.WaitForExit();
                        lock (processLock) if (previewProcess == process) previewProcess = null;
                        if (!token.IsCancellationRequested && MonitorObs && input == Settings.InputUrl && process.ExitCode != 0)
                            PreviewError = lastError ?? I18n.T("هنوز تصویری از OBS دریافت نشده است.");
                    }
                    if (PreviewError != null && PreviewError != reported) { reported = PreviewError; Log(PreviewError, "warning", "obs-preview"); }
                    if (ObsReceiving) reported = null;
                }
                catch (Exception error)
                {
                    if (!token.IsCancellationRequested)
                    {
                        PreviewError = error.Message;
                        if (reported != PreviewError) { reported = PreviewError; Log(PreviewError, "warning", "obs-preview"); }
                    }
                }
                token.WaitHandle.WaitOne(2000);
            }
        }

        private async Task MonitorSourcePreviews(CancellationToken token)
        {
            using (var limit = new SemaphoreSlim(4))
            {
                while (!token.IsCancellationRequested)
                {
                    var sources = Settings.VideoSources;
                    var previews = sources.Items.Where(item => item.Enabled && item.Preview && item.Kind != "obs" &&
                        (ShowSourcePreviews || item.Id == sources.Selected));
                    await Task.WhenAll(previews.Select(async item => {
                        try
                        {
                            await limit.WaitAsync(token).ConfigureAwait(false);
                            try { await Task.Run(() => ReadSourcePreview(item, token)).ConfigureAwait(false); }
                            finally { limit.Release(); }
                        }
                        catch (OperationCanceledException) { }
                    })).ConfigureAwait(false);
                    if (token.WaitHandle.WaitOne(5000)) break;
                }
            }
        }

        private void ReadSourcePreview(VideoSource source, CancellationToken token)
        {
            var snapshot = Settings.VideoSources;
            if (!snapshot.Items.Contains(source) || (!ShowSourcePreviews && snapshot.Selected != source.Id)) return;
            object deviceLock = source.Kind == "device" ? videoDevices.GetOrAdd(source.Address, key => new object()) : null;
            if (deviceLock != null && (String.Equals(captureDevice, source.Address, StringComparison.OrdinalIgnoreCase) || !Monitor.TryEnter(deviceLock))) return;
            try
            {
                if (token.IsCancellationRequested) return;
                string output = SourcePreviewFile(source);
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                using (var process = StartProcess(Ffmpeg, "-hide_banner -loglevel error -nostdin -y " + VideoInput(source) +
                    " -map 0:v:0 -an -frames:v 1 -vf scale=480:-2 -c:v mjpeg -threads 1 -q:v 4 -f image2 -update 1 -atomic_writing 1 " + Quote(output), false))
                {
                    lifetime.Own(process);
                    process.OutputDataReceived += (s, e) => { };
                    process.ErrorDataReceived += (s, e) => { };
                    process.BeginOutputReadLine(); process.BeginErrorReadLine();
                    var deadline = DateTime.UtcNow.AddSeconds(12);
                    while (!process.WaitForExit(120) && !token.IsCancellationRequested && DateTime.UtcNow < deadline &&
                        !(deviceLock != null && String.Equals(captureDevice, source.Address, StringComparison.OrdinalIgnoreCase))) { }
                    Kill(process);
                    process.WaitForExit();
                }
            }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested && !(error is IOException || error is System.ComponentModel.Win32Exception))
                    LogException(error, "preview.source", "video");
            }
            finally { if (deviceLock != null) Monitor.Exit(deviceLock); }
        }

        private object Pulse()
        {
            var sources = Settings.VideoSources;
            var readObsStreamStatus = ReadObsStreamStatus;
            string obsStreamStatus = "disabled";
            if (Settings.ObsControl && NeedsObs)
                obsStreamStatus = readObsStreamStatus == null ? "unavailable" : readObsStreamStatus();
            return new {
                client_id = ClientId, version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3),
                radio_enabled = Settings.Radio, video_enabled = Settings.Video,
                obs_stream_status = obsStreamStatus,
                obs_panel_version = 1,
                obs_video_receiving = UsesObsVideo && ObsReceiving,
                video_sources = sources.Items.Select(item => new {id = item.Id, name = item.Name, kind = item.Kind, enabled = item.Enabled}).ToArray(),
                selected_video_source = sources.Selected,
                audio = new {recording = Audio.Fresh, state = Audio.State, queue = Audio.Pending, archive_queue = AudioArchive.Pending,
                    failure_code = Audio.LastFailureCode, failure = Audio.LastFailure},
                video = new {recording = Video.Fresh, state = Video.State, queue = Video.Pending,
                    failure_code = Video.LastFailureCode, failure = Video.LastFailure}
            };
        }

        public async Task<RemoteCommand> PollCommand()
        {
            using (var request = Request("api/poll", new StringContent(new JavaScriptSerializer().Serialize(Pulse()),
                Encoding.UTF8, "application/json")))
            using (var response = await http.SendAsync(request, diagnostics.Token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                ServerReply(true);
                var json = Object(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                var command = json["command"] as Dictionary<string, object>;
                return command == null ? null : new RemoteCommand {id = Convert.ToInt64(command["id"]), action = (string)command["action"],
                    source_id = command.ContainsKey("source_id") ? command["source_id"] as string : null,
                    payload = command.ContainsKey("payload") ? command["payload"] as Dictionary<string, object> : null};
            }
        }

        public async Task AcknowledgeCommand(RemoteCommand command)
        {
            var data = new JavaScriptSerializer().Serialize(new {client_id = ClientId, id = command.id,
                ok = command.ok, message = command.message, response = command.response});
            using (var request = Request("api/command-ack", new StringContent(data, Encoding.UTF8, "application/json")))
            using (var response = await http.SendAsync(request, diagnostics.Token).ConfigureAwait(false))
                response.EnsureSuccessStatusCode();
        }

        private async Task SendHeartbeat(CancellationToken token)
        {
            if (String.IsNullOrWhiteSpace(Settings.Token)) return;
            var data = new JavaScriptSerializer().Serialize(Pulse());
            using (var request = Request("api/heartbeat", new StringContent(data, Encoding.UTF8, "application/json")))
            using (var response = await http.SendAsync(request, token).ConfigureAwait(false))
                response.EnsureSuccessStatusCode();
        }

        private async Task Heartbeat(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await SendHeartbeat(token).ConfigureAwait(false);
                    if (!String.IsNullOrWhiteSpace(Settings.Token)) ServerReply(true);
                }
                catch (OperationCanceledException) { if (token.IsCancellationRequested) return; }
                catch (Exception error)
                {
                    ServerError = I18n.T("ارتباط با سرور: ") + error.Message;
                    ServerOnline = false;
                    LogException(error, "server.heartbeat", "server", "destination=" + Settings.Server);
                }
                await Task.Delay(4500, token).ConfigureAwait(false);
            }
        }

        private async Task ReportErrors(CancellationToken token)
        {
            string lastFailure = null;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var entries = Logs.Pending();
                    if (entries.Length == 0) ReportState = I18n.T("خطای ارسال‌نشده‌ای نیست");
                    else if (String.IsNullOrWhiteSpace(Settings.Token)) ReportState = I18n.T("کلید اتصال لازم است");
                    else
                    {
                        var serializer = new JavaScriptSerializer();
                        var batch = new List<StudioLogEntry>(); int bytes = 0;
                        foreach (var entry in entries.Take(Audio.Pending > 1 ? 2 : 10))
                        {
                            int size = Encoding.UTF8.GetByteCount(serializer.Serialize(entry));
                            if (batch.Count > 0 && bytes + size > 32768) break;
                            batch.Add(entry); bytes += size;
                        }
                        var body = serializer.Serialize(new {entries = batch.ToArray()});
                        using (var request = Request("api/errors", new StringContent(body, Encoding.UTF8, "application/json")))
                        using (var response = await reportHttp.SendAsync(request, token).ConfigureAwait(false))
                        {
                            response.EnsureSuccessStatusCode();
                            var receipt = Object(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                            var ids = receipt["accepted_ids"] as System.Collections.IEnumerable;
                            if (ids == null) throw new InvalidDataException(I18n.T("تأیید خطاها از سرور معتبر نیست."));
                            Logs.Acknowledge(ids.Cast<object>().OfType<string>());
                            ReportState = I18n.T("ارسال خطاها به سرور موفق بود");
                            lastFailure = null;
                        }
                    }
                }
                catch (OperationCanceledException) { if (token.IsCancellationRequested) return; }
                catch (Exception error)
                {
                    ReportState = I18n.T("ارسال خطاها ناموفق؛ برای تلاش مجدد ذخیره شده‌اند");
                    if (lastFailure != error.Message)
                    {
                        LogException(error, "diagnostics.report", "diagnostics", "pending=" + Logs.PendingCount);
                        lastFailure = error.Message;
                    }
                }
                try { await Task.Delay(5000, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
        }
    }
}

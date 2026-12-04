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
        public readonly string PreviewFile = Path.Combine(Settings.Folder, "preview.jpg");
        private Process previewProcess;
        private long obsInputTicks;
        public volatile string PreviewError;
        public DateTime? LastObsInput { get { long value = Interlocked.Read(ref obsInputTicks); return value == 0 ? (DateTime?)null : new DateTime(value, DateTimeKind.Utc); } }
        public bool ObsReceiving { get { var time = LastObsInput; return NeedsObs && time.HasValue && (DateTime.UtcNow - time.Value).TotalSeconds < 8; } }
        private readonly HttpClient http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            { Timeout = TimeSpan.FromSeconds(16) };
        private readonly object processLock = new object(), priorityLock = new object();
        private readonly CancellationTokenSource diagnostics = new CancellationTokenSource();
        private readonly HttpClient reportHttp = new HttpClient(new HttpClientHandler {AllowAutoRedirect = false})
            {Timeout = TimeSpan.FromSeconds(5)};
        public readonly StudioLogs Logs;
        public volatile string ReportState = I18n.T("در انتظار");
        private readonly HashSet<Process> children = new HashSet<Process>();
        private CancellationTokenSource run, videoUpload;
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
        public bool NeedsObs { get { return Settings.Video || Settings.Radio && Settings.AudioSource == "OBS"; } }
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
        private readonly Func<string, string> inputArguments;
        public DateTime SessionStarted { get; private set; }

        public Engine(Settings settings, Func<string, string> inputArguments = null)
        {
            this.inputArguments = inputArguments;
            Settings = settings;
            string clientFile = Path.Combine(Settings.Folder, "client-id.txt");
            ClientId = File.Exists(clientFile) ? File.ReadAllText(clientFile).Trim() : "";
            if (!Regex.IsMatch(ClientId, "^[a-f0-9]{32}$"))
            {
                ClientId = Guid.NewGuid().ToString("N");
                File.WriteAllText(clientFile, ClientId);
            }
            ServicePointManager.DefaultConnectionLimit = Math.Max(8, ServicePointManager.DefaultConnectionLimit);
            Logs = new StudioLogs(Settings.Folder, () => Settings.Token);
            Logs.AdditionalSecrets = () => new[] {Settings.ObsPassword, Settings.GithubToken};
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
            Task.Run(async () => {
                string lastError = null;
                while (!diagnostics.IsCancellationRequested)
                {
                    try
                    {
                        if (NeedsObs && Settings.ManageReceiver)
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
            if (Settings.Radio) { tasks.Add(Task.Run(() => Capture(Audio, token))); tasks.Add(UploadLoop(Audio, token)); }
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
        {
            bool video = track == Video;
            bool obs = video || Settings.AudioSource == "OBS";
            string input = obs ? "-rw_timeout 12000000 -i " + Quote(Settings.InputUrl) :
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
            if (video && Settings.VideoQuality == "Original") encode = "-map 0:v:0 -an -c:v copy";
            return "-hide_banner -nostats -loglevel info -progress pipe:2 -stats_period 1 -y -copyts -use_wallclock_as_timestamps 1 " + input + " " + encode +
                " -f segment -segment_time " + Settings.Seconds + " -segment_atclocktime 1" +
                " -reset_timestamps 1 -segment_format mpegts -segment_list pipe:1 -segment_list_type csv" +
                " -strftime 1 " + Quote(output);
        }

        private void Capture(Track track, CancellationToken token)
        {
            string stageRoot = Path.Combine(Settings.Folder, "Capture", track.Name);
            Directory.CreateDirectory(stageRoot);
            int stalledEncoder = 0;
            foreach (string old in Directory.GetDirectories(stageRoot))
                try { Directory.Delete(old, true); } catch (IOException) { }
            while (!token.IsCancellationRequested)
            {
                string stage = Path.Combine(stageRoot, Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stage);
                int profile = quality, closed = 0;
                long changeAt = 0;
                bool outputOpened = false;
                long lastProgress = 0;
                var outputTail = new Queue<string>();
                var outputGate = new object();
                try
                {
                    track.Recording = track == Video || Settings.AudioSource == "OBS" ? I18n.T("در انتظار OBS") : I18n.T("در حال اتصال به ورودی");
                    track.State = "waiting";
                    Log(I18n.T("شروع FFmpeg؛ ورودی=") + (track == Video || Settings.AudioSource == "OBS" ? Settings.InputUrl : Settings.AudioSource) +
                        (track == Video ? I18n.T("؛ انکودر=") + selectedEncoder + I18n.T("؛ کیفیت=") + Quality : ""), "info", track.Name);
                    using (var process = StartProcess(Ffmpeg,
                        CaptureArguments(track, Path.Combine(stage, "%Y%m%d_%H%M%S.ts"), profile), true))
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
                                { track.CaptureError = error.Message; Log(error.Message, "error", track.Name); }
                            };
                            process.ErrorDataReceived += (s, e) =>
                            {
                                if (String.IsNullOrEmpty(e.Data)) return;
                                string progressKey = track == Video ? "frame=" : "out_time_us=";
                                if (e.Data.StartsWith(progressKey, StringComparison.Ordinal))
                                {
                                    long value;
                                    if (Int64.TryParse(e.Data.Substring(progressKey.Length).Trim(), out value) && value > lastProgress)
                                    { lastProgress = value; track.MarkInput(); track.CaptureError = null; track.Recording = I18n.T("فعال"); }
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
                                    if (outputTail.Count > 12) outputTail.Dequeue();
                                }
                                if (Regex.IsMatch(e.Data, "error|failed|refused|timed out|could not", RegexOptions.IgnoreCase))
                                    Log(e.Data, "error", track.Name);
                                else if (e.Data.Contains("Stream #") || e.Data.Contains("Input #") || e.Data.Contains("Output #"))
                                    Log(e.Data, "info", track.Name);
                            };
                            process.BeginOutputReadLine();
                            process.BeginErrorReadLine();
                            while (!token.IsCancellationRequested && !process.WaitForExit(250))
                            {
                                if (Interlocked.Read(ref changeAt) != 0)
                                {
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
                        Log(error.Message, "error", track.Name);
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
                    track.Fresh = false;
                    try { Directory.Delete(stage, true); } catch (IOException) { }
                }
            }
        }

        private void QueueSegment(Track track, string stage, string csv)
        {
            var fields = Regex.Match(csv, "(?:^|[/\\\\])([0-9]{8}_[0-9]{6}\\.ts)\"?,([0-9.]+),([0-9.]+)$");
            if (!fields.Success) throw new InvalidDataException(I18n.T("فهرست قطعهٔ FFmpeg نامعتبر است."));
            double start = Double.Parse(fields.Groups[2].Value, CultureInfo.InvariantCulture);
            double end = Double.Parse(fields.Groups[3].Value, CultureInfo.InvariantCulture);
            string name = fields.Groups[1].Value, source = Path.Combine(stage, name);
            // The segment muxer labels the first absolute-PTS CSV entry as starting at zero.
            // Recover its real start from measured media duration instead of discarding it.
            if (start == 0 && end > 1000000000)
                start = end - ProbeDuration(source, track.Name == "video" ? "v:0" : "a:0");
            double duration = end - start;
            if (!ValidDuration(duration, Settings.Seconds))
                throw new InvalidDataException(I18n.T("مدت قطعه نامعتبر است؛ مدت واقعی=") +
                    duration.ToString("0.000", CultureInfo.InvariantCulture) + I18n.T("؛ مدت تنظیم‌شده=") + Settings.Seconds);
            int seconds = Settings.Seconds;
            double stamp = start + clockOffset;
            if (!File.Exists(source) || new FileInfo(source).Length < 376)
                throw new InvalidDataException(I18n.T("فایل قطعه کامل نشده یا خالی است: ") + name);
            long bytes = new FileInfo(source).Length;
            string destination = Path.Combine(track.Queue, stamp.ToString("F6", CultureInfo.InvariantCulture) + "-" +
                duration.ToString("F6", CultureInfo.InvariantCulture) + "-" + seconds + ".ts");
            MoveClosedSegment(source, destination);
            track.CaptureError = null;
            Log(I18n.T("قطعه وارد صف شد: ") + Path.GetFileName(destination) + I18n.T("؛ ") +
                bytes + I18n.T(" بایت."), "info", track.Name);
            if (track == Audio && Directory.EnumerateFiles(track.Queue, "*.ts").Take(3).Count() >= 3)
                SetAudioPriority(true);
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
                        if (now - stamp >= Settings.Buffer + 30)
                        {
                            file.Delete();
                            track.Expired++;
                            Log(track.Name + " expired: " + file.Name);
                        }
                        else pending.Add(file);
                    }
                    track.Pending = pending.Count;
                    track.Oldest = pending.Count == 0 ? 0 : Math.Max(0, (int)(now - Double.Parse(pending[0].Name.Split('-')[0], CultureInfo.InvariantCulture)));
                    if (track == Audio) SetAudioPriority(pending.Count >= 3 || (holdVideo && pending.Count > 1));
                    if (track == Video && holdVideo)
                    {
                        track.Sending = I18n.T("اولویت با صدا");
                        track.State = "priority_audio";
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
                    Log(error.Message, "error", track.Name + "-upload");
                    retryDelay = 1200;
                }
                await Task.Delay(retryDelay, token).ConfigureAwait(false);
            }
        }

        private void SetAudioPriority(bool hold)
        {
            lock (priorityLock)
            {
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
            var stopwatch = Stopwatch.StartNew();
            CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(runToken);
            double remaining = Double.Parse(fields[0], CultureInfo.InvariantCulture) + Settings.Buffer + 30 - ServerNow();
            linked.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, remaining)));
            lock (priorityLock)
                if (track == Video)
                {
                    videoUpload = linked;
                    if (holdVideo) linked.Cancel();
                }
            try
            {
                track.Sending = I18n.T("در حال ارسال");
                track.State = "uploading";
                using (var input = file.OpenRead())
                using (var request = Request("api/upload", new StreamContent(input)))
                {
                    request.Content.Headers.ContentType = new MediaTypeHeaderValue("video/mp2t");
                    request.Headers.Add("X-Track", track.Name);
                    request.Headers.Add("X-Start", fields[0]);
                    request.Headers.Add("X-Duration", fields[1]);
                    if (fields.Length >= 3)
                    {
                        request.Headers.Add("X-Timing", "2");
                        request.Headers.Add("X-Target-Duration", fields[2]);
                    }
                    using (var response = await http.SendAsync(request, linked.Token).ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode)
                        {
                            string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                            if (body.Length > 500) body = body.Substring(0, 500);
                            throw new IOException("HTTP " + (int)response.StatusCode + I18n.T("؛ فایل ") + file.Name + I18n.T("؛ ") + body);
                        }
                        var receipt = Object(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                        if (Convert.ToBoolean(receipt["accepted"]))
                        {
                            ServerReply(true);
                            track.LastAck = DateTime.Now;
                            track.UploadError = null;
                            int measured = (int)(file.Length * 8 / Math.Max(100.0, stopwatch.Elapsed.TotalMilliseconds));
                            responseMs = (int)stopwatch.ElapsedMilliseconds;
                            if (track == Video)
                            {
                                networkKbps = networkKbps == 0 ? measured : (networkKbps * 2 + measured) / 3;
                                Adapt(stopwatch.Elapsed.TotalSeconds > Settings.Seconds * 0.85 || track.Pending > 3);
                            }
                            else audioKbps = audioKbps == 0 ? measured : (audioKbps * 2 + measured) / 3;
                            Log(I18n.T("سرور دریافت را تأیید کرد: ") + file.Name + I18n.T("؛ ") +
                                stopwatch.ElapsedMilliseconds + " ms.", "info", track.Name + "-upload");
                        }
                        else if (receipt.ContainsKey("reason") && (String)receipt["reason"] == "expired")
                            track.Expired++;
                        else if (!receipt.ContainsKey("reason") || (String)receipt["reason"] != "published")
                            throw new IOException(I18n.T("سرور دریافت قطعه را تأیید نکرد."));
                    }
                }
                file.Delete();
            }
            catch (OperationCanceledException)
            {
                if (!runToken.IsCancellationRequested && !(track == Video && holdVideo))
                    throw new IOException(I18n.T("زمان ارسال قطعه تمام شد."));
            }
            finally
            {
                lock (priorityLock)
                    if (videoUpload == linked) videoUpload = null;
                linked.Dispose();
            }
        }

        private void MonitorPreview(CancellationToken token)
        {
            string reported = null;
            while (!token.IsCancellationRequested)
            {
                if (!NeedsObs || Settings.ManageReceiver && !ReceiverListening)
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
                            " -map 0:v:0 -an -sn -dn -vf fps=1/5,scale=480:-2 -c:v mjpeg -q:v 4 -update 1 -atomic_writing 1 -progress pipe:2 -stats_period 1 " + Quote(PreviewFile), false);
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
                        while (!process.HasExited && !token.IsCancellationRequested && NeedsObs && input == Settings.InputUrl)
                            token.WaitHandle.WaitOne(250);
                        if (!process.HasExited) Kill(process);
                        process.WaitForExit();
                        lock (processLock) if (previewProcess == process) previewProcess = null;
                        if (!token.IsCancellationRequested && NeedsObs && input == Settings.InputUrl && process.ExitCode != 0)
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

        private object Pulse()
        {
            return new {
                client_id = ClientId, version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3),
                radio_enabled = Settings.Radio, video_enabled = Settings.Video,
                audio = new {recording = Audio.Fresh, state = Audio.State, queue = Audio.Pending},
                video = new {recording = Video.Fresh, state = Video.State, queue = Video.Pending}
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
                return command == null ? null : new RemoteCommand {id = Convert.ToInt64(command["id"]), action = (string)command["action"]};
            }
        }

        public async Task AcknowledgeCommand(RemoteCommand command)
        {
            var data = new JavaScriptSerializer().Serialize(new {client_id = ClientId, id = command.id,
                ok = command.ok, message = command.message});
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
                    Log(ServerError, "error", "server");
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
                    else if (Audio.Pending > 1 && Audio.Error == null) ReportState = I18n.T("در انتظار سبک شدن صف صدا");
                    else
                    {
                        var body = new JavaScriptSerializer().Serialize(new {entries = entries});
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
                        Log(I18n.T("ارسال گزارش خطا: ") + error.Message, "warning", "diagnostics");
                        lastFailure = error.Message;
                    }
                }
                try { await Task.Delay(5000, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
        }
    }
}

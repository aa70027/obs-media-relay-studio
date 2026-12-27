using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Zrmm
{
    internal sealed class CameraFrame
    {
        public readonly byte[] Bytes;
        public readonly DateTime Captured;
        public readonly CameraDefinition Source;
        internal CameraFrame(byte[] bytes, CameraDefinition source) { Bytes = bytes; Source = source; Captured = DateTime.UtcNow; }
    }

    internal sealed class CameraSnapshots
    {
        internal const int Limit = 30 * 1024;
        private readonly Settings settings;
        private readonly ConcurrentDictionary<string, CameraFrame> frames = new ConcurrentDictionary<string, CameraFrame>();
        private readonly ConcurrentDictionary<string, string> errors = new ConcurrentDictionary<string, string>();
        private readonly string linkKey = Guid.NewGuid().ToString("N");
        private readonly SemaphoreSlim retrievals = new SemaphoreSlim(2);
        internal string Link(string id) { return "http://127.0.0.1:18743/camera/" + id + ".jpg?key=" + linkKey; }
        internal CameraSnapshots(Settings settings) { this.settings = settings; }
        internal string Error(string id) { string error; return errors.TryGetValue(id, out error) ? error : null; }
        internal CameraFrame Get(string id)
        {
            CameraFrame frame;
            return settings.Cameras.Any(c => c.Id == id && c.Enabled) && frames.TryGetValue(id, out frame) && settings.Cameras.Contains(frame.Source) &&
                (DateTime.UtcNow - frame.Captured).TotalSeconds <= Math.Max(30, settings.CameraIntervalSeconds * 3) ? frame : null;
        }
        internal static byte[] Compress(Stream input)
        {
            using (var original = Image.FromStream(input, false, true))
            {
                if (original.Width < 1 || original.Height < 1 || (long)original.Width * original.Height > 16000000)
                    throw new InvalidDataException(I18n.T("ابعاد تصویر دوربین بیش از حد بزرگ است."));
                double scale = Math.Min(1, Math.Min(960.0 / original.Width, 720.0 / original.Height));
                var codec = ImageCodecInfo.GetImageEncoders().Single(item => item.MimeType == "image/jpeg");
                for (int attempt = 0; attempt < 8; attempt++, scale *= .72)
                using (var bitmap = new Bitmap(Math.Max(32, (int)(original.Width * scale)), Math.Max(24, (int)(original.Height * scale)), PixelFormat.Format24bppRgb))
                {
                    using (var graphics = Graphics.FromImage(bitmap))
                    {
                        graphics.Clear(Color.Black); graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        graphics.DrawImage(original, 0, 0, bitmap.Width, bitmap.Height);
                    }
                    foreach (long quality in new long[] {75, 55, 35, 20, 10})
                    using (var output = new MemoryStream())
                    using (var parameters = new EncoderParameters(1))
                    {
                        parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
                        bitmap.Save(output, codec, parameters);
                        if (output.Length <= Limit) return output.ToArray();
                    }
                }
            }
            throw new InvalidDataException(I18n.T("فشرده‌سازی تصویر تا ۳۰ کیلوبایت ممکن نشد."));
        }
        private async Task Capture(CameraDefinition camera, CancellationToken token)
        {
            var outerToken = token;
            var deadline = CancellationTokenSource.CreateLinkedTokenSource(token); deadline.CancelAfter(8000); token = deadline.Token;
            try
            {
                using (var handler = new HttpClientHandler {AllowAutoRedirect = false,
                    Credentials = camera.Username.Length == 0 ? null : new NetworkCredential(camera.Username, camera.Password)})
                using (var client = new HttpClient(handler) {Timeout = TimeSpan.FromSeconds(8)})
                using (var request = new HttpRequestMessage(HttpMethod.Get, camera.Url))
                {
                    // Some cameras reject the snapshot before authentication unless it has a same-origin referrer.
                    request.Headers.Referrer = new Uri(new Uri(camera.Url).GetLeftPart(UriPartial.Authority) + "/index.html?lang=en");
                    using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                    {
                        response.EnsureSuccessStatusCode();
                        using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var output = new MemoryStream())
                        {
                            byte[] bytes = new byte[16384]; int count;
                            while ((count = await input.ReadAsync(bytes, 0, bytes.Length, token).ConfigureAwait(false)) > 0)
                            {
                                if (output.Length + count > 8 * 1024 * 1024) throw new InvalidDataException(I18n.T("فایل تصویر دوربین بیش از حد بزرگ است."));
                                output.Write(bytes, 0, count);
                            }
                            output.Position = 0;
                            byte[] compressed;
                            await retrievals.WaitAsync(token).ConfigureAwait(false);
                            try { compressed = await Task.Run(() => Compress(output)).ConfigureAwait(false); }
                            finally { retrievals.Release(); }
                            if (settings.Cameras.Contains(camera) && camera.Enabled)
                            {
                                frames[camera.Id] = new CameraFrame(compressed, camera);
                                string ignored; errors.TryRemove(camera.Id, out ignored);
                            }
                        }
                    }
                }
            }
            catch (Exception error)
            {
                if (!outerToken.IsCancellationRequested) errors[camera.Id] = error.GetType().Name;
            }
            finally { deadline.Dispose(); }
        }
        private sealed class CameraWorker
        {
            internal CameraDefinition Camera;
            internal CancellationTokenSource Cancellation;
            internal Task Work;
        }
        private async Task CameraLoop(CameraDefinition camera, CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    var elapsed = Stopwatch.StartNew();
                    await Capture(camera, token).ConfigureAwait(false);
                    while (elapsed.Elapsed.TotalSeconds < Math.Max(2, settings.CameraIntervalSeconds))
                        await Task.Delay(500, token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { }
        }
        internal async Task Run(CancellationToken token)
        {
            var local = Serve(token);
            var workers = new Dictionary<string, CameraWorker>();
            var retired = new List<CameraWorker>();
            try
            {
                while (!token.IsCancellationRequested)
                {
                    var cameras = settings.Cameras;
                    foreach (var key in workers.Keys.Where(key => !cameras.Contains(workers[key].Camera) || !workers[key].Camera.Enabled).ToArray())
                    {
                        var old = workers[key]; old.Cancellation.Cancel(); retired.Add(old); workers.Remove(key);
                        CameraFrame ignored; frames.TryRemove(key, out ignored);
                    }
                    foreach (var camera in cameras.Where(c => c.Enabled && !workers.ContainsKey(c.Id)))
                    {
                        var worker = new CameraWorker {Camera = camera, Cancellation = CancellationTokenSource.CreateLinkedTokenSource(token)};
                        worker.Work = Task.Run(() => CameraLoop(camera, worker.Cancellation.Token)); workers[camera.Id] = worker;
                    }
                    foreach (var finished in retired.Where(w => w.Work.IsCompleted).ToArray())
                    { finished.Cancellation.Dispose(); retired.Remove(finished); }
                    await Task.Delay(500, token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { }
            {
                var remaining = workers.Values.Concat(retired).ToArray();
                foreach (var worker in remaining) worker.Cancellation.Cancel();
                // The caller awaits this task during tests; application shutdown cancels it in the background.
                await Task.WhenAll(remaining.Select(w => w.Work)).ConfigureAwait(false);
                foreach (var worker in remaining) worker.Cancellation.Dispose();
                await local.ConfigureAwait(false);
            }
        }
        private async Task Serve(CancellationToken token)
        {
            var listener = new TcpListener(IPAddress.Loopback, 18743);
            var slots = new SemaphoreSlim(4);
            try
            {
                listener.Start(4);
                using (token.Register(() => listener.Stop()))
                while (!token.IsCancellationRequested)
                {
                    await slots.WaitAsync(token).ConfigureAwait(false);
                    TcpClient client = null;
                    try { client = await listener.AcceptTcpClientAsync().ConfigureAwait(false); }
                    catch { slots.Release(); throw; }
                    var work = Task.Run(() => {
                        try { Respond(client); }
                        finally { client.Dispose(); slots.Release(); }
                    });
                }
            }
            catch (Exception) { /* Camera preparation and the authenticated server relay remain available if the local port is occupied. */ }
            finally { listener.Stop(); }
        }
        private void Respond(TcpClient client)
        {
            client.ReceiveTimeout = client.SendTimeout = 2000;
            try
            {
                using (var stream = client.GetStream())
                {
                    var request = new StringBuilder(); int value;
                    while (request.Length < 4096 && (value = stream.ReadByte()) >= 0)
                    {
                        request.Append((char)value);
                        if (request.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal)) break;
                    }
                    var match = System.Text.RegularExpressions.Regex.Match(request.ToString(), "^GET /camera/([a-f0-9]{32})\\.jpg\\?key=([a-f0-9]{32}) HTTP/1\\.[01]\\r\\n");
                    var frame = match.Success && match.Groups[2].Value == linkKey ? Get(match.Groups[1].Value) : null;
                    byte[] data = frame == null ? Encoding.UTF8.GetBytes("Snapshot unavailable") : frame.Bytes;
                    byte[] headers = Encoding.ASCII.GetBytes("HTTP/1.1 " + (frame == null ? "404 Not Found" : "200 OK") +
                        "\r\nContent-Type: " + (frame == null ? "text/plain" : "image/jpeg") + "\r\nCache-Control: no-store\r\nConnection: close\r\nContent-Length: " + data.Length + "\r\n\r\n");
                    stream.Write(headers, 0, headers.Length); stream.Write(data, 0, data.Length);
                }
            }
            catch (IOException) { }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Zrmm
{
    internal static class ClientSettings
    {
        internal static readonly string[] Fields = {
            "AudioSource", "Encoder", "Seconds", "AudioDelay", "AudioPauseVideoQueue", "AudioResumeVideoQueue", "VideoRetentionSeconds",
            "ObsPort", "ReceiverPort", "AudioPriorityEnabled", "AutoStart", "Video", "Radio", "Notifications", "RunAtLogin", "ObsControl",
            "ManageReceiver", "AutoLaunchObs", "Language", "VideoQuality", "ObsExecutable", "ObsHost", "ObsPath", "IngestUrl", "ObsPassword", "VideoSources", "Cameras"};
        internal static Dictionary<string, object> Export(Settings settings)
        { return Fields.ToDictionary(name => name, name => typeof(Settings).GetField(name).GetValue(settings)); }
        internal static Settings Import(Settings settings, Dictionary<string, object> values)
        {
            if (values == null || values.Count != Fields.Length || Fields.Any(name => !values.ContainsKey(name)))
                throw new InvalidDataException(I18n.T("فهرست تنظیمات کلاینت کامل یا معتبر نیست."));
            var json = new JavaScriptSerializer();
            var target = json.Deserialize<Dictionary<string, object>>(json.Serialize(settings));
            foreach (string field in Fields) target[field] = values[field];
            var result = json.Deserialize<Settings>(json.Serialize(target));
            result.Validate(); result.VideoSources.Validate(); result.ValidateInput();
            if (result.Video && result.VideoSources.Active == null) throw new InvalidDataException(I18n.T("یک سورس تصویر فعال انتخاب کنید."));
            if (result.ObsControl) result.ValidateObs();
            return result;
        }
    }
    internal sealed class WindowsPolicy
    {
        public string mode { get; set; }
        public long revision { get; set; }
        public Dictionary<string, object> settings { get; set; }
    }
    internal sealed class SnapshotRequest
    {
        public string id { get; set; }
        public string camera_id { get; set; }
        public string source_key { get; set; }
    }
    internal sealed class AgentReply
    {
        public WindowsPolicy policy { get; set; }
        public SnapshotRequest[] camera_requests { get; set; }
        public SnapshotRequest[] input_preview_requests { get; set; }
        public string read_request { get; set; }
        public int camera_interval_seconds { get; set; }
        public CameraDefinition[] camera_defaults { get; set; }
    }
    internal sealed partial class StudioForm
    {
        private readonly HttpClient clientSettingsHttp = new HttpClient {Timeout = TimeSpan.FromSeconds(10)};
        private bool syncingClientSettings, applyingClientSettings, reportClientSettings = true;
        private DateTime lastClientSettingsPoll;
        private string readClientSettingsRequest, clientPolicyError = "";
        private long failedClientRevision = -1;
        private readonly string inputPreviewSession = Guid.NewGuid().ToString("N");

        private string InputPreviewKey()
        {
            var source = settings.VideoSources.Active;
            if (source == null || !source.Enabled || !source.Preview) return "";
            string value = inputPreviewSession + "\n" + source.Id + "\n" + source.Kind + "\n" + source.Address + "\n" +
                engine.SourcePreviewFile(source) + "\n" + settings.IngestUrl + "\n" + settings.ObsHost + "\n" + settings.ObsPath + "\n" + settings.ReceiverPort;
            using (var hash = System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "").ToLowerInvariant();
        }

        private async Task SendRequestedInputPreview(SnapshotRequest request)
        {
            string key = InputPreviewKey();
            if (String.IsNullOrEmpty(key) || key != request.source_key || closing) return;
            var source = settings.VideoSources.Active;
            if (!PaintFrame(preview, source, ref previewStamp) || preview.Image == null) return;
            DateTime captured = File.GetLastWriteTimeUtc(engine.SourcePreviewFile(source));
            byte[] jpeg;
            using (var copy = new System.Drawing.Bitmap(preview.Image))
                jpeg = await Task.Run(() => {
                    using (var image = new MemoryStream()) {
                        copy.Save(image, System.Drawing.Imaging.ImageFormat.Png); image.Position = 0;
                        return CameraSnapshots.Compress(image);
                    }
                });
            if (closing || InputPreviewKey() != key || (DateTime.UtcNow - captured).TotalSeconds > 30) return;
            await AgentRequest("api/input-preview-upload", new {id = request.id, client_id = engine.ClientId, source_key = key,
                age_seconds = Math.Max(0, (DateTime.UtcNow - captured).TotalSeconds), image = Convert.ToBase64String(jpeg)});
        }

        private async Task<string> AgentRequest(string route, object value)
        {
            var uri = engine.Url(route);
            using (var request = new HttpRequestMessage(HttpMethod.Post, uri))
            {
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", settings.Token);
                request.Content = new StringContent(new JavaScriptSerializer().Serialize(value), Encoding.UTF8, "application/json");
                using (var response = await clientSettingsHttp.SendAsync(request).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
            }
        }
        private async Task SyncClientSettings(bool startup = false)
        {
            if (closing || syncingClientSettings || stopInProgress || controllingObs || settings.Token.Length == 0 ||
                !startup && (!detected || (DateTime.UtcNow - lastClientSettingsPoll).TotalSeconds < 3)) return;
            syncingClientSettings = true; lastClientSettingsPoll = DateTime.UtcNow;
            try
            {
                var response = await AgentRequest("api/client-agent", new {
                    client_id = engine.ClientId, version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3),
                    cameras = settings.Cameras, applied_revision = startup ? -1 : settings.RemoteRevision, error = clientPolicyError,
                    input_preview_supported = true, input_preview_key = InputPreviewKey(),
                    settings = reportClientSettings || readClientSettingsRequest != null ? ClientSettings.Export(settings) : null,
                    read_request = readClientSettingsRequest, camera_initialized = settings.CameraConfigured});
                if (closing) return;
                var reply = new JavaScriptSerializer().Deserialize<AgentReply>(response);
                reportClientSettings = false; readClientSettingsRequest = reply.read_request;
                bool changed = false;
                if (reply.camera_interval_seconds >= 2 && reply.camera_interval_seconds <= 300 && settings.CameraIntervalSeconds != reply.camera_interval_seconds)
                { settings.CameraIntervalSeconds = reply.camera_interval_seconds; changed = true; }
                if (!settings.CameraConfigured && reply.camera_defaults != null)
                {
                    foreach (var camera in reply.camera_defaults) camera.Validate();
                    settings.Cameras = reply.camera_defaults; settings.CameraConfigured = true; changed = true;
                    RefreshCameras(); reportClientSettings = true;
                }
                var policy = reply.policy;
                if (policy != null && policy.mode == "server")
                {
                    if (policy.settings != null && policy.revision != failedClientRevision && (startup || policy.revision != settings.RemoteRevision))
                        await ApplyClientSettings(policy, startup);
                    else if (!settings.ManagedByServer) { settings.ManagedByServer = true; changed = true; }
                }
                else if (policy != null && policy.mode == "client")
                {
                    failedClientRevision = -1;
                    if (settings.ManagedByServer) { settings.ManagedByServer = false; settings.RemoteRevision = policy.revision; changed = true; }
                }
                if (changed) settings.Save();
                UpdateManagedControls();
                if (reply.input_preview_requests != null)
                    foreach (var request in reply.input_preview_requests.Take(16)) {
                        await SendRequestedInputPreview(request);
                        if (closing) return;
                    }
                if (reply.camera_requests != null)
                    foreach (var request in reply.camera_requests.Take(16))
                    {
                        var frame = engine.Cameras.Get(request.camera_id);
                        if (frame == null) continue;
                        await AgentRequest("api/camera-upload", new {id = request.id, client_id = engine.ClientId, camera_id = request.camera_id,
                            age_seconds = (DateTime.UtcNow - frame.Captured).TotalSeconds,
                            image = Convert.ToBase64String(frame.Bytes)});
                        if (closing) return;
                    }
                if (failedClientRevision < 0) clientPolicyError = "";
            }
            catch (Exception error)
            {
                if (!closing && clientPolicyError != error.Message)
                { clientPolicyError = error.Message; engine.LogException(error, "ui.client-settings", "settings"); }
            }
            finally { syncingClientSettings = false; }
        }

        private async Task ApplyClientSettings(WindowsPolicy policy, bool startup)
        {
            Settings candidate;
            try { candidate = ClientSettings.Import(settings, policy.settings); }
            catch { failedClientRevision = policy.revision; throw; }
            var previous = settings.Copy(); bool wasRunning = engine.Running, wasPaused = engine.Paused;
            applyingClientSettings = stopInProgress = true; if (wasRunning || engine.Busy) updateInstallAllowed = false;
            try
            {
                if (engine.Busy) await engine.Stop(wasPaused);
                if (closing) return;
                if (wasRunning && settings.ObsControl && UsesObs) await ControlObs(false);
                candidate.ManagedByServer = true; candidate.RemoteRevision = policy.revision; candidate.CameraConfigured = true;
                candidate.Save(); settings.Restore(candidate);
                engine.ResetReceiver(); await obsClient.Disconnect(); controlWarning = null;
                ApplyStartupRegistration(); ReloadClientInputs();
                if (wasRunning && (settings.Radio || settings.Video))
                {
                    engine.Start(gpu); if (settings.ObsControl && UsesObs) BeginObsControl(true);
                }
                I18n.Current = settings.Language; I18n.Apply(this); logRevision = -1;
                failedClientRevision = -1; reportClientSettings = true;
                engine.Log(I18n.T("تنظیمات جدید از سرور دریافت و اعمال شد."), "info", "settings");
            }
            catch
            {
                failedClientRevision = policy.revision;
                settings.Restore(previous); settings.Save(); ReloadClientInputs();
                if (wasRunning && !engine.Busy) { engine.Start(gpu); if (settings.ObsControl && UsesObs) BeginObsControl(true); }
                throw;
            }
            finally { applyingClientSettings = stopInProgress = false; }
        }
        private void ApplyStartupRegistration()
        {
            using (var key = Registry.CurrentUser.CreateSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run"))
            {
                if (settings.RunAtLogin) key.SetValue("ZRMM Studio", Engine.Quote(Application.ExecutablePath) + " --tray");
                else key.DeleteValue("ZRMM Studio", false);
            }
        }
        private bool SaveConnectionOnly()
        {
            var previous = settings.Copy();
            try
            {
                settings.Server = endpoint.Text.Trim(); settings.Token = token.Text.Trim();
                settings.UpdateSource = Convert.ToString(updateSource.SelectedItem);
                settings.GithubRepository = githubRepo.Text.Trim(); settings.GithubToken = githubToken.Text.Trim();
                settings.UpdateServer = updateServer.Text.Trim(); settings.Validate();
                if (previous.Server != settings.Server || previous.Token != settings.Token)
                { settings.RemoteRevision = 0; failedClientRevision = -1; engine.ResetServerStatus(); lastClientSettingsPoll = DateTime.MinValue; }
                settings.Save(); reportClientSettings = true;
                banner.Text = I18n.T("تنظیمات اتصال ذخیره شد؛ سایر تنظیمات از سرور مدیریت می‌شوند.");
                return true;
            }
            catch (Exception error) { settings.Restore(previous); banner.Text = error.Message; return false; }
        }
        private void ReloadClientInputs()
        {
            source.Text = settings.AudioSource;
            if (!encoder.Items.Contains(settings.Encoder)) encoder.Items.Add(settings.Encoder);
            encoder.SelectedItem = settings.Encoder; duration.SelectedItem = settings.Seconds; sync.Value = settings.AudioDelay;
            pauseVideoQueue.Value = settings.AudioPauseVideoQueue; resumeVideoQueue.Value = settings.AudioResumeVideoQueue;
            videoRetention.Value = settings.VideoRetentionSeconds; audioPriority.Checked = settings.AudioPriorityEnabled;
            launch.Checked = settings.AutoStart; radio.Checked = settings.Radio; picture.Checked = settings.Video;
            language.SelectedItem = settings.Language; qualityMode.SelectedItem = settings.VideoQuality;
            notifications.Checked = settings.Notifications; obsControl.Checked = settings.ObsControl;
            autoLaunchObs.Checked = settings.AutoLaunchObs; obsExecutable.Text = settings.ObsExecutable; runAtLogin.Checked = settings.RunAtLogin;
            obsHost.Text = settings.ObsHost; obsPort.Value = settings.ObsPort; obsPassword.Text = settings.ObsPassword;
            manageReceiver.Checked = settings.ManageReceiver; receiverPort.Value = settings.ReceiverPort;
            obsPath.Text = settings.ObsPath; ingest.Text = settings.IngestUrl;
            RefreshSourceControls(); RefreshCameras(); UpdateManagedControls();
        }
        private void UpdateManagedControls()
        {
            bool editable = !settings.ManagedByServer && !applyingClientSettings;
            for (int i = 1; i < settingsTabs.TabPages.Count - 1; i++) settingsTabs.TabPages[i].Enabled = editable;
            duration.Enabled = editable;
            if (dashboardSource != null) dashboardSource.Enabled = editable && dashboardSource.Items.Count > 0;
            if (addSource != null) addSource.Enabled = editable && settings.VideoSources.Items.Length < VideoSourceList.Limit;
            if (editable) pauseVideoQueue.Enabled = resumeVideoQueue.Enabled = audioPriority.Checked;
        }
    }
}

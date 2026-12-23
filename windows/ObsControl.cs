using System;
using System.Collections.Generic;
using System.Collections;
using System.Linq;
using System.IO;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Zrmm
{
    internal sealed class ObsControl : IDisposable
    {
        private readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        public volatile bool Connected, Streaming, Reconnecting;
        private long lastStatusTicks;
        public volatile string Error;
        public volatile string Stage = "idle";
        private bool disposed;
        private ClientWebSocket socket;
        private Settings connection;

        public string StreamStatus
        {
            get
            {
                long updated = Interlocked.Read(ref lastStatusTicks);
                if (!Connected || DateTime.UtcNow.Ticks - updated > TimeSpan.FromSeconds(15).Ticks)
                    return "unavailable";
                return Reconnecting ? "reconnecting" : Streaming ? "active" : "stopped";
            }
        }

        private static string Hash(string value)
        { using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(value))); }

        private async Task Send(ClientWebSocket socket, object value, CancellationToken token)
        {
            byte[] data = Encoding.UTF8.GetBytes(json.Serialize(value));
            await socket.SendAsync(new ArraySegment<byte>(data), WebSocketMessageType.Text, true, token).ConfigureAwait(false);
        }

        private async Task<Dictionary<string, object>> Receive(ClientWebSocket socket, CancellationToken token)
        {
            using (var output = new MemoryStream())
            {
                var buffer = new byte[4096];
                WebSocketReceiveResult part;
                do
                {
                    part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token).ConfigureAwait(false);
                    if (part.MessageType == WebSocketMessageType.Close)
                    {
                        int code = part.CloseStatus.HasValue ? (int)part.CloseStatus.Value : 0;
                        if (code == 4009) throw new IOException(I18n.T("رمز WebSocket در OBS و برنامه یکسان نیست.") + " (4009)");
                        throw new IOException(I18n.T("OBS اتصال کنترلی را بست؛ کد ") + code);
                    }
                    if (part.MessageType != WebSocketMessageType.Text || output.Length + part.Count > 65536)
                        throw new InvalidDataException(I18n.T("پاسخ OBS معتبر نیست."));
                    output.Write(buffer, 0, part.Count);
                } while (!part.EndOfMessage);
                return json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(output.ToArray()));
            }
        }

        private async Task<Dictionary<string, object>> Request(ClientWebSocket socket, string name, CancellationToken token,
            Dictionary<string, object> fields = null)
        {
            string id = Guid.NewGuid().ToString("N");
            await Send(socket, new {op = 6, d = new {requestType = name, requestId = id,
                requestData = fields ?? new Dictionary<string, object>()}}, token).ConfigureAwait(false);
            while (true)
            {
                var result = await Receive(socket, token).ConfigureAwait(false);
                if (Convert.ToInt32(result["op"]) != 7) continue;
                var data = (Dictionary<string, object>)result["d"];
                if (Convert.ToString(data["requestId"]) != id) continue;
                var status = (Dictionary<string, object>)data["requestStatus"];
                if (!Convert.ToBoolean(status["result"]))
                    throw new IOException(I18n.T("فرمان OBS ناموفق بود: ") + name + " (" + status["code"] + ")");
                return data.ContainsKey("responseData") ? (Dictionary<string, object>)data["responseData"] : new Dictionary<string, object>();
            }
        }

        public async Task Refresh(Settings settings) { await Execute(settings, null).ConfigureAwait(false); }
        public async Task SetStreaming(Settings settings, bool active) { await Execute(settings, active).ConfigureAwait(false); }
        public async Task SetStreaming(Settings settings, bool active, CancellationToken token) { await Execute(settings, active, token).ConfigureAwait(false); }
        public Task<Dictionary<string, object>> Panel(Settings settings, Dictionary<string, object> command)
        { return Execute(settings, null, default(CancellationToken), command); }

        private async Task<Dictionary<string, object>> Execute(Settings settings, bool? desired,
            CancellationToken cancel = default(CancellationToken), Dictionary<string, object> panel = null)
        {
            settings = settings.Copy();
            await gate.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                if (disposed) throw new ObjectDisposedException("ObsControl");
                settings.ValidateObs();
                using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                {
                    deadline.CancelAfter(panel == null ? 6500 : 12000);
                    var token = deadline.Token;
                    if (socket != null && (socket.State != WebSocketState.Open || connection == null ||
                        connection.ObsHost != settings.ObsHost || connection.ObsPort != settings.ObsPort || connection.ObsPassword != settings.ObsPassword))
                        await CloseConnection().ConfigureAwait(false);
                    if (socket == null)
                    {
                    Stage = "connecting";
                    socket = new ClientWebSocket();
                    socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
                    await socket.ConnectAsync(new UriBuilder("ws", settings.ObsHost, settings.ObsPort).Uri, token).ConfigureAwait(false);
                    Stage = "authenticating";
                    var hello = await Receive(socket, token).ConfigureAwait(false);
                    if (Convert.ToInt32(hello["op"]) != 0) throw new InvalidDataException(I18n.T("پاسخ OBS معتبر نیست."));
                    var data = (Dictionary<string, object>)hello["d"];
                    var identity = new Dictionary<string, object> {{"rpcVersion", 1}, {"eventSubscriptions", 0}};
                    if (data.ContainsKey("authentication"))
                    {
                        var auth = (Dictionary<string, object>)data["authentication"];
                        identity["authentication"] = Hash(Hash(settings.ObsPassword + auth["salt"]) + auth["challenge"]);
                    }
                    await Send(socket, new {op = 1, d = identity}, token).ConfigureAwait(false);
                    var identified = await Receive(socket, token).ConfigureAwait(false);
                    if (Convert.ToInt32(identified["op"]) != 2) throw new IOException(I18n.T("احراز هویت OBS انجام نشد."));
                    connection = settings;
                    }
                    Connected = true;
                    Stage = "connected";
                    var state = await Request(socket, "GetStreamStatus", token).ConfigureAwait(false);
                    ReadState(state);
                    if (desired.HasValue && Streaming != desired.Value)
                    {
                        await Request(socket, desired.Value ? "StartStream" : "StopStream", token).ConfigureAwait(false);
                        do
                        {
                            await Task.Delay(200, token).ConfigureAwait(false);
                            ReadState(await Request(socket, "GetStreamStatus", token).ConfigureAwait(false));
                        } while (Streaming != desired.Value || desired.Value && Reconnecting);
                    }
                    if (desired == true && Reconnecting) throw new IOException(I18n.T("OBS در حال اتصال مجدد است."));
                    var result = panel == null ? null : await ReadPanel(socket, panel, token).ConfigureAwait(false);
                    Error = null;
                    // Reuse the authenticated session for polls and commands; OBS no longer sees a disconnect on every poll.
                    return result;
                }
            }
            catch (Exception error)
            {
                var failed = socket; socket = null; connection = null;
                if (failed != null) { failed.Abort(); failed.Dispose(); }
                Connected = false;
                var socketError = error as WebSocketException;
                string detail = error.InnerException == null ? error.Message : error.InnerException.Message;
                Error = (error is OperationCanceledException ? I18n.T("زمان اتصال به OBS تمام شد.") : detail) +
                    " · " + settings.ObsHost + ":" + settings.ObsPort + (socketError == null ? "" : " · " + socketError.WebSocketErrorCode);
                Stage = "error";
                throw new IOException(I18n.T("اتصال OBS: ") + Error, error);
            }
            finally { gate.Release(); }
        }

        private async Task<List<Dictionary<string, object>>> SceneItems(ClientWebSocket connection, string scene,
            CancellationToken token, bool group = false)
        {
            var data = await Request(connection, group ? "GetGroupSceneItemList" : "GetSceneItemList", token,
                new Dictionary<string, object> {{"sceneName", scene}}).ConfigureAwait(false);
            var result = new List<Dictionary<string, object>>();
            foreach (Dictionary<string, object> item in ((IList)data["sceneItems"]).Cast<Dictionary<string, object>>().Reverse())
            {
                string name = Convert.ToString(item["sourceName"]);
                string kind = item.ContainsKey("inputKind") ? Convert.ToString(item["inputKind"]) : "";
                bool isGroup = item.ContainsKey("isGroup") && Convert.ToBoolean(item["isGroup"]);
                var children = !group && isGroup ? await SceneItems(connection, name, token, true).ConfigureAwait(false) :
                    new List<Dictionary<string, object>>();
                bool camera = Array.IndexOf(new[] {"dshow_input", "av_capture_input", "v4l2_input", "decklink-input", "aja_input"}, kind) >= 0;
                camera = camera || System.Text.RegularExpressions.Regex.IsMatch(name,
                    @"camera|webcam|cam[\s_-]*\d|\u062F\u0648\u0631\u0628\u06CC\u0646", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                result.Add(new Dictionary<string, object> {{"scene", scene}, {"id", Convert.ToInt32(item["sceneItemId"])},
                    {"name", name}, {"enabled", Convert.ToBoolean(item["sceneItemEnabled"])}, {"camera", camera}, {"children", children}});
            }
            return result;
        }

        private Task<Dictionary<string, object>> SetItem(ClientWebSocket connection, Dictionary<string, object> item, bool enabled,
            CancellationToken token)
        {
            return Request(connection, "SetSceneItemEnabled", token, new Dictionary<string, object> {
                {"sceneName", item["scene"]}, {"sceneItemId", item["id"]}, {"sceneItemEnabled", enabled}});
        }

        private async Task<Dictionary<string, object>> ReadPanel(ClientWebSocket connection, Dictionary<string, object> command,
            CancellationToken token)
        {
            string action = command != null && command.ContainsKey("action") ? Convert.ToString(command["action"]) : "";
            if (Array.IndexOf(new[] {"status", "scene", "source", "camera"}, action) < 0)
                throw new InvalidDataException(I18n.T("فرمان کنترل OBS معتبر نیست."));
            var list = await Request(connection, "GetSceneList", token).ConfigureAwait(false);
            string scene = Convert.ToString(list["currentProgramSceneName"]);
            var scenes = ((IList)list["scenes"]).Cast<Dictionary<string, object>>()
                .Select(value => Convert.ToString(value["sceneName"])).Reverse().ToArray();
            if (action != "status" && (!command.ContainsKey("program") || Convert.ToString(command["program"]) != scene))
                throw new InvalidDataException(I18n.T("صحنهٔ جاری تغییر کرده است. فهرست را تازه کنید."));
            if (action == "scene")
            {
                string target = command.ContainsKey("scene") ? command["scene"] as string : null;
                if (!scenes.Contains(target)) throw new InvalidDataException(I18n.T("صحنهٔ انتخاب‌شده در OBS پیدا نشد."));
                await Request(connection, "SetCurrentProgramScene", token,
                    new Dictionary<string, object> {{"sceneName", target}}).ConfigureAwait(false);
                scene = target;
            }
            var items = scene.Length == 0 ? new List<Dictionary<string, object>>() : await SceneItems(connection, scene, token).ConfigureAwait(false);
            if (action == "source" || action == "camera")
            {
                var choices = items.Concat(items.SelectMany(item => (List<Dictionary<string, object>>)item["children"])).ToArray();
                var selected = choices.FirstOrDefault(item => command.ContainsKey("id") && command.ContainsKey("scene") &&
                    command.ContainsKey("name") && Convert.ToInt32(item["id"]) == Convert.ToInt32(command["id"]) &&
                    Convert.ToString(item["scene"]) == Convert.ToString(command["scene"]) &&
                    Convert.ToString(item["name"]) == Convert.ToString(command["name"]));
                if (selected == null || action == "camera" && (!(bool)selected["camera"] || ((IList)selected["children"]).Count > 0))
                    throw new InvalidDataException(I18n.T("سورس در صحنهٔ جاری پیدا نشد. فهرست را تازه کنید."));
                if (action == "source")
                {
                    if (!command.ContainsKey("enabled") || !(command["enabled"] is bool))
                        throw new InvalidDataException(I18n.T("فرمان کنترل OBS معتبر نیست."));
                    await SetItem(connection, selected, (bool)command["enabled"], token).ConfigureAwait(false);
                }
                else
                {
                    var changed = new List<Dictionary<string, object>>();
                    Exception failure = null;
                    try
                    {
                        foreach (var item in new[] {selected}.Concat(choices.Where(item => item != selected)))
                        {
                            if (!(bool)item["camera"] || ((IList)item["children"]).Count > 0 || !Equals(item["scene"], selected["scene"])) continue;
                            bool enabled = item == selected;
                            if (enabled == (bool)item["enabled"]) continue;
                            // Include an in-flight change in rollback if the reply is lost after OBS applied it.
                            changed.Add(item);
                            await SetItem(connection, item, enabled, token).ConfigureAwait(false);
                        }
                    }
                    catch (Exception error) { failure = error; }
                    if (failure != null)
                    {
                        using (var rollback = new CancellationTokenSource(3000))
                        {
                            foreach (var item in changed.AsEnumerable().Reverse())
                            {
                                try { await SetItem(connection, item, (bool)item["enabled"], rollback.Token).ConfigureAwait(false); }
                                catch (Exception) { throw new IOException(I18n.T("تغییر دوربین کامل نشد. وضعیت سورس‌ها را در OBS بررسی کنید.")); }
                            }
                        }
                        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                    }
                }
                items = await SceneItems(connection, scene, token).ConfigureAwait(false);
            }
            return new Dictionary<string, object> {{"ok", true}, {"scene", scene}, {"scenes", scenes}, {"items", items}};
        }

        private void ReadState(Dictionary<string, object> state)
        {
            Streaming = Convert.ToBoolean(state["outputActive"]);
            Reconnecting = state.ContainsKey("outputReconnecting") && Convert.ToBoolean(state["outputReconnecting"]);
            Interlocked.Exchange(ref lastStatusTicks, DateTime.UtcNow.Ticks);
        }
        private async Task CloseConnection()
        {
            var previous = socket; socket = null; connection = null; Connected = false;
            Interlocked.Exchange(ref lastStatusTicks, 0);
            if (previous == null) return;
            try
            {
                using (var deadline = new CancellationTokenSource(1000))
                    if (previous.State == WebSocketState.Open || previous.State == WebSocketState.CloseReceived)
                        await previous.CloseAsync(WebSocketCloseStatus.NormalClosure, "ZRMM Studio", deadline.Token).ConfigureAwait(false);
            }
            catch (Exception) { }
            finally { previous.Dispose(); }
        }
        public async Task Disconnect()
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try { await CloseConnection().ConfigureAwait(false); Streaming = Reconnecting = false; Error = null; Stage = "idle"; }
            finally { gate.Release(); }
        }
        public void Dispose()
        {
            disposed = true;
            var closing = Disconnect();
        }
    }
}

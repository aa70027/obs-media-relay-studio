using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Threading;

namespace Zrmm
{
    public sealed class StudioLogEntry
    {
        public string id { get; set; }
        public string time { get; set; }
        public string level { get; set; }
        public string source { get; set; }
        public string message { get; set; }
        public string version { get; set; }
        public string code { get; set; }
        public string operation { get; set; }
        public string details { get; set; }

        public override string ToString()
        {
            DateTime date;
            string label = DateTime.TryParse(time, null, DateTimeStyles.RoundtripKind, out date)
                ? date.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : time;
            return label + " [" + level.ToUpperInvariant() + "] [" + source + "] " + message +
                (String.IsNullOrEmpty(details) ? "" : Environment.NewLine + "DETAILS id=" + id + " code=" + code +
                    " operation=" + operation + Environment.NewLine + details);
        }
    }

    internal sealed class StudioLogs : IDisposable
    {
        private const int Capacity = 2000, ErrorCapacity = 500;
        private readonly object gate = new object();
        private readonly List<StudioLogEntry> recent, pending, errors;
        private readonly string folder, recentFile, pendingFile, errorFile;
        private readonly Timer flushTimer;
        private bool dirty;
        private readonly Func<string> secret;
        public Func<string[]> AdditionalSecrets = () => new string[0];
        private readonly string version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
        private int revision;
        public string StorageError { get; private set; }
        public int Revision { get { lock (gate) return revision; } }
        public int PendingCount { get { lock (gate) return pending.Count; } }
        public int ErrorCount { get { lock (gate) return errors.Count; } }
        public string Folder { get { return folder; } }

        public StudioLogs(string folder, Func<string> secret)
        {
            this.folder = Path.Combine(folder, "log");
            this.secret = secret;
            Directory.CreateDirectory(this.folder);
            foreach (string name in new[] {"recent-logs.json", "pending-errors.json", "error-logs.json", "studio.log", "errors.log", "startup.log"})
            {
                string old = Path.Combine(folder, name), target = Path.Combine(this.folder, name);
                if (!File.Exists(old)) continue;
                if (!File.Exists(target)) File.Move(old, target);
                else
                {
                    if (name.EndsWith(".json", StringComparison.Ordinal))
                        WriteAtomic(target, new JavaScriptSerializer {MaxJsonLength = 134217728}.Serialize(
                            Read(old).Concat(Read(target)).GroupBy(entry => entry.id).Select(group => group.Last())
                            .OrderBy(entry => entry.time).Reverse().Take(name == "recent-logs.json" ? Capacity : ErrorCapacity).Reverse().ToArray()));
                    else File.AppendAllText(target, File.ReadAllText(old));
                    File.Delete(old);
                }
            }
            folder = this.folder;
            recentFile = Path.Combine(folder, "recent-logs.json");
            pendingFile = Path.Combine(folder, "pending-errors.json");
            errorFile = Path.Combine(folder, "error-logs.json");
            recent = Read(recentFile);
            pending = Read(pendingFile).AsEnumerable().Reverse().Take(ErrorCapacity).Reverse().ToList();
            errors = Read(errorFile).AsEnumerable().Reverse().Take(ErrorCapacity).Reverse().ToList();
            foreach (var entry in pending)
                if (!errors.Any(item => item.id == entry.id)) errors.Add(entry);
            errors = errors.OrderBy(entry => entry.time).Reverse().Take(ErrorCapacity).Reverse().ToList();
            if (recent.Count == 0 && File.Exists(Path.Combine(folder, "studio.log")))
            {
                var lines = new Queue<string>();
                foreach (string line in File.ReadLines(Path.Combine(folder, "studio.log")))
                {
                    if (String.IsNullOrWhiteSpace(line)) continue;
                    lines.Enqueue(line);
                    if (lines.Count > Capacity) lines.Dequeue();
                }
                recent.AddRange(lines.Select(line => Entry("info", "previous", line)));
            }
            flushTimer = new Timer(_ => Flush(), null, 1000, 1000);
        }

        private static List<StudioLogEntry> Read(string path)
        {
            try
            {
                var entries = new JavaScriptSerializer {MaxJsonLength = 134217728}
                    .Deserialize<List<StudioLogEntry>>(File.ReadAllText(path));
                return (entries ?? new List<StudioLogEntry>()).Where(e => e != null && e.id != null &&
                    e.message != null && e.source != null && e.time != null && e.level != null)
                    .Reverse().Take(Capacity).Reverse().ToList();
            }
            catch (Exception) { return new List<StudioLogEntry>(); }
        }

        private string Sanitize(string value, bool multiline = false, int limit = 2000)
        {
            value = value ?? "";
            foreach (string sensitive in AdditionalSecrets())
                if (!String.IsNullOrEmpty(sensitive)) value = value.Replace(sensitive, "[redacted]");
            string token = secret();
            if (!String.IsNullOrEmpty(token)) value = value.Replace(token, "[redacted]");
            value = Regex.Replace(value, "(?i)(Bearer\\s+)\\S+", "$1[redacted]");
            value = Regex.Replace(value, "(?i)\\b(?:rtmps?|rtsps?)://[^\\s\\\"'<>]+", "[stream URL hidden]");
            value = Regex.Replace(value, "(?i)((?:password|token|secret|stream[_ -]?key)\\s*[:=]\\s*)(?:\"[^\"]*\"|'[^']*'|\\S+)", "$1[redacted]");
            if (!multiline) value = value.Replace("\r", " ").Replace("\n", " ");
            return value.Length > limit ? value.Substring(0, limit / 2) + "\n[details truncated]\n" + value.Substring(value.Length - limit / 2 + 32) : value;
        }

        private StudioLogEntry Entry(string level, string source, string message)
        {
            return new StudioLogEntry {id = Guid.NewGuid().ToString("N"), time = DateTime.UtcNow.ToString("o"),
                level = level, source = source, message = Sanitize(message), version = version};
        }

        public void Add(string level, string source, string message, string details = null, string code = null, string operation = null)
        {
            lock (gate)
            {
                var entry = Entry(level, source, message);
                entry.code = Sanitize(code ?? (level == "error" ? "reported_error" : ""));
                entry.operation = Sanitize(operation ?? source);
                if (level == "error" && details == null)
                    details = "Source: " + source + "\nOperation: " + entry.operation + "\nReported error: " + message +
                        "\nOS: " + Environment.OSVersion + "\nCLR: " + Environment.Version;
                entry.details = details == null ? null : Sanitize(details, true, 16384);
                recent.Add(entry);
                if (recent.Count > Capacity) recent.RemoveAt(0);
                if (level == "error")
                {
                    pending.Add(entry);
                    errors.Add(entry);
                    if (pending.Count > ErrorCapacity) pending.RemoveAt(0);
                    if (errors.Count > ErrorCapacity) errors.RemoveAt(0);
                    PersistPending();
                }
                revision++;
                dirty = true;
            }
        }

        public StudioLogEntry[] Snapshot()
        { lock (gate) return recent.AsEnumerable().Reverse().ToArray(); }

        public StudioLogEntry[] Pending()
        { lock (gate) return pending.Take(10).ToArray(); }

        public StudioLogEntry[] Errors()
        { lock (gate) return errors.AsEnumerable().Reverse().ToArray(); }

        public void Clear()
        {
            lock (gate)
            {
                recent.Clear(); pending.Clear(); errors.Clear();
                revision++; dirty = true;
                Persist();
                File.WriteAllText(Path.Combine(folder, "startup.log"), "");
                if (StorageError != null) throw new IOException(StorageError);
            }
        }

        public void Acknowledge(IEnumerable<string> ids)
        {
            lock (gate)
            {
                var acknowledged = new HashSet<string>(ids);
                pending.RemoveAll(entry => acknowledged.Contains(entry.id));
                PersistPending();
            }
        }

        public void Flush()
        {
            lock (gate)
            {
                if (!dirty) return;
                Persist();
            }
        }

        public void Dispose()
        {
            flushTimer.Dispose();
            Flush();
        }

        private void PersistPending()
        {
            try { WriteAtomic(pendingFile, new JavaScriptSerializer {MaxJsonLength = 134217728}.Serialize(pending)); }
            catch (IOException error) { StorageError = error.Message; }
            catch (UnauthorizedAccessException error) { StorageError = error.Message; }
        }

        private void Persist()
        {
            try
            {
                var serializer = new JavaScriptSerializer {MaxJsonLength = 134217728};
                WriteAtomic(pendingFile, serializer.Serialize(pending));
                WriteAtomic(recentFile, serializer.Serialize(recent));
                WriteAtomic(errorFile, serializer.Serialize(errors));
                WriteAtomic(Path.Combine(folder, "studio.log"),
                    String.Join(Environment.NewLine, recent.Select(entry => entry.ToString())) + Environment.NewLine);
                WriteAtomic(Path.Combine(folder, "errors.log"),
                    String.Join(Environment.NewLine, errors.Select(entry => entry.ToString())) + Environment.NewLine);
                StorageError = null;
                dirty = false;
            }
            catch (Exception error)
            {
                if (!(error is IOException) && !(error is UnauthorizedAccessException)) throw;
                StorageError = error.Message;
            }
        }

        private static void WriteAtomic(string path, string content)
        {
            File.WriteAllText(path + ".new", content, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(path + ".new", path, null);
            else File.Move(path + ".new", path);
        }
    }
}

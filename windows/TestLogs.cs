using System;
using System.IO;
using System.Linq;
using System.Threading;
using Zrmm;

internal static class TestLogs
{
    private static int Main(string[] args)
    {
        string folder = args[0];
        if (args.Length > 2) return TestReporter(args);
        const string secret = "test-connection-secret-for-redaction";
        var logs = new StudioLogs(folder, () => secret);
        string logFolder = Path.Combine(folder, "log");
        for (int i = 0; i < 2100; i++)
            logs.Add(i % 4 == 0 ? "error" : "info", "video",
                i + " test Bearer " + secret + " password=hidden");
        var entries = logs.Snapshot();
        if (entries.Length != 2000 || !entries[0].message.StartsWith("2099 ") ||
            !entries[1999].message.StartsWith("100 ") || logs.PendingCount != 500)
            throw new Exception("Incorrect ring retention");
        logs.Dispose();
        if (File.ReadAllText(Path.Combine(logFolder, "studio.log")).Contains(secret) ||
            File.ReadAllText(Path.Combine(logFolder, "recent-logs.json")).Contains("hidden"))
            throw new Exception("Log secrets were not removed");
        var restored = new StudioLogs(folder, () => secret);
        if (restored.Snapshot().Length != 2000 || restored.PendingCount != 500 || restored.ErrorCount != 500)
            throw new Exception("Restart lost retained logs or pending errors");
        var batch = restored.Pending();
        restored.Acknowledge(batch.Select(entry => entry.id));
        restored.Dispose();
        using (var check = new StudioLogs(folder, () => secret))
            if (check.PendingCount != 490) throw new Exception("Acknowledgment was not persistent");
        if (File.ReadLines(Path.Combine(logFolder, "studio.log")).Count(line => System.Text.RegularExpressions.Regex.IsMatch(line, "^[0-9]{4}-.*\\[(INFO|ERROR|WARNING)\\]")) != 2000 ||
            File.ReadLines(Path.Combine(logFolder, "errors.log")).Count(line => System.Text.RegularExpressions.Regex.IsMatch(line, "^[0-9]{4}-.*\\[ERROR\\]")) != 500)
            throw new Exception("Text log exceeded capacity");
        Console.WriteLine("PASS: 2000 logs, 500 separate errors, secret redaction, restart persistence, durable error acknowledgments.");
        using (var cleared = new StudioLogs(folder, () => secret)) cleared.Clear();
        using (var cleared = new StudioLogs(folder, () => secret))
            if (cleared.Snapshot().Length != 0 || cleared.PendingCount != 0 || cleared.ErrorCount != 0)
                throw new Exception("Cleared history returned after restart");
        if (File.ReadAllText(Path.Combine(logFolder, "errors.log")).Trim().Length != 0)
            throw new Exception("Clear did not empty text logs");
        Console.WriteLine("PASS: log subfolder and durable clear, including pending error reports.");
        using (var before = new StudioLogs(folder, () => secret)) before.Add("error", "migration", "keep this old record");
        foreach (string file in Directory.GetFiles(logFolder).Where(file => Path.GetFileName(file) != "startup.log"))
            File.Move(file, Path.Combine(folder, Path.GetFileName(file)));
        File.WriteAllText(Path.Combine(folder, "startup.log"), "previous startup");
        using (var migrated = new StudioLogs(folder, () => secret))
            if (migrated.Snapshot().Length != 1 || migrated.ErrorCount != 1 || migrated.PendingCount != 1)
                throw new Exception("Migration lost old logs or pending reports");
        if (File.Exists(Path.Combine(folder, "studio.log")) || File.Exists(Path.Combine(folder, "startup.log")))
            throw new Exception("Legacy logs were left outside log subfolder");
        Console.WriteLine("PASS: previous-version logs migrate without losing history or pending errors.");

        return 0;
    }

    private static int TestReporter(string[] args)
    {
        var settings = new Settings {Server = "http://127.0.0.1:1/", Token = args[2]};
        var engine = new Engine(settings);
        try
        {
            engine.Log("Synthetic test of idle error reporting", "error", "test");
            Thread.Sleep(6000);
            if (engine.Logs.PendingCount == 0) throw new Exception("Offline errors were discarded");
            settings.Server = args[1];
            var deadline = DateTime.UtcNow.AddSeconds(16);
            while (engine.Logs.PendingCount != 0 && DateTime.UtcNow < deadline) Thread.Sleep(200);
            if (engine.Logs.PendingCount != 0) throw new Exception("Idle reporter did not acknowledge errors");
            Console.WriteLine("PASS: offline errors retried and acknowledged while capture is stopped.");
        }
        finally { engine.Shutdown(); }
        return 0;
    }
}

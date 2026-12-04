using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace Zrmm
{
    internal static class StartupDiagnostics
    {
        private static readonly object Gate = new object();
        private static string component;
        private static bool interactive;

        private static string LogFolder
        {
            get { return component == "Setup" ? Path.GetTempPath() : Path.Combine(
                Environment.GetEnvironmentVariable("ZRMM_STUDIO_DATA") ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZRMM Studio"), "log"); }
        }

        internal static void Clear()
        {
            lock (Gate)
                if (component != "Setup") File.WriteAllText(Path.Combine(LogFolder, "startup.log"), "");
        }

        internal static void Initialize(string name, bool showErrors)
        {
            component = name;
            interactive = showErrors;
            Stage("Managed entry reached; OS " + Environment.OSVersion + " | CLR " + Environment.Version +
                " | " + (Environment.Is64BitProcess ? "x64" : "x86"));
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (sender, args) => {
                Report(args.Exception);
                Application.Exit();
            };
            AppDomain.CurrentDomain.UnhandledException += (sender, args) =>
                Report(args.ExceptionObject as Exception ?? new Exception(Convert.ToString(args.ExceptionObject)));
        }

        internal static void Stage(string message)
        {
            try
            {
                string folder = LogFolder;
                Directory.CreateDirectory(folder);
                File.AppendAllText(Path.Combine(folder, component == "Setup" ? "ZRMM-Studio-Setup.log" : "startup.log"),
                    DateTime.Now.ToString("s") + " MANAGED " + Assembly.GetExecutingAssembly().GetName().Version +
                    " " + message + Environment.NewLine);
            }
            catch { }
        }

        internal static void Report(Exception error)
        {
            string filename = component == "Setup" ? "ZRMM-Studio-Setup.log" : "startup.log";
            string folder = LogFolder;
            string path = Path.Combine(folder, filename);
            string details = DateTime.Now.ToString("s") + " FATAL " + component + " " +
                Assembly.GetExecutingAssembly().GetName().Version + " | " + Environment.OSVersion +
                " | CLR " + Environment.Version + " | " + (Environment.Is64BitProcess ? "x64" : "x86") +
                Environment.NewLine + error + Environment.NewLine;
            lock (Gate)
            {
                try { Directory.CreateDirectory(folder); File.AppendAllText(path, details); }
                catch
                {
                    path = Path.Combine(Path.GetTempPath(), "ZRMM-Studio-" + component + "-failure.log");
                    try { File.AppendAllText(path, details); }
                    catch { path = I18n.T("ثبت فایل گزارش ممکن نشد."); }
                }
            }
            if (interactive)
            {
                try { MessageBox.Show(I18n.T("اجرای برنامه با خطا متوقف شد.\n\n") + error.Message +
                    I18n.T("\n\nگزارش خطا:\n") + path, "ZRMM Studio", MessageBoxButtons.OK, MessageBoxIcon.Error); }
                catch { }
            }
        }
    }
}

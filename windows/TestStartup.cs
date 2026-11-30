using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

internal static class TestStartup
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Environment.SetEnvironmentVariable("ZRMM_STUDIO_DATA", Path.Combine(
                Path.GetTempPath(), "zrmm-startup-test-" + Guid.NewGuid().ToString("N")));
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var setup = Assembly.LoadFrom(Path.GetFullPath(args[0]));
            var app = Assembly.LoadFrom(Path.GetFullPath(args[1]));
            string images = args.Length > 2 ? Path.GetFullPath(args[2]) : null;
            if (images != null) Directory.CreateDirectory(images);
            foreach (var assembly in new[] {setup, app})
            {
                foreach (int size in new[] {16, 24, 32, 48, 64, 128, 256})
                {
                    using (var source = assembly.GetManifestResourceStream("StudioIcon.ico"))
                    using (var original = new Icon(source, new Size(size, size)))
                    using (var icon = (Icon)original.Clone())
                    using (var image = icon.ToBitmap())
                    {
                        if (image.Width != icon.Width || image.Height != icon.Height || image.Width < 16)
                            throw new Exception("Wrong icon dimensions at " + size + ": " + image.Width + "x" + image.Height);
                    }
                }
                Console.WriteLine("PASS: cloned embedded icon renders at all seven sizes: " + assembly.GetName().Name);
            }
            using (var window = (Form)Activator.CreateInstance(setup.GetType("SetupWindow"), true))
            {
                window.CreateControl();
                using (var image = new Bitmap(window.Width, window.Height))
                {
                    window.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                    if (images != null) image.Save(Path.Combine(images, "setup.png"));
                }
                Console.WriteLine("PASS: installer window constructs and renders before network access");
            }
            using (var activate = new EventWaitHandle(false, EventResetMode.AutoReset))
            using (var window = (Form)Activator.CreateInstance(app.GetType("Zrmm.StudioForm"),
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new object[] {false, activate}, null))
            {
                try
                {
                    window.CreateControl();
                    using (var image = new Bitmap(window.Width, window.Height))
                    {
                        window.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                        if (images != null) image.Save(Path.Combine(images, "studio.png"));
                    }
                    Console.WriteLine("PASS: application window and tray icons construct and render");
                }
                finally
                {
                    window.GetType().GetMethod("Exit", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(window, null);
                }
            }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}

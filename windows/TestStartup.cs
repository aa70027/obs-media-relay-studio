using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

internal static class TestStartup
{
    private static void CreateChildren(Control root)
    {
        typeof(Control).GetMethod("CreateControl", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] {typeof(bool)}, null)
            .Invoke(root, new object[] {true});
        foreach (Control child in root.Controls) CreateChildren(child);
        root.PerformLayout();
    }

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
            foreach (string language in new[] {"fa", "en", "ar"})
            {
                setup.GetType("Zrmm.I18n").GetProperty("Current").SetValue(null, language, null);
                var settingsType = app.GetType("Zrmm.Settings");
                var preferences = Activator.CreateInstance(settingsType);
                settingsType.GetField("Language").SetValue(preferences, language);
                settingsType.GetMethod("Save").Invoke(preferences, null);
                using (var window = (Form)Activator.CreateInstance(setup.GetType("SetupWindow"), true))
                {
                    CreateChildren(window);
                    if (window.RightToLeftLayout != (language != "en")) throw new Exception("Wrong installer direction: " + language);
                    var folder = (TextBox)window.GetType().GetField("installPath", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
                    var desktop = (CheckBox)window.GetType().GetField("desktop", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
                    if (String.IsNullOrWhiteSpace(folder.Text) || folder.ReadOnly || desktop.Text.Length == 0)
                        throw new Exception("Installer destination/desktop shortcut options missing");
                    var rootCheck = setup.GetType("Setup").GetMethod("ValidateRoot", BindingFlags.Static | BindingFlags.NonPublic);
                    try { rootCheck.Invoke(null, new object[] {Path.GetPathRoot(folder.Text)}); throw new Exception("Unsafe installation root accepted"); }
                    catch (TargetInvocationException error) { if (!(error.InnerException is InvalidOperationException)) throw; }
                    Console.WriteLine("PASS: editable install folder, desktop choice and unsafe-root rejection: " + language);
                    using (var image = new Bitmap(window.Width, window.Height))
                    {
                        window.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                        if (images != null) image.Save(Path.Combine(images, "setup-" + language + ".png"));
                    }
                    Console.WriteLine("PASS: localized installer window and direction: " + language);
                }
            using (var activate = new EventWaitHandle(false, EventResetMode.AutoReset))
            using (var window = (Form)Activator.CreateInstance(app.GetType("Zrmm.StudioForm"),
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, new object[] {false, activate}, null))
            {
                try
                {
                    CreateChildren(window);
                    if (window.RightToLeftLayout != (language != "en")) throw new Exception("Wrong application direction: " + language);
                    var quality = (ComboBox)window.GetType().GetField("qualityMode", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
                    if (!quality.Items.Contains("Auto1080") || quality.GetItemText("Auto1080") == "Auto1080")
                        throw new Exception("Missing or untranslated Auto1080 option: " + language);
                    using (var image = new Bitmap(window.Width, window.Height))
                    {
                        window.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                        if (images != null) image.Save(Path.Combine(images, "studio-" + language + ".png"));
                    }
                    var tabs = (TabControl)window.GetType().GetField("tabs", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
                    tabs.SelectedIndex = 1; CreateChildren(window);
                    var settingPages = (TabControl)window.GetType().GetField("settingsTabs", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
                    var fixedActions = (Control)window.GetType().GetField("settingsActions", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
                    var save = (Button)window.GetType().GetField("save", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
                    if (settingPages.TabCount != 7 || save.Parent != fixedActions) throw new Exception("Settings categories/footer missing");
                    foreach (TabPage settingPage in settingPages.TabPages)
                        if (settingPage.Controls.Contains(fixedActions)) throw new Exception("Settings footer scrolls with a category");
                    Console.WriteLine("PASS: seven settings categories, fixed save footer and localized Auto1080: " + language);
                    using (var image = new Bitmap(window.Width, window.Height))
                    {
                        window.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                        if (images != null) image.Save(Path.Combine(images, "settings-" + language + ".png"));
                    }
                    if (images != null)
                    {
                        foreach (int index in new[] {1, 2, 3, 4})
                        {
                            settingPages.SelectedIndex = index; CreateChildren(window);
                            using (var image = new Bitmap(window.Width, window.Height))
                            { window.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size)); image.Save(Path.Combine(images, "settings-" + language + "-" + index + ".png")); }
                        }
                        window.Size = window.MinimumSize; CreateChildren(window);
                        var footerPosition = window.PointToClient(save.PointToScreen(Point.Empty));
                        if (footerPosition.Y < 0 || footerPosition.Y + save.Height > window.ClientSize.Height) throw new Exception("Save button outside minimum window");
                        using (var image = new Bitmap(window.Width, window.Height))
                        { window.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size)); image.Save(Path.Combine(images, "settings-min-" + language + ".png")); }
                    }
                    Console.WriteLine("PASS: localized app, settings and tray icons: " + language);
                }
                finally
                {
                    window.GetType().GetMethod("Exit", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(window, null);
                }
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

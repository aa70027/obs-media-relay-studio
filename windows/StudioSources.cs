using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Zrmm
{
    internal sealed partial class StudioForm
    {
        private ComboBox dashboardSource;
        private FlowLayoutPanel sourceCards;
        private Button addSource;
        private bool updatingSourceControls;
        private Label sourceMessage;
        private VideoSourceList shownSources;

        private sealed class SourceCard : Panel
        {
            public VideoSource Source;
            public PictureBox Frame;
            public Label State;
            public string Stamp;
            protected override void Dispose(bool disposing)
            {
                if (disposing && Frame != null && Frame.Image != null) Frame.Image.Dispose();
                base.Dispose(disposing);
            }
        }

        private void BuildSourcePage(TabPage page)
        {
            dashboardSource = new ComboBox {Width = 150, DropDownStyle = ComboBoxStyle.DropDownList,
                DisplayMember = "Name", AccessibleName = I18n.T("سورس تصویر"), Margin = new Padding(5, 8, 5, 4)};
            dashboardSource.SelectedIndexChanged += (s, e) => {
                var item = dashboardSource.SelectedItem as SourceChoice;
                if (!updatingSourceControls && item != null && !SelectVideoSource(item.Source.Id)) RefreshSourceControls();
            };
            var header = new FlowLayoutPanel {Dock = DockStyle.Top, Height = 52, WrapContents = false};
            addSource = ButtonOf(I18n.T("افزودن سورس"), 135, (s, e) => EditSource(null));
            sourceMessage = LabelOf("", 10, false);
            sourceMessage.Dock = DockStyle.None; sourceMessage.Width = 400; sourceMessage.Height = 40;
            header.Controls.AddRange(new Control[] {addSource, sourceMessage});
            sourceCards = new FlowLayoutPanel {Dock = DockStyle.Fill, AutoScroll = true, WrapContents = true};
            page.Controls.Add(sourceCards); page.Controls.Add(header);
            RefreshSourceControls();
        }

        private sealed class SourceChoice
        {
            public VideoSource Source;
            public string Name { get { return Source.Name; } }
        }

        private static string SourceKind(string kind)
        {
            switch (kind)
            {
                case "obs": return "OBS";
                case "network": return "RTMP / RTSP";
                case "device": return I18n.T("وب‌کم یا کارت کپچر");
                default: return I18n.T("نمایشگر کارت گرافیک");
            }
        }

        private void RefreshSourceControls()
        {
            var state = settings.VideoSources;
            shownSources = state;
            updatingSourceControls = true;
            try
            {
                dashboardSource.Items.Clear();
                foreach (var item in state.Items.Where(item => item.Enabled))
                {
                    var entry = new SourceChoice {Source = item};
                    dashboardSource.Items.Add(entry);
                    if (item.Id == state.Selected) dashboardSource.SelectedItem = entry;
                }
                dashboardSource.Enabled = dashboardSource.Items.Count > 0;
            }
            finally { updatingSourceControls = false; }
            addSource.Enabled = state.Items.Length < VideoSourceList.Limit;
            sourceCards.SuspendLayout();
            foreach (Control card in sourceCards.Controls.Cast<Control>().ToArray()) card.Dispose();
            foreach (var item in state.Items)
            {
                var card = new SourceCard {Source = item, Width = 270, Height = item.Enabled && item.Preview ? 238 : 108,
                    BackColor = Color.FromArgb(239, 245, 248), Margin = new Padding(6), Padding = new Padding(6)};
                var title = LabelOf(item.Name + " · " + SourceKind(item.Kind), 10, true);
                title.Dock = DockStyle.Top; title.Height = 28; title.AutoEllipsis = true;
                var actions = new FlowLayoutPanel {Dock = DockStyle.Bottom, Height = 40, WrapContents = false};
                var select = ButtonOf(item.Id == state.Selected ? I18n.T("سورس جاری") : I18n.T("انتخاب"), 84,
                    (s, e) => SelectVideoSource(item.Id));
                select.Enabled = item.Enabled && item.Id != state.Selected;
                actions.Controls.AddRange(new Control[] {select, ButtonOf(I18n.T("ویرایش"), 68, (s, e) => EditSource(item)),
                    ButtonOf(I18n.T("حذف"), 60, (s, e) => {
                        if (MessageBox.Show(this, I18n.T("این سورس حذف شود؟"), item.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                            SaveVideoSources(settings.VideoSources.Items.Where(value => value.Id != item.Id).ToArray(), settings.VideoSources.Selected);
                    })});
                card.Frame = new PictureBox {SizeMode = PictureBoxSizeMode.Zoom, Dock = DockStyle.Fill, BackColor = navy, Visible = item.Enabled && item.Preview};
                card.State = LabelOf(item.Enabled ? I18n.T("فعال") : I18n.T("غیرفعال"), 9, false);
                card.State.Dock = DockStyle.Bottom; card.State.Height = 25;
                card.Controls.Add(card.Frame); card.Controls.Add(card.State); card.Controls.Add(actions); card.Controls.Add(title);
                sourceCards.Controls.Add(card);
            }
            sourceCards.ResumeLayout();
        }

        private bool SelectVideoSource(string id, bool remote = false)
        {
            if (!remote && !CanEditManagedSettings()) return false;
            var sources = settings.VideoSources;
            if (!sources.Items.Any(item => item.Id == id && item.Enabled)) return false;
            return id == sources.Selected || SaveVideoSources(sources.Items, id, remote);
        }

        private bool SaveVideoSources(VideoSource[] items, string selected, bool remote = false)
        {
            if (!remote && !CanEditManagedSettings()) return false;
            var active = items.FirstOrDefault(item => item.Id == selected && item.Enabled) ?? items.FirstOrDefault(item => item.Enabled);
            var next = new VideoSourceList {Items = items, Selected = active == null ? "" : active.Id};
            bool usedObs = UsesObs;
            try
            {
                next.Validate();
                if (active == null && settings.Video && engine.Running)
                    throw new InvalidOperationException(I18n.T("در زمان ارسال تصویر، دست‌کم یک سورس باید فعال بماند."));
                settings.SaveSources(next); reportClientSettings = true;
            }
            catch (Exception error)
            {
                banner.Text = sourceMessage.Text = error.Message;
                return false;
            }
            engine.Video.ClearInput();
            RefreshSourceControls();
            sourceMessage.Text = I18n.T("سورس‌های تصویر ذخیره شدند.");
            if (!usedObs && UsesObs && !closing)
            {
                var pending = StartObsForSource();
            }
            return true;
        }

        private async Task StartObsForSource()
        {
            try { await Task.Run(() => engine.EnsureObsRunning()); }
            catch (Exception error) { engine.Log(error.Message, "warning", "obs-launch"); }
            if (engine.Running && UsesObs && settings.ObsControl) BeginObsControl(true);
        }

        private void EditSource(VideoSource existing)
        {
            if (!CanEditManagedSettings()) return;
            var item = existing == null ? new VideoSource {Id = Guid.NewGuid().ToString("N"), Kind = "network"} : existing.Copy();
            using (var editor = new Form {Text = I18n.T("سورس تصویر"), ClientSize = new Size(585, 320), StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false})
            {
                var fields = new TableLayoutPanel {Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(12)};
                fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150)); fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                editor.Controls.Add(fields);
                string[] kinds = {"obs", "network", "device", "screen"};
                var name = Input(item.Name); name.MaxLength = 80;
                var kind = Choice(kinds.Select(SourceKind).ToArray(), SourceKind(item.Kind));
                Row(fields, I18n.T("نام"), name);
                Row(fields, I18n.T("نوع"), kind);
                var input = new ComboBox {DropDownStyle = ComboBoxStyle.DropDown, RightToLeft = RightToLeft.No, MaxLength = 2048,
                    DisplayMember = "Value", ValueMember = "Key"};
                Row(fields, I18n.T("لینک یا دستگاه"), input);
                var enabled = new CheckBox {Text = I18n.T("فعال"), Checked = item.Enabled};
                var previewOn = new CheckBox {Text = I18n.T("پیش‌نمایش زنده"), Checked = item.Preview};
                Row(fields, "", enabled); Row(fields, "", previewOn);
                var feedback = LabelOf("", 9, false);
                Row(fields, "", feedback, 47);
                var saveSource = ButtonOf(I18n.T("ذخیره"), 105, (s, e) => {
                    string type = kinds[kind.SelectedIndex];
                    var choice = input.SelectedItem as KeyValuePair<string, string>?;
                    item.Name = name.Text.Trim(); item.Kind = type;
                    item.Address = type == "obs" ? "" : choice.HasValue && input.Text == choice.Value.Value ? choice.Value.Key : input.Text.Trim();
                    item.Enabled = enabled.Checked; item.Preview = previewOn.Checked;
                    var updated = settings.VideoSources.Items.Where(entry => entry.Id != item.Id).ToList();
                    int index = Array.FindIndex(settings.VideoSources.Items, entry => entry.Id == item.Id);
                    updated.Insert(index < 0 ? updated.Count : index, item);
                    if (SaveVideoSources(updated.ToArray(), settings.VideoSources.Selected)) editor.DialogResult = DialogResult.OK;
                    else feedback.Text = sourceMessage.Text;
                });
                Row(fields, "", saveSource, 38);
                editor.AcceptButton = saveSource;
                List<KeyValuePair<string, string>> devices = null;
                bool open = true;
                editor.FormClosed += (s, e) => open = false;
                int request = 0;
                Func<Task> refresh = async () => {
                    int revision = ++request;
                    string type = kinds[kind.SelectedIndex];
                    input.Items.Clear(); input.Text = ""; feedback.Text = "";
                    saveSource.Enabled = true;
                    input.Enabled = type != "obs";
                    if (type == "obs") { feedback.Text = I18n.T("اتصال OBS از تنظیمات برنامه خوانده می‌شود."); return; }
                    if (type == "screen")
                        foreach (var screen in Screen.AllScreens)
                            input.Items.Add(new KeyValuePair<string, string>(screen.DeviceName, screen.DeviceName + " · " + screen.Bounds.Width + "×" + screen.Bounds.Height));
                    if (type == "device")
                    {
                        saveSource.Enabled = false;
                        feedback.Text = I18n.T("در حال دریافت دستگاه‌های تصویر…");
                        try { if (devices == null) devices = await Task.Run(() => Engine.VideoDevices()); }
                        catch (Exception error) { if (open && revision == request) { feedback.Text = error.Message; saveSource.Enabled = true; } return; }
                        if (!open || revision != request) return;
                        saveSource.Enabled = true;
                        foreach (var device in devices) input.Items.Add(device);
                        feedback.Text = devices.Count == 0 ? I18n.T("دستگاه تصویر پیدا نشد؛ نام دستگاه را می‌توانید وارد کنید.") : "";
                    }
                    string address = type == item.Kind ? item.Address : "";
                    for (int i = 0; i < input.Items.Count; i++)
                        if (((KeyValuePair<string, string>)input.Items[i]).Key == address) { input.SelectedIndex = i; return; }
                    input.Text = address;
                };
                kind.SelectedIndexChanged += async (s, e) => await refresh();
                editor.Shown += async (s, e) => await refresh();
                I18n.Apply(editor);
                editor.ShowDialog(this);
            }
        }

        private void PaintVideoPreviews(VideoSource selected)
        {
            if (sourceCards == null) return;
            if (shownSources != settings.VideoSources) RefreshSourceControls();
            engine.ShowSourcePreviews = Visible && tabs.SelectedIndex == 3;
            previewEmpty.Visible = !PaintFrame(preview, selected, ref previewStamp);
            if (!engine.ShowSourcePreviews) return;
            foreach (SourceCard card in sourceCards.Controls)
            {
                if (!card.Source.Enabled || !card.Source.Preview) continue;
                string stamp = card.Stamp;
                card.State.Text = PaintFrame(card.Frame, card.Source, ref stamp) ? I18n.T("پیش‌نمایش زنده") :
                    I18n.T("هنوز تصویری برای پیش‌نمایش دریافت نشده است.");
                card.Stamp = stamp;
            }
        }

        private bool PaintFrame(PictureBox box, VideoSource source, ref string stamp)
        {
            try
            {
                var file = source != null && source.Enabled && source.Preview ? new FileInfo(engine.SourcePreviewFile(source)) : null;
                if (file != null && file.Exists && (DateTime.UtcNow - file.LastWriteTimeUtc).TotalSeconds < 24)
                {
                    string frame = file.FullName + file.LastWriteTimeUtc.Ticks;
                    if (frame != stamp)
                    {
                        using (var input = new MemoryStream(File.ReadAllBytes(file.FullName)))
                        using (var image = Image.FromStream(input))
                        { var old = box.Image; box.Image = new Bitmap(image); if (old != null) old.Dispose(); }
                        stamp = frame;
                    }
                    return box.Image != null;
                }
            }
            catch (IOException) { return box.Image != null; }
            catch (ArgumentException) { return box.Image != null; }
            if (box.Image != null) { box.Image.Dispose(); box.Image = null; }
            stamp = null;
            return false;
        }
    }
}

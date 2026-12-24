using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Zrmm
{
    internal sealed partial class StudioForm
    {
        private DataGridView cameraTable;
        private PictureBox cameraPreview;
        private Label cameraMessage;
        private string cameraPreviewId;
        private DateTime cameraPreviewTime;

        private bool CanEditManagedSettings()
        {
            if (!settings.ManagedByServer && !applyingClientSettings) return true;
            MessageBox.Show(this, I18n.T("تنظیمات از سرور فعال است."), "ZRMM Studio", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }

        private void BuildCameraPage(TabPage page)
        {
            var actions = new FlowLayoutPanel {Dock = DockStyle.Top, Height = 50, WrapContents = false};
            actions.Controls.Add(ButtonOf(I18n.T("افزودن دوربین"), 120, (s, e) => EditCamera(null)));
            actions.Controls.Add(ButtonOf(I18n.T("ویرایش"), 80, (s, e) => { var c = SelectedCamera(); if (c != null) EditCamera(c); }));
            actions.Controls.Add(ButtonOf(I18n.T("حذف"), 80, (s, e) => {
                var c = SelectedCamera(); if (c == null || !CanEditManagedSettings()) return;
                if (MessageBox.Show(this, I18n.T("این دوربین حذف شود؟"), "ZRMM Studio", MessageBoxButtons.YesNo) == DialogResult.Yes)
                    SaveCameraList(settings.Cameras.Where(item => item.Id != c.Id).ToArray());
            }));
            actions.Controls.Add(ButtonOf(I18n.T("فعال / غیرفعال"), 120, (s, e) => {
                var c = SelectedCamera(); if (c == null || !CanEditManagedSettings()) return;
                var changed = c.Copy(); changed.Enabled = !changed.Enabled;
                SaveCameraList(settings.Cameras.Select(item => item.Id == c.Id ? changed : item).ToArray());
            }));
            actions.Controls.Add(ButtonOf(I18n.T("کپی لینک عکس محلی"), 155, (s, e) => {
                var c = SelectedCamera(); if (c != null) Clipboard.SetText(engine.Cameras.Link(c.Id));
            }));
            cameraTable = new DataGridView {Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
                AllowUserToDeleteRows = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, RowHeadersVisible = false};
            cameraTable.Columns.Add("name", I18n.T("نام")); cameraTable.Columns.Add("url", I18n.T("لینک دریافت عکس"));
            cameraTable.Columns.Add("state", I18n.T("وضعیت"));
            cameraPreview = new PictureBox {Dock = DockStyle.Right, Width = 280, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(19, 34, 48)};
            cameraMessage = LabelOf("", 10, false); cameraMessage.Dock = DockStyle.Bottom; cameraMessage.Height = 56;
            var body = new Panel {Dock = DockStyle.Fill}; body.Controls.Add(cameraTable); body.Controls.Add(cameraPreview);
            page.Controls.Add(body); page.Controls.Add(cameraMessage); page.Controls.Add(actions);
            cameraTable.SelectionChanged += (s, e) => PaintCameraStatus();
            RefreshCameras();
        }
        private CameraDefinition SelectedCamera()
        {
            return cameraTable.CurrentRow == null ? null : cameraTable.CurrentRow.Tag as CameraDefinition;
        }
        private void RefreshCameras()
        {
            if (cameraTable == null) return;
            string selected = SelectedCamera() == null ? null : SelectedCamera().Id;
            cameraTable.Rows.Clear();
            foreach (var camera in settings.Cameras)
            {
                int row = cameraTable.Rows.Add(camera.Name, camera.Url, ""); cameraTable.Rows[row].Tag = camera;
                if (camera.Id == selected) cameraTable.CurrentCell = cameraTable.Rows[row].Cells[0];
            }
            PaintCameraStatus();
        }
        private void PaintCameraStatus()
        {
            if (cameraTable == null) return;
            foreach (DataGridViewRow row in cameraTable.Rows)
            {
                var c = (CameraDefinition)row.Tag; if (c == null) continue;
                var frame = engine.Cameras.Get(c.Id);
                row.Cells[2].Value = !c.Enabled ? I18n.T("غیرفعال") : frame == null ? engine.Cameras.Error(c.Id) ?? I18n.T("در انتظار تصویر") :
                    (frame.Bytes.Length / 1024.0).ToString("0.0") + " KB · " + frame.Captured.ToLocalTime().ToString("HH:mm:ss");
            }
            cameraMessage.Text = I18n.T("آماده‌سازی محلی عکس‌ها؛ ارسال فقط با درخواست سرور. فاصله از سرور: ") + settings.CameraIntervalSeconds + I18n.T(" ثانیه");
            var selected = SelectedCamera(); var current = selected == null ? null : engine.Cameras.Get(selected.Id);
            if (current == null)
            {
                if (cameraPreview.Image != null) { cameraPreview.Image.Dispose(); cameraPreview.Image = null; }
                cameraPreviewId = null; return;
            }
            if (cameraPreviewId == selected.Id && cameraPreviewTime == current.Captured) return;
            using (var stream = new MemoryStream(current.Bytes))
            using (var image = Image.FromStream(stream))
            {
                var old = cameraPreview.Image; cameraPreview.Image = new Bitmap(image); if (old != null) old.Dispose();
            }
            cameraPreviewId = selected.Id; cameraPreviewTime = current.Captured;
        }
        private bool SaveCameraList(CameraDefinition[] cameras)
        {
            var previous = settings.Cameras; bool initialized = settings.CameraConfigured;
            try { settings.Cameras = cameras; settings.CameraConfigured = true; settings.Validate(); settings.Save(); RefreshCameras(); reportClientSettings = true; return true; }
            catch (Exception error) { settings.Cameras = previous; settings.CameraConfigured = initialized; cameraMessage.Text = error.Message; return false; }
        }
        private void EditCamera(CameraDefinition original)
        {
            if (!CanEditManagedSettings()) return;
            if (original == null && settings.Cameras.Length >= 16) { cameraMessage.Text = I18n.T("حداکثر ۱۶ دوربین قابل تعریف است."); return; }
            var camera = original == null ? new CameraDefinition {Id = Guid.NewGuid().ToString("N")} : original.Copy();
            using (var dialog = new Form {Text = I18n.T("تنظیمات دوربین"), Width = 630, Height = 460,
                StartPosition = FormStartPosition.CenterParent, RightToLeft = RightToLeft, RightToLeftLayout = RightToLeftLayout})
            {
                var fields = new TableLayoutPanel {Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(12), AutoScroll = true};
                fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190)); fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                var name = Input(camera.Name); var url = Input(camera.Url); var full = Input(camera.OriginalUrl);
                var username = Input(camera.Username); var password = Input(camera.Password, true);
                var enabled = new CheckBox {Text = I18n.T("فعال"), Checked = camera.Enabled};
                Row(fields, I18n.T("نام"), name); Row(fields, I18n.T("لینک عکس در شبکهٔ کلاینت"), url, 52);
                Row(fields, I18n.T("لینک عکس اصلی در شبکهٔ سرور"), full, 52);
                Row(fields, I18n.T("نام کاربری دوربین"), username); Row(fields, I18n.T("رمز دوربین"), password);
                Row(fields, I18n.T("وضعیت"), enabled);
                var message = new Label {Dock = DockStyle.Bottom, Height = 48, ForeColor = danger};
                var saveCamera = ButtonOf(I18n.T("ذخیره"), 110, (s, e) => {
                    try
                    {
                        camera.Name = name.Text.Trim(); camera.Url = url.Text.Trim(); camera.OriginalUrl = full.Text.Trim();
                        camera.Username = username.Text; camera.Password = password.Text; camera.Enabled = enabled.Checked; camera.Validate();
                        if (SaveCameraList(original == null ? settings.Cameras.Concat(new[] {camera}).ToArray() : settings.Cameras.Select(c => c.Id == original.Id ? camera : c).ToArray())) dialog.DialogResult = DialogResult.OK;
                    }
                    catch (Exception error) { message.Text = error.Message; }
                });
                saveCamera.Dock = DockStyle.Bottom; dialog.Controls.Add(fields); dialog.Controls.Add(message); dialog.Controls.Add(saveCamera);
                I18n.Apply(dialog); dialog.ShowDialog(this);
            }
        }
    }
}

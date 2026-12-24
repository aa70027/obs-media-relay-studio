using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Zrmm
{
    internal sealed partial class StudioForm
    {
        private readonly Label updateStatus;
        private bool checkingUpdate, installingUpdate, updateInstallAllowed;
        private Release preparedUpdate;
        private Task backgroundUpdate;
        private DateTime retryUpdateAt = DateTime.MaxValue;

        private void UpdateMessage(string text)
        {
            if (!closing && !IsDisposed) updateStatus.Text = text;
        }

        private async Task<bool> InitializeUpdates()
        {
            try { preparedUpdate = await Task.Run(() => Updates.Prepared()); }
            catch (Exception error) { engine.LogException(error, "ui.update-cache", "update"); }
            if (closing) return true;
            if (preparedUpdate != null && await TryApplyPreparedUpdate(true)) return true;
            backgroundUpdate = CheckUpdate(false);
            return false;
        }

        private async Task CheckUpdate(bool interactive)
        {
            if (closing || checkingUpdate || installingUpdate) return;
            checkingUpdate = true; update.Enabled = false;
            try
            {
                UpdateMessage(I18n.T("بررسی آپدیت در پس‌زمینه…"));
                var snapshot = settings.Copy();
                var release = await Task.Run(() => Updates.Check(snapshot));
                if (closing) return;
                if (release == null)
                {
                    UpdateMessage(I18n.T("آخرین نسخه نصب است."));
                    return;
                }
                UpdateMessage(I18n.T("در حال دریافت و بررسی امضای آپدیت…"));
                var ready = await Task.Run(() => Updates.Prepare(release));
                if (closing) return;
                preparedUpdate = ready;
                if (interactive && !engine.Busy && !engine.Paused) updateInstallAllowed = true;
                UpdateMessage(I18n.T("آپدیت آماده است؛ نصب پس از توقف کامل یا اجرای بعدی برنامه."));
                retryUpdateAt = DateTime.MaxValue;
            }
            catch (Exception error)
            {
                if (!closing)
                {
                    UpdateMessage(I18n.T("آپدیت: ") + error.Message);
                    engine.LogException(error, "ui.update", "update");
                    retryUpdateAt = DateTime.UtcNow.AddMinutes(5);
                }
            }
            finally { checkingUpdate = false; if (!closing && !IsDisposed) update.Enabled = true; }
        }

        private bool CanInstallUpdate(bool startup)
        {
            return !closing && !engine.Busy && !engine.Running && !engine.Paused && !stopInProgress &&
                !polling && !syncingClientSettings && !applyingClientSettings && !controllingObs && (startup || detected && updateInstallAllowed);
        }

        private async Task<bool> TryApplyPreparedUpdate(bool startup = false)
        {
            if (preparedUpdate == null || checkingUpdate || installingUpdate || !CanInstallUpdate(startup)) return false;
            installingUpdate = true;
            var ready = preparedUpdate;
            try
            {
                string installer = await Task.Run(() => Updates.VerifyPrepared(ready));
                if (!CanInstallUpdate(startup) || preparedUpdate != ready) return false;
                string arguments = "--update --language=" + settings.Language + " --launch-tray";
                if (!startup || !trayOnly || !settings.AutoStart || Array.IndexOf(Environment.GetCommandLineArgs(), "--no-autostart") >= 0)
                    arguments += " --no-autostart";
                Updates.ConsumePrepared();
                Process.Start(new ProcessStartInfo(installer, arguments) {
                    UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden});
                Exit();
                return true;
            }
            catch (Exception error)
            {
                if (!closing)
                {
                    UpdateMessage(I18n.T("آپدیت: ") + error.Message);
                    engine.LogException(error, "ui.update-install", "update");
                    updateInstallAllowed = false;
                    preparedUpdate = null;
                    retryUpdateAt = DateTime.UtcNow.AddMinutes(5);
                }
                return false;
            }
            finally { installingUpdate = false; }
        }

        private async Task UpdateTick()
        {
            if (closing || !detected) return;
            if (DateTime.UtcNow >= retryUpdateAt && !checkingUpdate && !installingUpdate)
            {
                retryUpdateAt = DateTime.MaxValue;
                backgroundUpdate = CheckUpdate(false);
            }
            await TryApplyPreparedUpdate();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Zrmm
{
    internal static class I18n
    {
        private static string current = "fa";
        private static readonly Dictionary<string, string[]> Catalog = Read();
        private static Dictionary<string, string[]> Read()
        {
            using (var input = Assembly.GetExecutingAssembly().GetManifestResourceStream("Translations.json"))
            using (var reader = new StreamReader(input))
                return new JavaScriptSerializer().Deserialize<Dictionary<string, string[]>>(reader.ReadToEnd());
        }
        public static string Current
        {
            get { return current; }
            set { current = value == "en" || value == "ar" ? value : "fa"; }
        }
        public static bool Rtl { get { return current != "en"; } }
        public static string T(string text)
        {
            if (text == null) return "";
            string[] row;
            string original = text;
            if (!Catalog.TryGetValue(text, out row))
                foreach (var pair in Catalog)
                    if (pair.Value[0] == text || pair.Value[1] == text) { original = pair.Key; row = pair.Value; break; }
            if (row == null || current == "fa") return original;
            return row[current == "en" ? 0 : 1];
        }
        public static void Apply(Control root)
        {
            if (!(root is TextBoxBase) && !(root is ComboBox) && !(root is NumericUpDown)) root.Text = T(root.Text);
            var form = root as Form;
            if (form != null) { form.RightToLeft = Rtl ? RightToLeft.Yes : RightToLeft.No; form.RightToLeftLayout = Rtl; }
            var tabs = root as TabControl;
            if (tabs != null) tabs.RightToLeftLayout = Rtl;
            var label = root as Label;
            // The RTL form mirrors alignment as well as layout; Left becomes the visual right edge.
            if (label != null && !(label is LinkLabel)) label.TextAlign = ContentAlignment.MiddleLeft;
            var grid = root as DataGridView;
            if (grid != null) foreach (DataGridViewColumn column in grid.Columns) column.HeaderText = T(column.HeaderText);
            var combo = root as ComboBox;
            if (combo != null && combo.DropDownStyle == ComboBoxStyle.DropDownList && !combo.FormattingEnabled)
                for (int i = 0; i < combo.Items.Count; i++)
                {
                    string value = combo.Items[i] as string;
                    if (value != null)
                    { string translated = T(value); if (translated != value) combo.Items[i] = translated; }
                }
            if (root.ContextMenuStrip != null) foreach (ToolStripItem item in root.ContextMenuStrip.Items) item.Text = T(item.Text);
            var rich = root as RichTextBox;
            if (rich != null) rich.RightToLeft = Rtl ? RightToLeft.Yes : RightToLeft.No;
            foreach (Control child in root.Controls) Apply(child);
        }

        public static bool ChooseLanguage()
        {
            using (var window = new Form {Text = "ZRMM Studio · Language", ClientSize = new Size(430, 210),
                StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false, MinimizeBox = false, Font = new Font("Segoe UI", 11)})
            {
                window.Controls.Add(new Label {Text = "انتخاب زبان · Select language · اختر اللغة", AutoSize = false,
                    TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Top, Height = 65});
                var languages = new ComboBox {DropDownStyle = ComboBoxStyle.DropDownList, Left = 50, Top = 76, Width = 330};
                languages.Items.AddRange(new[] {"فارسی", "English", "العربية"});
                languages.SelectedIndex = Current == "en" ? 1 : Current == "ar" ? 2 : 0;
                var next = new Button {Text = "ادامه · Continue · متابعة", Left = 70, Top = 126, Width = 290, Height = 40, DialogResult = DialogResult.OK};
                window.Controls.Add(languages); window.Controls.Add(next); window.AcceptButton = next;
                if (window.ShowDialog() != DialogResult.OK) return false;
                Current = new[] {"fa", "en", "ar"}[languages.SelectedIndex]; return true;
            }
        }
    }
}

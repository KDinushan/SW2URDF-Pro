/*
Addition to SW2URDF (MIT license). Shows the pre-export checks and asks whether to export.
Developed by Kaushika Dinushan. Copyright (c) 2026 Kaushika Dinushan.
*/

using SW2URDF.URDFExport;
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SW2URDF.UI
{
    public class ProCheckDialog : Form
    {
        private readonly ListView list;

        private ProCheckDialog(ProReport report, string assemblyName)
        {
            Text = "SW2URDF Pro - checks before export (" + report.Summary() + ")";
            Width = 1100;
            Height = 620;
            StartPosition = FormStartPosition.CenterScreen;
            MinimizeBox = false;
            ShowIcon = false;

            Label head = new Label
            {
                Dock = DockStyle.Top,
                Height = 44,
                Padding = new Padding(8, 6, 8, 0),
                Text = report.Count("ERROR") > 0
                    ? "There are ERRORS. The URDF will probably be wrong. Fix them in SolidWorks / the property manager, or export anyway."
                    : (report.Count("WARN") > 0 ? "No errors. Please read the warnings." : "All checks passed."),
                ForeColor = report.Count("ERROR") > 0 ? Color.DarkRed : Color.Black
            };

            list = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                HeaderStyle = ColumnHeaderStyle.Nonclickable
            };
            list.Columns.Add("Level", 70);
            list.Columns.Add("Item", 190);
            list.Columns.Add("Message", 800);
            foreach (string level in new[] { "ERROR", "WARN", "INFO", "OK" })
            {
                foreach (ProFinding f in report.Findings.Where(x => x.Level == level))
                {
                    ListViewItem it = new ListViewItem(new[] { f.Level, f.Item, f.Message });
                    if (level == "ERROR") it.BackColor = Color.FromArgb(255, 220, 220);
                    else if (level == "WARN") it.BackColor = Color.FromArgb(255, 244, 205);
                    else if (level == "OK") it.ForeColor = Color.DarkGreen;
                    list.Items.Add(it);
                }
            }

            FlowLayoutPanel buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 44,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(6)
            };
            Button cancel = new Button { Text = "Cancel", Width = 110, DialogResult = DialogResult.Cancel };
            Button export = new Button
            {
                Text = report.Count("ERROR") > 0 ? "Export anyway" : "Export",
                Width = 130,
                DialogResult = DialogResult.OK
            };
            Button copy = new Button { Text = "Copy to clipboard", Width = 150 };
            copy.Click += (s, e) =>
            {
                try { Clipboard.SetText(report.ToText(assemblyName, null)); } catch (Exception) { }
            };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(export);
            buttons.Controls.Add(copy);
            AcceptButton = report.Count("ERROR") > 0 ? (IButtonControl)cancel : export;
            CancelButton = cancel;

            Controls.Add(list);
            Controls.Add(buttons);
            Controls.Add(head);
        }

        // True = go on with the export
        public static bool Confirm(ProReport report, string assemblyName)
        {
            using (ProCheckDialog d = new ProCheckDialog(report, assemblyName))
            {
                return d.ShowDialog() == DialogResult.OK;
            }
        }
    }
}

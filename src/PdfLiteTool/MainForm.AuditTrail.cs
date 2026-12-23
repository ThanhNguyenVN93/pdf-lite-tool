namespace PdfLiteTool;

public partial class MainForm
{
    // ---------------------------------------------------------------
    // 6.2.6 Nhật ký thao tác file (Edit Audit Trail)
    // ---------------------------------------------------------------
    private void OpenAuditTrailDialog()
    {
        using var dlg = new Form
        {
            Text = "Nhật ký thao tác file (Audit Trail)",
            Width = 900,
            Height = 520,
            FormBorderStyle = FormBorderStyle.Sizable,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
        };

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(8) };
        var onlyCurrentChk = new CheckBox { Text = "Chỉ hiện nhật ký của file đang mở", AutoSize = true, Checked = _filePath != null, Margin = new Padding(0, 6, 16, 0) };
        var refreshBtn = new Button { Text = "🔄 Làm mới", Width = 100, Height = 26 };
        var openFolderBtn = new Button { Text = "Mở thư mục chứa audit.json", Width = 190, Height = 26 };
        top.Controls.AddRange(new Control[] { onlyCurrentChk, refreshBtn, openFolderBtn });

        var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true };
        list.Columns.Add("Thời gian", 150);
        list.Columns.Add("Thao tác", 180);
        list.Columns.Add("Người dùng", 110);
        list.Columns.Add("Tệp", 260);
        list.Columns.Add("Chi tiết", 260);

        void Reload()
        {
            list.Items.Clear();
            var entries = onlyCurrentChk.Checked && _filePath != null
                ? AuditTrail.GetEventsForFile(_filePath)
                : AuditTrail.GetAllEvents();

            entries = entries.OrderByDescending(e => e.TimestampLocal).ToList();
            if (entries.Count == 0)
            {
                list.Items.Add(new ListViewItem("(Chưa có nhật ký nào được ghi nhận)"));
                return;
            }
            foreach (var e in entries)
            {
                var lv = new ListViewItem(e.TimestampLocal.ToString("dd/MM/yyyy HH:mm:ss"));
                lv.SubItems.Add(e.Action);
                lv.SubItems.Add(e.User);
                lv.SubItems.Add(Path.GetFileName(e.FilePath));
                lv.SubItems.Add(e.Detail);
                list.Items.Add(lv);
            }
        }

        onlyCurrentChk.CheckedChanged += (_, _) => Reload();
        refreshBtn.Click += (_, _) => Reload();
        openFolderBtn.Click += (_, _) =>
        {
            try
            {
                string dir = Path.GetDirectoryName(AuditTrail.AuditFilePath)!;
                Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
            }
            catch { }
        };

        dlg.Controls.Add(list);
        dlg.Controls.Add(top);
        UiTheme.StyleDialog(dlg);
        Reload();
        dlg.ShowDialog(this);
    }
}

using PdfSharp.Drawing;
using PdfSharp.Pdf.Security;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    // ---------------------------------------------------------------
    // 3. Chế độ Đóng sách in 2 mặt (Booklet Imposition)
    // ---------------------------------------------------------------
    private void OpenBookletImpositionDialog()
    {
        if (_document == null || _filePath == null || _pageCount < 2)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF có ít nhất 2 trang để dàn trang đóng sách.", "Đóng sách (Booklet)", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        int paddedTotal = ((_pageCount + 3) / 4) * 4;
        int sheets = paddedTotal / 4;

        using var dlg = new Form
        {
            Text = "Dàn trang đóng sách in 2 mặt (Booklet Imposition)",
            Width = 480,
            Height = 290,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
        };

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(16),
        };

        layout.Controls.Add(new Label
        {
            Text = $"Tài liệu gốc: {_pageCount} trang → Tự động đệm thành {paddedTotal} trang ({sheets} tờ in 2 mặt).",
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 10),
        });

        layout.Controls.Add(new Label { Text = "Khổ giấy đích (Ngang):", AutoSize = true });
        var paperCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 428, Margin = new Padding(0, 2, 0, 10) };
        paperCombo.Items.AddRange(new object[] { "A4 Ngang (2 trang A5 cạnh nhau)", "A3 Ngang (2 trang A4 cạnh nhau)" });
        paperCombo.SelectedIndex = 0;

        var foldLineChk = new CheckBox { Text = "Vẽ đường kẻ giữa mờ làm dấu gấp gáy sách", Checked = true, AutoSize = true, Margin = new Padding(0, 2, 0, 14) };

        var btns = new FlowLayoutPanel { Width = 428, Height = 40, FlowDirection = FlowDirection.RightToLeft };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 84, Height = 30 };
        var runBtn = new Button { Text = "Dàn trang & Lưu PDF...", DialogResult = DialogResult.OK, Width = 165, Height = 30 };
        btns.Controls.AddRange(new Control[] { cancelBtn, runBtn });

        layout.Controls.AddRange(new Control[] { paperCombo, foldLineChk, btns });
        dlg.Controls.Add(layout);
        dlg.AcceptButton = runBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        using var sfd = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF dàn trang đóng sách",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_booklet.pdf",
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        double sheetW = paperCombo.SelectedIndex == 1 ? 1190.55 : 841.89;
        double sheetH = paperCombo.SelectedIndex == 1 ? 841.89 : 595.28;
        bool drawFold = foldLineChk.Checked;

        Cursor = Cursors.WaitCursor;
        BeginProgress("Đang dàn trang đóng sách...", sheets * 2);
        try
        {
            using var form = XPdfForm.FromFile(_filePath);
            using var output = new SharpPdfDocument();

            void DrawHalfPage(XGraphics gfx, int oneBasedPage, double boxX, double boxW, double boxH)
            {
                if (oneBasedPage < 1 || oneBasedPage > _pageCount) return;
                form.PageNumber = oneBasedPage;
                double srcW = form.PointWidth;
                double srcH = form.PointHeight;
                double ratio = Math.Min((boxW - 12) / srcW, (boxH - 12) / srcH);
                double dw = srcW * ratio;
                double dh = srcH * ratio;
                double x = boxX + (boxW - dw) / 2;
                double y = (boxH - dh) / 2;
                gfx.DrawImage(form, x, y, dw, dh);
            }

            double halfW = sheetW / 2.0;
            var foldPen = new XPen(XColor.FromArgb(130, 148, 163, 184), 0.7) { DashStyle = XDashStyle.Dot };

            for (int k = 0; k < sheets; k++)
            {
                // Mặt trước tờ k: (N - 2k, 2k + 1)
                ReportProgress(k * 2 + 1, sheets * 2, $"Tờ {k + 1}/{sheets} (Mặt trước)");
                var front = output.AddPage();
                front.Width = XUnit.FromPoint(sheetW);
                front.Height = XUnit.FromPoint(sheetH);
                using (var gfx = XGraphics.FromPdfPage(front))
                {
                    DrawHalfPage(gfx, paddedTotal - 2 * k, 0, halfW, sheetH);
                    DrawHalfPage(gfx, 2 * k + 1, halfW, halfW, sheetH);
                    if (drawFold) gfx.DrawLine(foldPen, halfW, 0, halfW, sheetH);
                }

                // Mặt sau tờ k: (2k + 2, N - 2k - 1)
                ReportProgress(k * 2 + 2, sheets * 2, $"Tờ {k + 1}/{sheets} (Mặt sau)");
                var back = output.AddPage();
                back.Width = XUnit.FromPoint(sheetW);
                back.Height = XUnit.FromPoint(sheetH);
                using (var gfx = XGraphics.FromPdfPage(back))
                {
                    DrawHalfPage(gfx, 2 * k + 2, 0, halfW, sheetH);
                    DrawHalfPage(gfx, paddedTotal - 2 * k - 1, halfW, halfW, sheetH);
                    if (drawFold) gfx.DrawLine(foldPen, halfW, 0, halfW, sheetH);
                }
            }

            output.Save(sfd.FileName);
            AppLogger.Info("Booklet", $"Đã dàn {sheets} tờ ({output.PageCount} mặt) -> '{sfd.FileName}'");
            MessageBox.Show(this, $"Đã dàn trang đóng sách ({sheets} tờ, in 2 mặt lật cạnh ngắn):\n{Path.GetFileName(sfd.FileName)}", "Đóng sách (Booklet)", MessageBoxButtons.OK, MessageBoxIcon.Information);
            LoadDocument(sfd.FileName);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Booklet", "Dàn trang đóng sách thất bại", ex);
            MessageBox.Show(this, $"Dàn trang thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            EndProgress();
            Cursor = Cursors.Default;
        }
    }

    // ---------------------------------------------------------------
    // 4. Khóa quyền chi tiết PDF (Owner Password & Permissions)
    // ---------------------------------------------------------------
    private void OpenPdfPermissionsDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi thiết lập phân quyền bảo mật.", "Phân quyền PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Phân quyền bảo mật chi tiết PDF (Owner Password)",
            Width = 460,
            Height = 400,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
        };

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(16),
        };

        layout.Controls.Add(new Label { Text = "Mật khẩu chủ (Owner Password — bắt buộc để đổi quyền):", AutoSize = true });
        var ownerPassBox = new TextBox { Width = 410, UseSystemPasswordChar = true, Margin = new Padding(0, 2, 0, 8) };

        layout.Controls.Add(new Label { Text = "Mật khẩu mở tệp (User Password — bỏ trống nếu ai cũng mở xem được):", AutoSize = true });
        var userPassBox = new TextBox { Width = 410, UseSystemPasswordChar = true, Margin = new Padding(0, 2, 0, 10) };

        layout.Controls.Add(new Label { Text = "Quyền cho phép người xem thực hiện:", Font = new Font("Segoe UI", 9f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 0, 0, 4) });

        var chkPrint = new CheckBox { Text = "Cho phép in tài liệu", Checked = true, AutoSize = true };
        var chkHighPrint = new CheckBox { Text = "Cho phép in chất lượng cao", Checked = true, AutoSize = true };
        var chkCopy = new CheckBox { Text = "Cho phép sao chép (Copy) chữ & hình ảnh", Checked = false, AutoSize = true };
        var chkModify = new CheckBox { Text = "Cho phép chỉnh sửa nội dung tài liệu", Checked = false, AutoSize = true };
        var chkAnnot = new CheckBox { Text = "Cho phép thêm chú thích / bình luận", Checked = false, AutoSize = true };
        var chkAssemble = new CheckBox { Text = "Cho phép thêm / xóa / xoay trang", Checked = false, AutoSize = true };
        var chkForms = new CheckBox { Text = "Cho phép điền biểu mẫu (Forms)", Checked = true, AutoSize = true };

        var btns = new FlowLayoutPanel { Width = 410, Height = 42, FlowDirection = FlowDirection.RightToLeft, Margin = new Padding(0, 10, 0, 0) };
        var cancelBtn = new Button { Text = "Huỷ", DialogResult = DialogResult.Cancel, Width = 84, Height = 30 };
        var saveBtn = new Button { Text = "Áp dụng & Lưu PDF...", DialogResult = DialogResult.OK, Width = 165, Height = 30 };
        btns.Controls.AddRange(new Control[] { cancelBtn, saveBtn });

        layout.Controls.AddRange(new Control[]
        {
            ownerPassBox, userPassBox,
            chkPrint, chkHighPrint, chkCopy, chkModify, chkAnnot, chkAssemble, chkForms,
            btns
        });
        dlg.Controls.Add(layout);
        dlg.AcceptButton = saveBtn;
        dlg.CancelButton = cancelBtn;
        UiTheme.StyleDialog(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (string.IsNullOrEmpty(ownerPassBox.Text))
        {
            MessageBox.Show(this, "Vui lòng nhập Mật khẩu chủ (Owner Password).", "Phân quyền PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var sfd = new SaveFileDialog
        {
            Filter = "Tệp PDF (*.pdf)|*.pdf",
            Title = "Lưu tệp PDF đã khóa quyền",
            FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_phanquyen.pdf",
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
            var sec = doc.SecuritySettings;
            sec.OwnerPassword = ownerPassBox.Text;
            if (!string.IsNullOrEmpty(userPassBox.Text))
            {
                sec.UserPassword = userPassBox.Text;
            }
            sec.PermitPrint = chkPrint.Checked;
            sec.PermitFullQualityPrint = chkHighPrint.Checked;
            sec.PermitExtractContent = chkCopy.Checked;
            sec.PermitModifyDocument = chkModify.Checked;
            sec.PermitAnnotations = chkAnnot.Checked;
            sec.PermitAssembleDocument = chkAssemble.Checked;
            sec.PermitFormsFill = chkForms.Checked;

            doc.Save(sfd.FileName);
            AppLogger.Info("PdfPermissions", $"Đã khóa quyền '{_filePath}' -> '{sfd.FileName}' (copy={chkCopy.Checked}, print={chkPrint.Checked}, modify={chkModify.Checked})");
            MessageBox.Show(this, $"Đã áp dụng phân quyền bảo mật và lưu:\n{Path.GetFileName(sfd.FileName)}", "Phân quyền PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            AppLogger.Error("PdfPermissions", "Khóa quyền PDF thất bại", ex);
            MessageBox.Show(this, $"Khóa quyền thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}

using PdfiumViewer;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    private sealed class StoryboardPageItem
    {
        public string SourcePdfPath { get; init; } = "";
        public int ZeroBasedPageIndex { get; init; }
        public int RotationDegrees { get; set; }
        public Image? Thumbnail { get; set; }
        public bool Selected { get; set; }
    }

    // ---------------------------------------------------------------
    // 4. Trình sắp xếp trang toàn màn hình (Visual Page Storyboard)
    // ---------------------------------------------------------------
    private void OpenVisualStoryboardDialog()
    {
        var items = new List<StoryboardPageItem>();
        var openedDocs = new Dictionary<string, PdfiumViewer.PdfDocument>(StringComparer.OrdinalIgnoreCase);

        void LoadPdfIntoStoryboard(string path)
        {
            if (!openedDocs.TryGetValue(path, out var pDoc))
            {
                var loaded = LoadPdfWithPasswordRetry(path);
                if (loaded == null) return;
                pDoc = loaded;
                openedDocs[path] = pDoc;
            }

            string shortName = Path.GetFileName(path);
            for (int i = 0; i < pDoc.PageCount; i++)
            {
                var sz = pDoc.PageSizes[i];
                double ratio = sz.Width / Math.Max(1f, sz.Height);
                int tw = ratio >= 1 ? 148 : Math.Max(60, (int)(185 * ratio));
                int th = ratio >= 1 ? Math.Max(60, (int)(148 / ratio)) : 185;
                var bmp = pDoc.Render(i, tw, th, 96, 96, false);
                items.Add(new StoryboardPageItem
                {
                    SourcePdfPath = path,
                    ZeroBasedPageIndex = i,
                    Thumbnail = bmp,
                });
            }
        }

        try
        {
            if (!string.IsNullOrEmpty(_filePath) && File.Exists(_filePath))
            {
                LoadPdfIntoStoryboard(_filePath);
            }
            else
            {
                using var ofd = new OpenFileDialog
                {
                    Filter = "Tệp PDF (*.pdf)|*.pdf",
                    Multiselect = true,
                    Title = "Chọn các tệp PDF để sắp xếp trang trực quan",
                };
                if (ofd.ShowDialog(this) != DialogResult.OK || ofd.FileNames.Length == 0) return;
                foreach (var f in ofd.FileNames) LoadPdfIntoStoryboard(f);
            }

            if (items.Count == 0) return;

            using var dlg = new Form
            {
                Text = "Trình sắp xếp trang trực quan (Visual Storyboard)",
                Width = 1120,
                Height = 740,
                MinimumSize = new Size(880, 560),
                StartPosition = FormStartPosition.CenterParent,
            };

            var topBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 46,
                FlowDirection = FlowDirection.LeftToRight,
                Padding = new Padding(10, 8, 10, 6),
                BackColor = UiTheme.SurfaceAlt,
            };

            var addPdfBtn = new Button { Text = "+ Thêm PDF...", Width = 110, Height = 30 };
            var rotLBtn = new Button { Text = "⟲ Xoay trái", Width = 95, Height = 30 };
            var rotRBtn = new Button { Text = "⟳ Xoay phải", Width = 98, Height = 30 };
            var dupBtn = new Button { Text = "Nhân bản", Width = 85, Height = 30 };
            var delBtn = new Button { Text = "Xoá chọn", Width = 85, Height = 30 };
            var moveLeftBtn = new Button { Text = "◀ Lên", Width = 68, Height = 30 };
            var moveRightBtn = new Button { Text = "Sau ▶", Width = 68, Height = 30 };
            var countLbl = new Label { AutoSize = true, Margin = new Padding(10, 7, 10, 0), Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            var exportBtn = new Button { Text = "💾 Xuất PDF mới...", Width = 140, Height = 30 };

            topBar.Controls.AddRange(new Control[]
            {
                addPdfBtn, rotLBtn, rotRBtn, dupBtn, delBtn, moveLeftBtn, moveRightBtn, countLbl, exportBtn
            });

            var grid = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                Padding = new Padding(14),
                BackColor = UiTheme.CanvasBg,
                AllowDrop = true,
            };

            void RebuildCards()
            {
                grid.SuspendLayout();
                grid.Controls.Clear();
                countLbl.Text = $"Tổng: {items.Count} trang (Kéo thả thẻ để đổi chỗ)";

                for (int idx = 0; idx < items.Count; idx++)
                {
                    int capturedIdx = idx;
                    var item = items[idx];

                    var card = new Panel
                    {
                        Width = 170,
                        Height = 235,
                        Margin = new Padding(8),
                        BackColor = item.Selected ? Color.FromArgb(219, 234, 254) : UiTheme.Surface,
                        BorderStyle = BorderStyle.FixedSingle,
                        Cursor = Cursors.Hand,
                        Tag = capturedIdx,
                        AllowDrop = true,
                    };

                    var pic = new PictureBox
                    {
                        Dock = DockStyle.Fill,
                        SizeMode = PictureBoxSizeMode.Zoom,
                        Image = item.Thumbnail,
                        BackColor = Color.Transparent,
                        Padding = new Padding(6),
                    };

                    var lbl = new Label
                    {
                        Dock = DockStyle.Bottom,
                        Height = 32,
                        Text = $"#{idx + 1} • {Path.GetFileNameWithoutExtension(item.SourcePdfPath)} (Tr.{item.ZeroBasedPageIndex + 1})",
                        TextAlign = ContentAlignment.MiddleCenter,
                        Font = new Font("Segoe UI", 8f, item.Selected ? FontStyle.Bold : FontStyle.Regular),
                    };

                    void OnCardMouseDown(object? s, MouseEventArgs me)
                    {
                        if (me.Button != MouseButtons.Left) return;
                        if ((ModifierKeys & Keys.Control) == 0 && !item.Selected)
                        {
                            foreach (var it in items) it.Selected = false;
                        }
                        item.Selected = true;
                        RebuildCards();
                        card.DoDragDrop(capturedIdx, DragDropEffects.Move);
                    }

                    card.DragEnter += (_, de) =>
                    {
                        if (de.Data?.GetDataPresent(typeof(int)) == true) de.Effect = DragDropEffects.Move;
                    };
                    card.DragDrop += (_, de) =>
                    {
                        if (de.Data?.GetData(typeof(int)) is int srcIdx && srcIdx != capturedIdx && srcIdx >= 0 && srcIdx < items.Count)
                        {
                            var moved = items[srcIdx];
                            items.RemoveAt(srcIdx);
                            items.Insert(capturedIdx, moved);
                            RebuildCards();
                        }
                    };

                    pic.MouseDown += OnCardMouseDown;
                    lbl.MouseDown += OnCardMouseDown;
                    card.MouseDown += OnCardMouseDown;

                    card.Controls.Add(pic);
                    card.Controls.Add(lbl);
                    grid.Controls.Add(card);
                }
                grid.ResumeLayout();
            }

            addPdfBtn.Click += (_, _) =>
            {
                using var ofd = new OpenFileDialog { Filter = "Tệp PDF (*.pdf)|*.pdf", Multiselect = true };
                if (ofd.ShowDialog(dlg) == DialogResult.OK)
                {
                    foreach (var f in ofd.FileNames) LoadPdfIntoStoryboard(f);
                    RebuildCards();
                }
            };

            void RotateSelected(int delta)
            {
                foreach (var it in items.Where(x => x.Selected))
                {
                    it.RotationDegrees = (it.RotationDegrees + delta + 360) % 360;
                    if (it.Thumbnail != null)
                    {
                        var clone = (Image)it.Thumbnail.Clone();
                        clone.RotateFlip(delta > 0 ? RotateFlipType.Rotate90FlipNone : RotateFlipType.Rotate270FlipNone);
                        it.Thumbnail.Dispose();
                        it.Thumbnail = clone;
                    }
                }
                RebuildCards();
            }

            rotLBtn.Click += (_, _) => RotateSelected(-90);
            rotRBtn.Click += (_, _) => RotateSelected(90);

            dupBtn.Click += (_, _) =>
            {
                var selected = items.Select((it, idx) => (it, idx)).Where(x => x.it.Selected).ToList();
                for (int i = selected.Count - 1; i >= 0; i--)
                {
                    var src = selected[i].it;
                    items.Insert(selected[i].idx + 1, new StoryboardPageItem
                    {
                        SourcePdfPath = src.SourcePdfPath,
                        ZeroBasedPageIndex = src.ZeroBasedPageIndex,
                        RotationDegrees = src.RotationDegrees,
                        Thumbnail = src.Thumbnail != null ? (Image)src.Thumbnail.Clone() : null,
                    });
                }
                RebuildCards();
            };

            delBtn.Click += (_, _) =>
            {
                if (items.Count <= 1) return;
                for (int i = items.Count - 1; i >= 0; i--)
                {
                    if (items[i].Selected && items.Count > 1)
                    {
                        items[i].Thumbnail?.Dispose();
                        items.RemoveAt(i);
                    }
                }
                RebuildCards();
            };

            moveLeftBtn.Click += (_, _) =>
            {
                int idx = items.FindIndex(x => x.Selected);
                if (idx > 0)
                {
                    (items[idx - 1], items[idx]) = (items[idx], items[idx - 1]);
                    RebuildCards();
                }
            };

            moveRightBtn.Click += (_, _) =>
            {
                int idx = items.FindIndex(x => x.Selected);
                if (idx >= 0 && idx < items.Count - 1)
                {
                    (items[idx + 1], items[idx]) = (items[idx], items[idx + 1]);
                    RebuildCards();
                }
            };

            exportBtn.Click += (_, _) =>
            {
                using var sfd = new SaveFileDialog
                {
                    Filter = "Tệp PDF (*.pdf)|*.pdf",
                    Title = "Xuất tệp PDF đã sắp xếp",
                    FileName = string.IsNullOrEmpty(_filePath) ? "Storyboard_Export.pdf" : $"{Path.GetFileNameWithoutExtension(_filePath)}_storyboard.pdf",
                };
                if (sfd.ShowDialog(dlg) != DialogResult.OK) return;

                try
                {
                    using var output = new SharpPdfDocument();
                    var sharpCache = new Dictionary<string, SharpPdfDocument>(StringComparer.OrdinalIgnoreCase);
                    try
                    {
                        foreach (var it in items)
                        {
                            if (!sharpCache.TryGetValue(it.SourcePdfPath, out var srcSharp))
                            {
                                srcSharp = SharpPdfReader.Open(it.SourcePdfPath, SharpPdfOpenMode.Import);
                                sharpCache[it.SourcePdfPath] = srcSharp;
                            }
                            var added = output.AddPage(srcSharp.Pages[it.ZeroBasedPageIndex]);
                            if (it.RotationDegrees != 0)
                            {
                                added.Rotate = (added.Rotate + it.RotationDegrees) % 360;
                            }
                        }
                        output.Save(sfd.FileName);
                    }
                    finally
                    {
                        foreach (var d in sharpCache.Values) d.Dispose();
                    }

                    AppLogger.Info("VisualStoryboard", $"Đã xuất {items.Count} trang -> '{sfd.FileName}'");
                    MessageBox.Show(dlg, $"Đã xuất {items.Count} trang thành:\n{Path.GetFileName(sfd.FileName)}", "Visual Storyboard", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    dlg.DialogResult = DialogResult.OK;
                    LoadDocument(sfd.FileName);
                }
                catch (Exception ex)
                {
                    AppLogger.Error("VisualStoryboard", "Xuất PDF thất bại", ex);
                    MessageBox.Show(dlg, $"Xuất PDF thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };

            dlg.Controls.Add(grid);
            dlg.Controls.Add(topBar);
            UiTheme.StyleDialog(dlg);
            RebuildCards();
            dlg.ShowDialog(this);
        }
        finally
        {
            foreach (var it in items) it.Thumbnail?.Dispose();
            foreach (var d in openedDocs.Values) d.Dispose();
        }
    }

    // ---------------------------------------------------------------
    // 5. Tạo ô nhập liệu PDF tương tác (AcroForm Field Builder)
    // ---------------------------------------------------------------
    private sealed class AcroFieldSpec
    {
        public string Name { get; init; } = "";
        public bool IsCheckBox { get; init; }
        public int PageNumber { get; init; }
        public float NormX { get; init; }
        public float NormY { get; init; }
        public double WidthPt { get; init; }
        public double HeightPt { get; init; }
    }

    private void OpenAcroFormBuilderDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi thêm ô nhập liệu tương tác.", "Tạo biểu mẫu PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = $"Tạo ô nhập liệu PDF tương tác (AcroForm) — {Path.GetFileName(_filePath)}",
            Width = 960,
            Height = 640,
            MinimumSize = new Size(820, 540),
            StartPosition = FormStartPosition.CenterParent,
        };

        var fields = new List<AcroFieldSpec>();
        int previewPage = Math.Clamp(_selectedPage, 1, _pageCount);

        var leftPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            Width = 315,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(12),
            BackColor = UiTheme.SurfaceAlt,
        };

        leftPanel.Controls.Add(new Label { Text = "THÊM Ô NHẬP LIỆU TƯƠNG TÁC", Font = new Font("Segoe UI", 9f, FontStyle.Bold), AutoSize = true, Margin = new Padding(0, 0, 0, 8) });

        var kindCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 285, Margin = new Padding(0, 2, 0, 8) };
        kindCombo.Items.AddRange(new object[] { "Ô nhập văn bản (TextBox)", "Ô đánh dấu (CheckBox)" });
        kindCombo.SelectedIndex = 0;

        leftPanel.Controls.Add(new Label { Text = "Tên trường (không dấu, viết liền):", AutoSize = true });
        var nameBox = new TextBox { Text = "ho_ten", Width = 285, Margin = new Padding(0, 2, 0, 8) };

        var sizeRow = new FlowLayoutPanel { Width = 288, Height = 30, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 2, 0, 8) };
        var wNum = new NumericUpDown { Minimum = 14, Maximum = 480, Value = 180, Width = 62 };
        var hNum = new NumericUpDown { Minimum = 14, Maximum = 200, Value = 22, Width = 62 };
        sizeRow.Controls.AddRange(new Control[]
        {
            new Label { Text = "Rộng:", AutoSize = true, Margin = new Padding(0, 6, 2, 0) }, wNum,
            new Label { Text = "Cao:", AutoSize = true, Margin = new Padding(8, 6, 2, 0) }, hNum
        });

        kindCombo.SelectedIndexChanged += (_, _) =>
        {
            if (kindCombo.SelectedIndex == 1) { wNum.Value = 16; hNum.Value = 16; nameBox.Text = $"chon_{fields.Count + 1}"; }
            else { wNum.Value = 180; hNum.Value = 22; nameBox.Text = $"truong_{fields.Count + 1}"; }
        };

        var fieldList = new ListBox { Width = 285, Height = 210, Margin = new Padding(0, 6, 0, 6) };
        var removeBtn = new Button { Text = "Xoá trường đang chọn", Width = 150, Height = 28, Margin = new Padding(0, 0, 0, 12) };
        var saveBtn = new Button { Text = "💾 Lưu PDF biểu mẫu...", Width = 285, Height = 36 };

        leftPanel.Controls.AddRange(new Control[]
        {
            kindCombo, nameBox, sizeRow,
            new Label { Text = "Bấm chuột lên trang bên phải để đặt ô:", AutoSize = true, Margin = new Padding(0, 4, 0, 2) },
            fieldList, removeBtn, saveBtn
        });

        var rightPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10), BackColor = UiTheme.CanvasBg };
        var pageNav = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 34, FlowDirection = FlowDirection.LeftToRight };
        var prevBtn = new Button { Text = "◀", Width = 36, Height = 26 };
        var nextBtn = new Button { Text = "▶", Width = 36, Height = 26 };
        var pageLbl = new Label { AutoSize = true, Margin = new Padding(8, 5, 0, 0) };
        pageNav.Controls.AddRange(new Control[] { prevBtn, nextBtn, pageLbl });

        var previewBox = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = UiTheme.CanvasBg, Cursor = Cursors.Cross };
        rightPanel.Controls.Add(previewBox);
        rightPanel.Controls.Add(pageNav);

        void RenderPreview()
        {
            pageLbl.Text = $"Trang {previewPage}/{_pageCount} — Bấm chuột để đặt trường";
            var sz = _document.PageSizes[previewPage - 1];
            int w = Math.Max(400, (int)(sz.Width * 1.3));
            int h = Math.Max(400, (int)(sz.Height * 1.3));
            var bmp = (Bitmap)_document.Render(previewPage - 1, w, h, 96, 96, PdfRotation.Rotate0, PdfRenderFlags.Annotations);
            using (var g = Graphics.FromImage(bmp))
            {
                using var fillBrush = new SolidBrush(Color.FromArgb(80, 59, 130, 246));
                using var pen = new Pen(Color.FromArgb(220, 37, 99, 235), 1.6f);
                using var fnt = new Font("Segoe UI", 8.5f, FontStyle.Bold);
                foreach (var f in fields.Where(x => x.PageNumber == previewPage))
                {
                    float px = f.NormX * bmp.Width;
                    float py = f.NormY * bmp.Height;
                    float pw = (float)(f.WidthPt / sz.Width * bmp.Width);
                    float ph = (float)(f.HeightPt / sz.Height * bmp.Height);
                    g.FillRectangle(fillBrush, px, py, pw, ph);
                    g.DrawRectangle(pen, px, py, pw, ph);
                    g.DrawString(f.Name, fnt, Brushes.DarkBlue, px + 2, py + 1);
                }
            }
            var old = previewBox.Image;
            previewBox.Image = bmp;
            old?.Dispose();
        }

        void RefreshList()
        {
            fieldList.Items.Clear();
            foreach (var f in fields)
            {
                fieldList.Items.Add($"Tr.{f.PageNumber} | {(f.IsCheckBox ? "[✓]" : "[Text]")} {f.Name}");
            }
        }

        previewBox.MouseClick += (_, me) =>
        {
            if (previewBox.Image == null) return;
            float imgRatio = previewBox.Image.Width / (float)previewBox.Image.Height;
            float boxRatio = previewBox.Width / (float)Math.Max(1, previewBox.Height);
            float drawW, drawH, offX, offY;
            if (imgRatio > boxRatio)
            {
                drawW = previewBox.Width; drawH = drawW / imgRatio; offX = 0; offY = (previewBox.Height - drawH) / 2f;
            }
            else
            {
                drawH = previewBox.Height; drawW = drawH * imgRatio; offX = (previewBox.Width - drawW) / 2f; offY = 0;
            }

            float nx = (me.X - offX) / drawW;
            float ny = (me.Y - offY) / drawH;
            if (nx < 0 || nx > 1 || ny < 0 || ny > 1) return;

            string fName = string.IsNullOrWhiteSpace(nameBox.Text) ? $"field_{fields.Count + 1}" : nameBox.Text.Trim();
            fields.Add(new AcroFieldSpec
            {
                Name = fName,
                IsCheckBox = kindCombo.SelectedIndex == 1,
                PageNumber = previewPage,
                NormX = nx,
                NormY = ny,
                WidthPt = (double)wNum.Value,
                HeightPt = (double)hNum.Value,
            });
            nameBox.Text = $"truong_{fields.Count + 1}";
            RefreshList();
            RenderPreview();
        };

        removeBtn.Click += (_, _) =>
        {
            int idx = fieldList.SelectedIndex;
            if (idx < 0 || idx >= fields.Count) return;
            fields.RemoveAt(idx);
            RefreshList();
            RenderPreview();
        };
        prevBtn.Click += (_, _) => { if (previewPage > 1) { previewPage--; RenderPreview(); } };
        nextBtn.Click += (_, _) => { if (previewPage < _pageCount) { previewPage++; RenderPreview(); } };

        saveBtn.Click += (_, _) =>
        {
            if (fields.Count == 0)
            {
                MessageBox.Show(dlg, "Hãy đặt ít nhất 1 ô nhập liệu lên trang.", "Tạo biểu mẫu PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            using var sfd = new SaveFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Title = "Lưu tệp PDF biểu mẫu tương tác",
                FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_bieumau.pdf",
            };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;

            try
            {
                using var doc = SharpPdfReader.Open(_filePath, SharpPdfOpenMode.Modify);
                var acroForm = doc.Internals.Catalog.Elements.GetDictionary("/AcroForm");
                if (acroForm == null)
                {
                    acroForm = new PdfDictionary(doc);
                    doc.Internals.Catalog.Elements["/AcroForm"] = acroForm;
                }
                acroForm.Elements["/NeedAppearances"] = new PdfBoolean(true);
                acroForm.Elements["/DA"] = new PdfString("/Helv 11 Tf 0 g");

                var fieldsArr = acroForm.Elements.GetArray("/Fields");
                if (fieldsArr == null)
                {
                    fieldsArr = new PdfArray(doc);
                    acroForm.Elements["/Fields"] = fieldsArr;
                }

                foreach (var f in fields)
                {
                    var page = doc.Pages[f.PageNumber - 1];
                    double x1 = f.NormX * page.Width.Point;
                    double yTop = page.Height.Point - (f.NormY * page.Height.Point);
                    double yBottom = yTop - f.HeightPt;
                    double x2 = x1 + f.WidthPt;

                    var widget = new PdfDictionary(doc);
                    doc.Internals.AddObject(widget);
                    widget.Elements["/Type"] = new PdfName("/Annot");
                    widget.Elements["/Subtype"] = new PdfName("/Widget");
                    widget.Elements["/FT"] = new PdfName(f.IsCheckBox ? "/Btn" : "/Tx");
                    widget.Elements["/T"] = new PdfString(f.Name, PdfStringEncoding.Unicode);
                    widget.Elements["/F"] = new PdfInteger(4);
                    widget.Elements["/P"] = page.Reference!;
                    widget.Elements["/DA"] = new PdfString(f.IsCheckBox ? "/ZaDb 11 Tf 0 g" : "/Helv 11 Tf 0 g");

                    var rect = new PdfArray(doc);
                    rect.Elements.Add(new PdfReal(x1));
                    rect.Elements.Add(new PdfReal(yBottom));
                    rect.Elements.Add(new PdfReal(x2));
                    rect.Elements.Add(new PdfReal(yTop));
                    widget.Elements["/Rect"] = rect;

                    var mk = new PdfDictionary(doc);
                    mk.Elements["/BC"] = new PdfLiteral("[0.2 0.4 0.8]");
                    mk.Elements["/BG"] = new PdfLiteral("[0.96 0.98 1.0]");
                    widget.Elements["/MK"] = mk;

                    var annots = page.Elements.GetArray("/Annots");
                    if (annots == null)
                    {
                        annots = new PdfArray(doc);
                        page.Elements["/Annots"] = annots;
                    }
                    annots.Elements.Add(widget.Reference!);
                    fieldsArr.Elements.Add(widget.Reference!);
                }

                doc.Save(sfd.FileName);
                AppLogger.Info("AcroFormBuilder", $"Đã thêm {fields.Count} trường biểu mẫu -> '{sfd.FileName}'");
                MessageBox.Show(dlg, $"Đã tạo {fields.Count} ô nhập liệu tương tác và lưu:\n{Path.GetFileName(sfd.FileName)}", "Tạo biểu mẫu PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
                dlg.DialogResult = DialogResult.OK;
                LoadDocument(sfd.FileName);
            }
            catch (Exception ex)
            {
                AppLogger.Error("AcroFormBuilder", "Tạo biểu mẫu thất bại", ex);
                MessageBox.Show(dlg, $"Tạo biểu mẫu thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        dlg.Controls.Add(rightPanel);
        dlg.Controls.Add(leftPanel);
        UiTheme.StyleDialog(dlg);
        RenderPreview();
        dlg.ShowDialog(this);
    }
}

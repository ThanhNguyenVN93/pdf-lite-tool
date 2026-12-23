using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Guna.UI2.WinForms;
using PdfiumViewer;
using PdfSharp.Drawing;
using Tesseract;
using Cv = OpenCvSharp;
using CvMat = OpenCvSharp.Mat;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    private const string WiaFormatPng = "{B96B3CAE-0728-11D3-9D7B-0000F81EF32E}";
    private const string WiaFormatBmp = "{B96B3CAB-0728-11D3-9D7B-0000F81EF32E}";
    private const int WiaErrorPaperEmpty = unchecked((int)0x80210003);

    private enum CleanScanMode
    {
        KeepColorStamps = 0,
        CrispBlackWhite = 1,
        DeskewOnly = 2,
    }

    // ---------------------------------------------------------------
    // Nhóm 4.1: Nhận tài liệu trực tiếp từ máy Scan (Windows WIA)
    // ---------------------------------------------------------------
    private void ScanFromWiaDevice()
    {
        var scannedPages = new List<Bitmap>();

        using var dlg = new Form
        {
            Text = "Quét tài liệu từ máy Scan (WIA)",
            Width = 920,
            Height = 620,
            MinimumSize = new Size(780, 520),
            StartPosition = FormStartPosition.CenterParent,
        };

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(12),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 310));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        // Cột trái: Thiết bị & Tùy chọn quét
        var leftPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 10, 0) };
        var leftStack = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
        };
        leftPanel.Controls.Add(leftStack);

        var deviceLabel = new Label { Text = "Máy Scan (WIA):", AutoSize = true, Margin = new Padding(0, 0, 0, 4) };
        var deviceRow = new FlowLayoutPanel { Width = 286, AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        var deviceCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 212 };
        var refreshBtn = new Button { Text = "Làm mới", Width = 68, Height = 25, Margin = new Padding(6, 0, 0, 0) };
        deviceRow.Controls.Add(deviceCombo);
        deviceRow.Controls.Add(refreshBtn);

        var sourceLabel = new Label { Text = "Nguồn giấy:", AutoSize = true, Margin = new Padding(0, 2, 0, 4) };
        var sourceCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 286, Margin = new Padding(0, 0, 0, 8) };
        sourceCombo.Items.AddRange(new object[]
        {
            "Mặt kính (Flatbed - từng tờ)",
            "Khay nạp tự động (ADF - nhiều tờ)",
            "Hộp thoại chuẩn Windows WIA",
        });
        sourceCombo.SelectedIndex = 0;

        var dpiLabel = new Label { Text = "Độ phân giải (DPI):", AutoSize = true, Margin = new Padding(0, 2, 0, 4) };
        var dpiCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 286, Margin = new Padding(0, 0, 0, 8) };
        dpiCombo.Items.AddRange(new object[] { "150 DPI (Nhanh)", "200 DPI (Cân bằng)", "300 DPI (Sắc nét - OCR)" });
        dpiCombo.SelectedIndex = 1;

        var colorLabel = new Label { Text = "Chế độ màu:", AutoSize = true, Margin = new Padding(0, 2, 0, 4) };
        var colorCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 286, Margin = new Padding(0, 0, 0, 8) };
        colorCombo.Items.AddRange(new object[] { "Màu (Giữ dấu đỏ)", "Thang xám (Grayscale)", "Trắng đen (Văn bản)" });
        colorCombo.SelectedIndex = 0;

        var autoCleanCheck = new CheckBox
        {
            Text = "Tự động làm sạch & căn thẳng trang sau khi quét",
            AutoSize = true,
            Checked = true,
            Margin = new Padding(0, 4, 0, 10),
        };

        var scanBtn = UiTheme.CreatePrimaryButton("Quét ngay", 286, 36, UiIcons.IconKind.Scan);
        scanBtn.Margin = new Padding(0, 0, 0, 8);

        var statusLabel = new Label
        {
            Text = "Sẵn sàng. Chọn máy scan và bấm Quét ngay.",
            Width = 286,
            Height = 42,
            ForeColor = UiTheme.TextMuted,
            Margin = new Padding(0, 4, 0, 8),
        };

        var pageListLabel = new Label { Text = "Danh sách trang đã quét (0):", AutoSize = true, Margin = new Padding(0, 4, 0, 4) };
        var pageListBox = new ListBox { Width = 286, Height = 130, Margin = new Padding(0, 0, 0, 6) };

        var pageOps = new FlowLayoutPanel { Width = 286, AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 6) };
        var rotLeftBtn = new Button { Text = "Xoay -90°", Width = 68, Height = 26 };
        var rotRightBtn = new Button { Text = "Xoay +90°", Width = 68, Height = 26 };
        var moveUpBtn = new Button { Text = "Lên", Width = 46, Height = 26 };
        var moveDownBtn = new Button { Text = "Xuống", Width = 50, Height = 26 };
        var delPageBtn = new Button { Text = "Xóa", Width = 44, Height = 26 };
        var cleanOneBtn = new Button { Text = "Làm sạch trang đang chọn", Width = 278, Height = 26, Margin = new Padding(3, 4, 0, 0) };
        pageOps.Controls.AddRange(new Control[] { rotLeftBtn, rotRightBtn, moveUpBtn, moveDownBtn, delPageBtn, cleanOneBtn });

        var searchableOcrCheck = new CheckBox
        {
            Text = "Nhúng lớp chữ tìm kiếm (Searchable OCR)",
            AutoSize = true,
            Checked = false,
            Margin = new Padding(0, 2, 0, 6),
        };

        var savePdfBtn = UiTheme.CreatePrimaryButton("Lưu thành PDF & Mở", 286, 34, UiIcons.IconKind.Save);
        savePdfBtn.Enabled = false;

        leftStack.Controls.AddRange(new Control[]
        {
            deviceLabel, deviceRow, sourceLabel, sourceCombo,
            dpiLabel, dpiCombo, colorLabel, colorCombo,
            autoCleanCheck, scanBtn, statusLabel,
            pageListLabel, pageListBox, pageOps, searchableOcrCheck, savePdfBtn,
        });

        // Cột phải: Xem trước trang scan
        var previewHost = new Panel
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = UiTheme.CanvasBg,
            Padding = new Padding(8),
        };
        var previewBox = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = UiTheme.CanvasBg,
        };
        previewHost.Controls.Add(previewBox);

        root.Controls.Add(leftPanel, 0, 0);
        root.Controls.Add(previewHost, 1, 0);
        dlg.Controls.Add(root);

        var deviceIds = new List<string>();

        void PopulateDevices()
        {
            deviceCombo.Items.Clear();
            deviceIds.Clear();
            try
            {
                var mgrType = Type.GetTypeFromProgID("WIA.DeviceManager");
                if (mgrType == null)
                {
                    deviceCombo.Items.Add("Không tìm thấy dịch vụ WIA trên Windows");
                    deviceCombo.SelectedIndex = 0;
                    return;
                }

                dynamic mgr = Activator.CreateInstance(mgrType)!;
                dynamic infos = mgr.DeviceInfos;
                int count = (int)infos.Count;
                for (int i = 1; i <= count; i++)
                {
                    dynamic info = infos[i];
                    int devType = (int)info.Type;
                    if (devType == 1) // ScannerDeviceType
                    {
                        string name = info.Properties["Name"].get_Value()?.ToString() ?? $"Máy scan #{i}";
                        string id = info.DeviceID?.ToString() ?? "";
                        deviceCombo.Items.Add(name);
                        deviceIds.Add(id);
                    }
                }

                if (deviceCombo.Items.Count == 0)
                {
                    deviceCombo.Items.Add("(Chưa kết nối máy scan nào)");
                    statusLabel.Text = "Chưa phát hiện máy scan. Hãy bật máy hoặc dùng hộp thoại Windows WIA.";
                }
                else
                {
                    statusLabel.Text = $"Đã tìm thấy {deviceCombo.Items.Count} máy scan.";
                }
                deviceCombo.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                deviceCombo.Items.Add("(Lỗi đọc danh sách WIA)");
                deviceCombo.SelectedIndex = 0;
                statusLabel.Text = $"Lỗi WIA: {ex.Message}";
            }
        }

        void RefreshPageList(int selectIdx = -1)
        {
            pageListBox.Items.Clear();
            for (int i = 0; i < scannedPages.Count; i++)
            {
                var bmp = scannedPages[i];
                pageListBox.Items.Add($"Trang {i + 1} ({bmp.Width}×{bmp.Height})");
            }
            pageListLabel.Text = $"Danh sách trang đã quét ({scannedPages.Count}):";
            savePdfBtn.Enabled = scannedPages.Count > 0;

            if (scannedPages.Count > 0)
            {
                int target = Math.Clamp(selectIdx >= 0 ? selectIdx : scannedPages.Count - 1, 0, scannedPages.Count - 1);
                pageListBox.SelectedIndex = target;
            }
            else
            {
                previewBox.Image = null;
            }
        }

        pageListBox.SelectedIndexChanged += (_, _) =>
        {
            int idx = pageListBox.SelectedIndex;
            previewBox.Image = (idx >= 0 && idx < scannedPages.Count) ? scannedPages[idx] : null;
        };

        refreshBtn.Click += (_, _) => PopulateDevices();

        rotLeftBtn.Click += (_, _) =>
        {
            int idx = pageListBox.SelectedIndex;
            if (idx < 0 || idx >= scannedPages.Count) return;
            scannedPages[idx].RotateFlip(RotateFlipType.Rotate270FlipNone);
            RefreshPageList(idx);
        };

        rotRightBtn.Click += (_, _) =>
        {
            int idx = pageListBox.SelectedIndex;
            if (idx < 0 || idx >= scannedPages.Count) return;
            scannedPages[idx].RotateFlip(RotateFlipType.Rotate90FlipNone);
            RefreshPageList(idx);
        };

        moveUpBtn.Click += (_, _) =>
        {
            int idx = pageListBox.SelectedIndex;
            if (idx <= 0 || idx >= scannedPages.Count) return;
            (scannedPages[idx - 1], scannedPages[idx]) = (scannedPages[idx], scannedPages[idx - 1]);
            RefreshPageList(idx - 1);
        };

        moveDownBtn.Click += (_, _) =>
        {
            int idx = pageListBox.SelectedIndex;
            if (idx < 0 || idx >= scannedPages.Count - 1) return;
            (scannedPages[idx + 1], scannedPages[idx]) = (scannedPages[idx], scannedPages[idx + 1]);
            RefreshPageList(idx + 1);
        };

        delPageBtn.Click += (_, _) =>
        {
            int idx = pageListBox.SelectedIndex;
            if (idx < 0 || idx >= scannedPages.Count) return;
            scannedPages[idx].Dispose();
            scannedPages.RemoveAt(idx);
            RefreshPageList(Math.Min(idx, scannedPages.Count - 1));
        };

        cleanOneBtn.Click += (_, _) =>
        {
            int idx = pageListBox.SelectedIndex;
            if (idx < 0 || idx >= scannedPages.Count) return;
            var cleanMode = colorCombo.SelectedIndex == 2 ? CleanScanMode.CrispBlackWhite : CleanScanMode.KeepColorStamps;
            var cleaned = CleanScanBitmap(scannedPages[idx], cleanMode, deskew: true, perspectiveCrop: false, strength: 50);
            scannedPages[idx].Dispose();
            scannedPages[idx] = cleaned;
            RefreshPageList(idx);
            statusLabel.Text = $"Đã làm sạch & căn thẳng trang {idx + 1}.";
        };

        scanBtn.Click += (_, _) =>
        {
            int dpi = dpiCombo.SelectedIndex switch { 0 => 150, 2 => 300, _ => 200 };
            int intent = colorCombo.SelectedIndex switch { 1 => 2, 2 => 4, _ => 1 };
            bool useAdf = sourceCombo.SelectedIndex == 1;
            bool useNativeDialog = sourceCombo.SelectedIndex == 2;
            bool clean = autoCleanCheck.Checked;

            scanBtn.Enabled = false;
            statusLabel.Text = "Đang kết nối máy scan...";
            Application.DoEvents();

            try
            {
                List<Bitmap> newPages;
                if (useNativeDialog || deviceIds.Count == 0)
                {
                    newPages = AcquireViaWiaDialog(intent);
                }
                else
                {
                    string devId = deviceIds[Math.Clamp(deviceCombo.SelectedIndex, 0, deviceIds.Count - 1)];
                    newPages = AcquireFromWiaDeviceDirect(devId, dpi, intent, useAdf);
                }

                if (newPages.Count == 0)
                {
                    statusLabel.Text = "Không có trang nào được quét (hoặc đã hủy).";
                    return;
                }

                if (clean)
                {
                    statusLabel.Text = $"Đang làm sạch & căn thẳng {newPages.Count} trang...";
                    Application.DoEvents();
                    var cleanMode = colorCombo.SelectedIndex == 2 ? CleanScanMode.CrispBlackWhite : CleanScanMode.KeepColorStamps;
                    for (int i = 0; i < newPages.Count; i++)
                    {
                        var cleaned = CleanScanBitmap(newPages[i], cleanMode, deskew: true, perspectiveCrop: false);
                        newPages[i].Dispose();
                        newPages[i] = cleaned;
                    }
                }

                scannedPages.AddRange(newPages);
                RefreshPageList(scannedPages.Count - 1);
                statusLabel.Text = $"Đã quét thêm {newPages.Count} trang. Tổng cộng: {scannedPages.Count} trang.";
            }
            catch (Exception ex)
            {
                AppLogger.Error("WiaScan", "Quét tài liệu thất bại", ex);
                statusLabel.Text = "Quét thất bại. Xem chi tiết thông báo.";
                MessageBox.Show(dlg, $"Không thể quét từ máy scan:\n{ex.Message}", "Lỗi máy Scan", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                scanBtn.Enabled = true;
            }
        };

        savePdfBtn.Click += (_, _) =>
        {
            if (scannedPages.Count == 0) return;
            using var saveDlg = new SaveFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Title = "Lưu tài liệu vừa quét thành PDF",
                FileName = $"Scan_{DateTime.Now:yyyy-MM-dd_HHmm}.pdf",
            };
            if (saveDlg.ShowDialog(dlg) != DialogResult.OK) return;

            try
            {
                if (searchableOcrCheck.Checked)
                {
                    var tessdataPath = Path.Combine(AppContext.BaseDirectory, "tessdata");
                    var langCode = GetSelectedOcrLangCode(tessdataPath);
                    if (string.IsNullOrEmpty(langCode))
                    {
                        MessageBox.Show(dlg, "Thiếu dữ liệu ngôn ngữ tessdata để nhúng OCR. Sẽ lưu PDF ảnh thường.", "OCR", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        SaveBitmapsAsPdf(scannedPages, saveDlg.FileName, jpegQuality: 85);
                    }
                    else
                    {
                        statusLabel.Text = "Đang lưu PDF và nhúng lớp chữ OCR tìm kiếm được...";
                        dlg.Cursor = Cursors.WaitCursor;
                        Application.DoEvents();
                        SaveBitmapsAsSearchablePdf(scannedPages, saveDlg.FileName, tessdataPath, langCode, jpegQuality: 85);
                    }
                }
                else
                {
                    SaveBitmapsAsPdf(scannedPages, saveDlg.FileName, jpegQuality: 85);
                }
                AppLogger.Info("WiaScan", $"Đã lưu {scannedPages.Count} trang scan -> '{saveDlg.FileName}'");
                dlg.Tag = saveDlg.FileName;
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(dlg, $"Lỗi khi lưu PDF:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                dlg.Cursor = Cursors.Default;
            }
        };

        dlg.FormClosed += (_, _) =>
        {
            previewBox.Image = null;
            foreach (var bmp in scannedPages) bmp.Dispose();
            scannedPages.Clear();
        };

        UiTheme.StyleDialog(dlg);
        PopulateDevices();

        if (dlg.ShowDialog(this) == DialogResult.OK && dlg.Tag is string savedPath && File.Exists(savedPath))
        {
            LoadDocument(savedPath);
        }
    }

    private static List<Bitmap> AcquireViaWiaDialog(int intent)
    {
        var result = new List<Bitmap>();
        var dlgType = Type.GetTypeFromProgID("WIA.CommonDialog")
            ?? throw new InvalidOperationException("Windows Image Acquisition (WIA) chưa sẵn sàng trên máy này.");

        dynamic wiaDlg = Activator.CreateInstance(dlgType)!;
        dynamic? imageFile = wiaDlg.ShowAcquireImage(
            1, // ScannerDeviceType
            intent,
            0, // MaximizeQuality
            WiaFormatPng,
            false,
            true,
            false);

        if (imageFile != null)
        {
            result.Add(WiaImageFileToBitmap(imageFile));
        }
        return result;
    }

    private static List<Bitmap> AcquireFromWiaDeviceDirect(string deviceId, int dpi, int intent, bool useAdf)
    {
        var result = new List<Bitmap>();
        var mgrType = Type.GetTypeFromProgID("WIA.DeviceManager")
            ?? throw new InvalidOperationException("Windows Image Acquisition (WIA) chưa sẵn sàng.");

        dynamic mgr = Activator.CreateInstance(mgrType)!;
        dynamic? targetInfo = null;
        int count = (int)mgr.DeviceInfos.Count;
        for (int i = 1; i <= count; i++)
        {
            dynamic info = mgr.DeviceInfos[i];
            if (string.Equals(info.DeviceID?.ToString(), deviceId, StringComparison.OrdinalIgnoreCase))
            {
                targetInfo = info;
                break;
            }
        }
        if (targetInfo == null)
            throw new InvalidOperationException("Không tìm thấy máy scan đã chọn. Hãy bấm Làm mới.");

        dynamic device = targetInfo.Connect();
        TrySetWiaProperty(device.Properties, 3088, useAdf ? 1 : 2); // Document Handling Select: 1=Feeder, 2=Flatbed

        dynamic item = device.Items[1];
        TrySetWiaProperty(item.Properties, 6146, intent); // Current Intent
        TrySetWiaProperty(item.Properties, 6147, dpi);    // Horizontal Resolution
        TrySetWiaProperty(item.Properties, 6148, dpi);    // Vertical Resolution

        int maxPages = useAdf ? 100 : 1;
        for (int p = 0; p < maxPages; p++)
        {
            try
            {
                dynamic imgFile;
                try
                {
                    imgFile = item.Transfer(WiaFormatPng);
                }
                catch
                {
                    imgFile = item.Transfer(WiaFormatBmp);
                }

                if (imgFile == null) break;
                result.Add(WiaImageFileToBitmap(imgFile));
                if (!useAdf) break;
            }
            catch (COMException comEx) when (comEx.ErrorCode == WiaErrorPaperEmpty)
            {
                break;
            }
        }

        return result;
    }

    private static void TrySetWiaProperty(dynamic properties, int propId, object value)
    {
        try
        {
            int count = (int)properties.Count;
            for (int i = 1; i <= count; i++)
            {
                dynamic prop = properties[i];
                if ((int)prop.PropertyID == propId)
                {
                    prop.set_Value(value);
                    return;
                }
            }
        }
        catch
        {
            // Driver có thể không hỗ trợ thuộc tính này; bỏ qua nhẹ nhàng.
        }
    }

    private static Bitmap WiaImageFileToBitmap(dynamic imageFile)
    {
        byte[] bytes = (byte[])imageFile.FileData.get_BinaryData();
        using var ms = new MemoryStream(bytes);
        using var temp = new Bitmap(ms);
        return new Bitmap(temp);
    }

    // ---------------------------------------------------------------
    // Nhóm 4.2: Làm sạch & Căn thẳng trang scan (Deskew & Clean Scan)
    // ---------------------------------------------------------------
    private void CleanAndDeskewScanPages()
    {
        if (_document == null || _filePath == null || _pageCount == 0)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi làm sạch trang scan.", "Làm sạch trang scan", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = "Làm sạch & Căn thẳng trang scan (Deskew & Clean Scan)",
            Width = 980,
            Height = 650,
            MinimumSize = new Size(820, 540),
            StartPosition = FormStartPosition.CenterParent,
        };

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(12),
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var leftStack = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
        };

        var modeLabel = new Label { Text = "Chế độ làm sạch:", AutoSize = true, Margin = new Padding(0, 0, 0, 4) };
        var modeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 280, Margin = new Padding(0, 0, 0, 10) };
        modeCombo.Items.AddRange(new object[]
        {
            "Tẩy nền trắng + Giữ màu dấu đỏ",
            "Trắng đen sắc nét (Tiết kiệm mực)",
            "Chỉ căn thẳng trang (Deskew)",
        });
        modeCombo.SelectedIndex = 0;

        var deskewCheck = new CheckBox { Text = "Tự phát hiện góc nghiêng & xoay thẳng", AutoSize = true, Checked = true, Margin = new Padding(0, 0, 0, 6) };
        var perspectiveCheck = new CheckBox { Text = "Tự cắt viền & sửa méo phối cảnh (chụp ĐT)", AutoSize = true, Checked = false, Margin = new Padding(0, 0, 0, 6) };
        var splitBookCheck = new CheckBox { Text = "Tách đôi trang sách (chia 2 trang trái/phải)", AutoSize = true, Checked = false, Margin = new Padding(0, 0, 0, 8) };

        var strengthLbl = new Label { Text = "Độ tẩy nền & tương phản: 50%", AutoSize = true, Margin = new Padding(0, 2, 0, 2) };
        var strengthSlider = new TrackBar
        {
            Minimum = 10,
            Maximum = 95,
            Value = 50,
            TickFrequency = 15,
            Width = 280,
            Height = 36,
            Margin = new Padding(0, 0, 0, 8),
        };
        strengthSlider.ValueChanged += (_, _) => strengthLbl.Text = $"Độ tẩy nền & tương phản: {strengthSlider.Value}%";

        var scopeLabel = new Label { Text = "Phạm vi trang:", AutoSize = true, Margin = new Padding(0, 2, 0, 4) };
        var scopeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 280, Margin = new Padding(0, 0, 0, 8) };
        scopeCombo.Items.AddRange(new object[]
        {
            $"Tất cả {_pageCount} trang",
            $"Chỉ trang hiện tại (Trang {_selectedPage + 1})",
        });
        scopeCombo.SelectedIndex = 0;

        var dpiLabel = new Label { Text = "Độ phân giải xử lý:", AutoSize = true, Margin = new Padding(0, 2, 0, 4) };
        var dpiCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 280, Margin = new Padding(0, 0, 0, 12) };
        dpiCombo.Items.AddRange(new object[] { "150 DPI (Nhanh, nhẹ)", "200 DPI (Khuyên dùng)", "300 DPI (Rất nét)" });
        dpiCombo.SelectedIndex = 1;

        var previewBtn = UiTheme.CreateSecondaryButton("Cập nhật xem trước", 280, 32, UiIcons.IconKind.Sparkles);
        previewBtn.Margin = new Padding(0, 0, 0, 8);

        var applyBtn = UiTheme.CreatePrimaryButton("Làm sạch & Lưu PDF...", 280, 36, UiIcons.IconKind.CleanScan);
        applyBtn.Margin = new Padding(0, 0, 0, 8);

        var noteLabel = new Label
        {
            Text = "Mẹo: Chế độ 'Giữ màu dấu đỏ' giúp xóa nền xám/vàng và bóng gáy sách nhưng vẫn giữ nguyên màu đỏ của con dấu và chữ ký.",
            Width = 280,
            Height = 64,
            ForeColor = UiTheme.TextMuted,
        };

        leftStack.Controls.AddRange(new Control[]
        {
            modeLabel, modeCombo, deskewCheck, perspectiveCheck, splitBookCheck,
            strengthLbl, strengthSlider,
            scopeLabel, scopeCombo, dpiLabel, dpiCombo,
            previewBtn, applyBtn, noteLabel,
        });

        // Cột phải: So sánh Trước / Sau
        var compareGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
        };
        compareGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        compareGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        compareGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        compareGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var beforeTitle = new Label { Text = $"Trang gốc (Trang {_selectedPage + 1})", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
        var afterTitle = new Label { Text = "Sau khi làm sạch & căn thẳng", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 9f, FontStyle.Bold), ForeColor = AccentColor };

        var beforeBox = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = UiTheme.CanvasBg, BorderStyle = BorderStyle.FixedSingle };
        var afterBox = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = UiTheme.CanvasBg, BorderStyle = BorderStyle.FixedSingle };

        compareGrid.Controls.Add(beforeTitle, 0, 0);
        compareGrid.Controls.Add(afterTitle, 1, 0);
        compareGrid.Controls.Add(beforeBox, 0, 1);
        compareGrid.Controls.Add(afterBox, 1, 1);

        root.Controls.Add(leftStack, 0, 0);
        root.Controls.Add(compareGrid, 1, 0);
        dlg.Controls.Add(root);

        void RenderPreview()
        {
            var sizePts = _document.PageSizes[_selectedPage];
            int wPx = Math.Clamp((int)Math.Round(sizePts.Width / 72.0 * 140.0), 200, 1400);
            int hPx = Math.Clamp((int)Math.Round(sizePts.Height / 72.0 * 140.0), 200, 1800);
            var rawBmp = (Bitmap)_document.Render(_selectedPage, wPx, hPx, 140, 140, PdfRotation.Rotate0, PdfRenderFlags.Annotations);

            var oldBefore = beforeBox.Image;
            beforeBox.Image = rawBmp;
            oldBefore?.Dispose();

            var mode = (CleanScanMode)modeCombo.SelectedIndex;
            using var previewTarget = splitBookCheck.Checked
                ? rawBmp.Clone(new Rectangle(0, 0, Math.Max(1, rawBmp.Width / 2), rawBmp.Height), rawBmp.PixelFormat)
                : new Bitmap(rawBmp);
            var cleaned = CleanScanBitmap(previewTarget, mode, deskewCheck.Checked, perspectiveCheck.Checked, strengthSlider.Value);
            var oldAfter = afterBox.Image;
            afterBox.Image = cleaned;
            oldAfter?.Dispose();
        }

        previewBtn.Click += (_, _) => RenderPreview();
        modeCombo.SelectedIndexChanged += (_, _) => RenderPreview();
        deskewCheck.CheckedChanged += (_, _) => RenderPreview();
        perspectiveCheck.CheckedChanged += (_, _) => RenderPreview();
        splitBookCheck.CheckedChanged += (_, _) => RenderPreview();
        strengthSlider.MouseUp += (_, _) => RenderPreview();

        applyBtn.Click += (_, _) =>
        {
            using var saveDlg = new SaveFileDialog
            {
                Filter = "Tệp PDF (*.pdf)|*.pdf",
                Title = "Lưu tệp PDF đã làm sạch",
                FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_sach_dep.pdf",
            };
            if (saveDlg.ShowDialog(dlg) != DialogResult.OK) return;

            var mode = (CleanScanMode)modeCombo.SelectedIndex;
            bool doDeskew = deskewCheck.Checked;
            bool doPerspective = perspectiveCheck.Checked;
            bool doSplitBook = splitBookCheck.Checked;
            int strength = strengthSlider.Value;
            bool onlyCurrent = scopeCombo.SelectedIndex == 1;
            float dpi = dpiCombo.SelectedIndex switch { 0 => 150f, 2 => 300f, _ => 200f };

            dlg.Cursor = Cursors.WaitCursor;
            applyBtn.Enabled = false;
            try
            {
                int startIdx = onlyCurrent ? _selectedPage : 0;
                int endIdx = onlyCurrent ? _selectedPage : _pageCount - 1;

                using var outDoc = new SharpPdfDocument();
                for (int i = startIdx; i <= endIdx; i++)
                {
                    var sizePts = _document.PageSizes[i];
                    int wPx = Math.Clamp((int)Math.Round(sizePts.Width / 72f * dpi), 200, 3500);
                    int hPx = Math.Clamp((int)Math.Round(sizePts.Height / 72f * dpi), 200, 4500);

                    using var raw = (Bitmap)_document.Render(i, wPx, hPx, dpi, dpi, PdfRotation.Rotate0, PdfRenderFlags.Annotations);
                    if (doSplitBook)
                    {
                        int halfW = Math.Max(1, raw.Width / 2);
                        using var leftHalf = raw.Clone(new Rectangle(0, 0, halfW, raw.Height), raw.PixelFormat);
                        using var rightHalf = raw.Clone(new Rectangle(halfW, 0, raw.Width - halfW, raw.Height), raw.PixelFormat);
                        using var cleanedL = CleanScanBitmap(leftHalf, mode, doDeskew, doPerspective, strength);
                        using var cleanedR = CleanScanBitmap(rightHalf, mode, doDeskew, doPerspective, strength);
                        AppendBitmapAsPdfPage(outDoc, cleanedL, sizePts.Width / 2.0, sizePts.Height, jpegQuality: 85);
                        AppendBitmapAsPdfPage(outDoc, cleanedR, sizePts.Width / 2.0, sizePts.Height, jpegQuality: 85);
                    }
                    else
                    {
                        using var cleaned = CleanScanBitmap(raw, mode, doDeskew, doPerspective, strength);
                        AppendBitmapAsPdfPage(outDoc, cleaned, sizePts.Width, sizePts.Height, jpegQuality: 85);
                    }
                }

                outDoc.Save(saveDlg.FileName);
                AppLogger.Info("CleanScan", $"Đã làm sạch {endIdx - startIdx + 1} trang -> '{saveDlg.FileName}'");
                dlg.Tag = saveDlg.FileName;
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (Exception ex)
            {
                AppLogger.Error("CleanScan", "Làm sạch trang thất bại", ex);
                MessageBox.Show(dlg, $"Làm sạch trang thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                applyBtn.Enabled = true;
                dlg.Cursor = Cursors.Default;
            }
        };

        dlg.FormClosed += (_, _) =>
        {
            beforeBox.Image?.Dispose();
            afterBox.Image?.Dispose();
        };

        UiTheme.StyleDialog(dlg);
        dlg.Shown += (_, _) => RenderPreview();

        if (dlg.ShowDialog(this) == DialogResult.OK && dlg.Tag is string outPath && File.Exists(outPath))
        {
            LoadDocument(outPath);
        }
    }

    private static Bitmap CleanScanBitmap(Bitmap input, CleanScanMode mode, bool deskew, bool perspectiveCrop, int strength = 50)
    {
        using var ms = new MemoryStream();
        input.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        using var src = Cv.Cv2.ImDecode(ms.ToArray(), Cv.ImreadModes.Color);
        if (src.Empty()) return new Bitmap(input);

        using var working = src.Clone();

        if (perspectiveCrop)
        {
            var quad = FindPageQuad(working);
            if (quad != null)
            {
                using var warped = WarpToQuad(working, quad);
                warped.CopyTo(working);
            }
        }

        if (deskew)
        {
            using var grayForAngle = new CvMat();
            Cv.Cv2.CvtColor(working, grayForAngle, Cv.ColorConversionCodes.BGR2GRAY);
            double angle = DetectSkewAngle(grayForAngle);
            if (Math.Abs(angle) > 0.15)
            {
                var center = new Cv.Point2f(working.Width / 2f, working.Height / 2f);
                using var rotMat = Cv.Cv2.GetRotationMatrix2D(center, angle, 1.0);
                using var rotated = new CvMat();
                Cv.Cv2.WarpAffine(working, rotated, rotMat, working.Size(), Cv.InterpolationFlags.Cubic, Cv.BorderTypes.Constant, Cv.Scalar.White);
                rotated.CopyTo(working);
            }
        }

        CvMat finalMat;
        if (mode == CleanScanMode.DeskewOnly)
        {
            finalMat = working.Clone();
        }
        else if (mode == CleanScanMode.KeepColorStamps)
        {
            // Tẩy nền xám/vàng và bóng gáy sách theo từng kênh BGR nhưng giữ nguyên màu dấu đỏ/chữ ký
            finalMat = NormalizeColorBackground(working, strength);
        }
        else
        {
            using var gray = new CvMat();
            Cv.Cv2.CvtColor(working, gray, Cv.ColorConversionCodes.BGR2GRAY);
            using var noShadow = RemoveShadow(gray);
            using var bin = new CvMat();
            int cVal = Math.Clamp(6 + strength / 5, 6, 26);
            Cv.Cv2.AdaptiveThreshold(noShadow, bin, 255, Cv.AdaptiveThresholdTypes.GaussianC, Cv.ThresholdTypes.Binary, 31, cVal);
            finalMat = new CvMat();
            Cv.Cv2.CvtColor(bin, finalMat, Cv.ColorConversionCodes.GRAY2BGR);
        }

        using (finalMat)
        {
            var bytes = finalMat.ToBytes(".png");
            using var outMs = new MemoryStream(bytes);
            using var tmp = new Bitmap(outMs);
            return new Bitmap(tmp);
        }
    }

    private static CvMat NormalizeColorBackground(CvMat bgr, int strength = 50)
    {
        // Ước lượng nền sáng cục bộ ở độ phân giải nhỏ để xóa bóng gáy sách & nền ố vàng
        double scale = Math.Min(1.0, 480.0 / Math.Max(bgr.Width, bgr.Height));
        using var small = new CvMat();
        Cv.Cv2.Resize(bgr, small, new Cv.Size(), scale, scale, Cv.InterpolationFlags.Area);

        using var kernel = Cv.Cv2.GetStructuringElement(Cv.MorphShapes.Ellipse, new Cv.Size(15, 15));
        using var dilated = new CvMat();
        Cv.Cv2.Dilate(small, dilated, kernel);
        using var bgSmall = new CvMat();
        Cv.Cv2.MedianBlur(dilated, bgSmall, 21);

        using var bg = new CvMat();
        Cv.Cv2.Resize(bgSmall, bg, bgr.Size(), 0, 0, Cv.InterpolationFlags.Linear);

        using var fSrc = new CvMat();
        using var fBg = new CvMat();
        bgr.ConvertTo(fSrc, Cv.MatType.CV_32FC3);
        bg.ConvertTo(fBg, Cv.MatType.CV_32FC3);
        Cv.Cv2.Max(fBg, new Cv.Scalar(1, 1, 1), fBg);

        using var norm = new CvMat();
        Cv.Cv2.Divide(fSrc, fBg, norm, 255.0);
        // Tăng tương phản chữ trên nền trắng theo thanh trượt strength (10..95)
        double alpha = 1.0 + (strength - 50) * 0.004 + 0.08;
        double beta = -6.0 - (strength - 50) * 0.28;
        Cv.Cv2.ConvertScaleAbs(norm, norm, alpha, beta);
        return norm.Clone();
    }

    private static void SaveBitmapsAsSearchablePdf(
        IReadOnlyList<Bitmap> bitmaps,
        string outPath,
        string tessdataPath,
        string langCode,
        long jpegQuality = 85)
    {
        using var doc = new SharpPdfDocument();
        var invisibleBrush = new XSolidBrush(XColor.FromArgb(0, 0, 0, 0));
        using var engine = new TesseractEngine(tessdataPath, langCode, EngineMode.Default);

        foreach (var bmp in bitmaps)
        {
            double widthPt = bmp.Width * 72.0 / 200.0;
            double heightPt = bmp.Height * 72.0 / 200.0;
            AppendBitmapAsPdfPage(doc, bmp, widthPt, heightPt, jpegQuality);

            var pdfPage = doc.Pages[^1];
            var tempPng = Path.Combine(Path.GetTempPath(), $"pdflitetool_wiasrch_{Guid.NewGuid():N}.png");
            try
            {
                bmp.Save(tempPng, System.Drawing.Imaging.ImageFormat.Png);
                using var pix = Pix.LoadFromFile(tempPng);
                using var ocrPage = engine.Process(pix);
                using var iter = ocrPage.GetIterator();
                using var gfx = XGraphics.FromPdfPage(pdfPage, XGraphicsPdfPageOptions.Append);
                const double pxToPt = 72.0 / 200.0;
                iter.Begin();
                do
                {
                    if (iter.TryGetBoundingBox(PageIteratorLevel.Word, out var rect))
                    {
                        var text = iter.GetText(PageIteratorLevel.Word)?.Trim();
                        if (string.IsNullOrEmpty(text)) continue;
                        double wPt = (rect.X2 - rect.X1) * pxToPt;
                        double hPt = (rect.Y2 - rect.Y1) * pxToPt;
                        if (wPt <= 0 || hPt <= 0) continue;
                        var xRect = new XRect(rect.X1 * pxToPt, rect.Y1 * pxToPt, wPt, hPt);
                        var font = new XFont("Segoe UI", Math.Clamp(hPt * 0.85, 4, 72));
                        gfx.DrawString(text, font, invisibleBrush, xRect, XStringFormats.TopLeft);
                    }
                } while (iter.Next(PageIteratorLevel.Word));
            }
            finally
            {
                if (File.Exists(tempPng)) { try { File.Delete(tempPng); } catch { } }
            }
        }
        doc.Save(outPath);
    }

    private static void SaveBitmapsAsPdf(IReadOnlyList<Bitmap> bitmaps, string outPath, long jpegQuality = 85)
    {
        using var doc = new SharpPdfDocument();
        foreach (var bmp in bitmaps)
        {
            double widthPt = bmp.Width * 72.0 / 200.0;
            double heightPt = bmp.Height * 72.0 / 200.0;
            AppendBitmapAsPdfPage(doc, bmp, widthPt, heightPt, jpegQuality);
        }
        doc.Save(outPath);
    }

    private static void AppendBitmapAsPdfPage(SharpPdfDocument doc, Bitmap bmp, double widthPt, double heightPt, long jpegQuality = 85)
    {
        var page = doc.AddPage();
        page.Width = XUnit.FromPoint(widthPt);
        page.Height = XUnit.FromPoint(heightPt);

        using var ms = new MemoryStream();
        var jpegCodec = ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.FormatID == System.Drawing.Imaging.ImageFormat.Jpeg.Guid);
        if (jpegCodec != null)
        {
            using var encParams = new EncoderParameters(1);
            encParams.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, jpegQuality);
            bmp.Save(ms, jpegCodec, encParams);
        }
        else
        {
            bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
        }
        ms.Position = 0;

        using var xImg = XImage.FromStream(ms);
        using var gfx = XGraphics.FromPdfPage(page);
        gfx.DrawImage(xImg, 0, 0, widthPt, heightPt);
    }
}

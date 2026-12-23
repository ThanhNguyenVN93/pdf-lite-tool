using System.Formats.Asn1;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using SharpPdfDocument = PdfSharp.Pdf.PdfDocument;
using SharpPdfReader = PdfSharp.Pdf.IO.PdfReader;
using SharpPdfOpenMode = PdfSharp.Pdf.IO.PdfDocumentOpenMode;

namespace PdfLiteTool;

public partial class MainForm
{
    private const int SignatureContentsPlaceholderBytes = 8192;

    // ---------------------------------------------------------------
    // 1. Ký số điện tử (.pfx / .p12) & Xác thực chữ ký số PDF
    // ---------------------------------------------------------------
    private void OpenDigitalSignatureDialog()
    {
        if (_document == null || _filePath == null)
        {
            MessageBox.Show(this, "Hãy mở một tệp PDF trước khi ký số hoặc kiểm tra chữ ký.", "Ký số PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new Form
        {
            Text = $"Chữ ký số điện tử (.pfx / .p12) — {Path.GetFileName(_filePath)}",
            Width = 680,
            Height = 520,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
        };

        var tabs = new TabControl { Dock = DockStyle.Fill };

        // --- Tab 1: Ký số ---
        var signTab = new TabPage("Ký số tệp PDF");
        var signFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(16),
            AutoScroll = true,
        };

        signFlow.Controls.Add(new Label { Text = "Tệp chứng thư số (.pfx / .p12):", AutoSize = true });
        var pfxRow = new FlowLayoutPanel { Width = 610, Height = 32, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 2, 0, 8) };
        var pfxPathBox = new TextBox { Width = 365, PlaceholderText = "Chọn tệp .pfx hoặc .p12..." };
        var pfxBrowseBtn = new Button { Text = "Chọn tệp...", Width = 95, Height = 26 };
        var pfxGenBtn = new Button { Text = "Tạo .pfx thử", Width = 115, Height = 26 };
        pfxRow.Controls.AddRange(new Control[] { pfxPathBox, pfxBrowseBtn, pfxGenBtn });

        signFlow.Controls.Add(new Label { Text = "Mật khẩu chứng thư số:", AutoSize = true });
        var pfxPassBox = new TextBox { Width = 300, UseSystemPasswordChar = true, Margin = new Padding(0, 2, 0, 8) };

        signFlow.Controls.Add(new Label { Text = "Lý do ký & Địa điểm:", AutoSize = true });
        var reasonBox = new TextBox { Width = 605, Text = "Tôi đồng ý và xác nhận nội dung tài liệu này.", Margin = new Padding(0, 2, 0, 6) };
        var locationBox = new TextBox { Width = 605, Text = "Việt Nam", Margin = new Padding(0, 2, 0, 8) };

        var posRow = new FlowLayoutPanel { Width = 610, Height = 32, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 2, 0, 12) };
        var pageNum = new NumericUpDown { Minimum = 1, Maximum = Math.Max(1, _pageCount), Value = Math.Clamp(_selectedPage, 1, Math.Max(1, _pageCount)), Width = 65 };
        var cornerCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
        cornerCombo.Items.AddRange(new object[] { "Góc dưới bên phải", "Góc dưới bên trái", "Góc trên bên phải", "Ẩn khung (chỉ ký ngầm)" });
        cornerCombo.SelectedIndex = 0;
        posRow.Controls.AddRange(new Control[]
        {
            new Label { Text = "Trang đặt khung:", AutoSize = true, Margin = new Padding(0, 6, 4, 0) },
            pageNum,
            new Label { Text = "Vị trí:", AutoSize = true, Margin = new Padding(12, 6, 4, 0) },
            cornerCombo
        });

        var signBtn = new Button { Text = "✍ Ký số & Lưu PDF...", Width = 185, Height = 34 };

        signFlow.Controls.AddRange(new Control[] { pfxRow, pfxPassBox, reasonBox, locationBox, posRow, signBtn });
        signTab.Controls.Add(signFlow);

        // --- Tab 2: Kiểm tra chữ ký ---
        var verifyTab = new TabPage("Kiểm tra chữ ký số");
        var verifyPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12) };
        var sigList = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true };
        sigList.Columns.Add("Người ký (Subject)", 150);
        sigList.Columns.Add("Trạng thái toàn vẹn", 230);
        sigList.Columns.Add("Đơn vị cấp (CA)", 140);
        sigList.Columns.Add("Hiệu lực chứng thư", 130);
        sigList.Columns.Add("Lý do / Địa điểm", 140);
        sigList.Columns.Add("Ngày ký", 110);

        var verifyTop = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, FlowDirection = FlowDirection.LeftToRight };
        var refreshSigBtn = new Button { Text = "🔄 Quét lại chữ ký trong PDF", Width = 195, Height = 28 };
        verifyTop.Controls.Add(refreshSigBtn);

        verifyPanel.Controls.Add(sigList);
        verifyPanel.Controls.Add(verifyTop);
        verifyTab.Controls.Add(verifyPanel);

        tabs.TabPages.Add(signTab);
        tabs.TabPages.Add(verifyTab);

        void LoadSignatures()
        {
            sigList.Items.Clear();
            var infos = InspectPdfDigitalSignatures(_filePath);
            if (infos.Count == 0)
            {
                var empty = new ListViewItem("(Không tìm thấy chữ ký số nào trong tệp PDF này)");
                sigList.Items.Add(empty);
                return;
            }
            foreach (var s in infos)
            {
                var lv = new ListViewItem(s.SignerName);
                lv.SubItems.Add(s.Status);
                lv.SubItems.Add(s.Issuer);
                lv.SubItems.Add(s.ValidityRange);
                lv.SubItems.Add($"{s.Reason} ({s.Location})");
                lv.SubItems.Add(s.SignedAt);
                sigList.Items.Add(lv);
            }
        }

        pfxBrowseBtn.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog
            {
                Filter = "Chứng thư số (*.pfx;*.p12)|*.pfx;*.p12",
                Title = "Chọn tệp chứng thư số (.pfx / .p12)",
            };
            if (ofd.ShowDialog(dlg) == DialogResult.OK) pfxPathBox.Text = ofd.FileName;
        };

        pfxGenBtn.Click += (_, _) =>
        {
            string? cn = PromptInput("Tạo chứng thư thử nghiệm (.pfx)", "Nhập tên người ký (Subject CN):", Environment.UserName);
            if (string.IsNullOrWhiteSpace(cn)) return;
            using var sfd = new SaveFileDialog
            {
                Filter = "Chứng thư số (*.pfx)|*.pfx",
                Title = "Lưu chứng thư số thử nghiệm",
                FileName = "TestCert.pfx",
            };
            if (sfd.ShowDialog(dlg) != DialogResult.OK) return;

            string pass = string.IsNullOrEmpty(pfxPassBox.Text) ? "123456" : pfxPassBox.Text;
            try
            {
                CreateSelfSignedPfx(cn.Trim(), pass, sfd.FileName);
                pfxPathBox.Text = sfd.FileName;
                pfxPassBox.Text = pass;
                MessageBox.Show(dlg, $"Đã tạo chứng thư tự ký tại:\n{sfd.FileName}\nMật khẩu: {pass}", "Tạo chứng thư thử nghiệm", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                AppLogger.Error("DigitalSignature", "Tạo chứng thư thử nghiệm thất bại", ex);
                MessageBox.Show(dlg, $"Tạo chứng thư thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        signBtn.Click += (_, _) =>
        {
            if (!File.Exists(pfxPathBox.Text))
            {
                MessageBox.Show(dlg, "Vui lòng chọn tệp chứng thư số (.pfx / .p12).", "Ký số PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            X509Certificate2 cert;
            try
            {
                cert = new X509Certificate2(pfxPathBox.Text, pfxPassBox.Text, X509KeyStorageFlags.Exportable);
                if (!cert.HasPrivateKey || cert.GetRSAPrivateKey() == null)
                    throw new InvalidOperationException("Chứng thư không chứa khóa riêng RSA.");
            }
            catch (Exception ex)
            {
                MessageBox.Show(dlg, $"Không mở được chứng thư số:\n{ex.Message}", "Lỗi chứng thư", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            using (cert)
            {
                using var sfd = new SaveFileDialog
                {
                    Filter = "Tệp PDF (*.pdf)|*.pdf",
                    Title = "Lưu tệp PDF đã ký số",
                    FileName = $"{Path.GetFileNameWithoutExtension(_filePath)}_signed.pdf",
                };
                if (sfd.ShowDialog(dlg) != DialogResult.OK) return;

                try
                {
                    SignPdfWithCertificate(
                        _filePath,
                        sfd.FileName,
                        cert,
                        reasonBox.Text.Trim(),
                        locationBox.Text.Trim(),
                        (int)pageNum.Value,
                        cornerCombo.SelectedIndex);

                    AppLogger.Info("DigitalSignature", $"Đã ký số '{_filePath}' -> '{sfd.FileName}' bằng '{cert.Subject}'");
                    AuditTrail.RecordEvent("Ký số điện tử", sfd.FileName, $"Ký bởi: {cert.Subject}, nguồn: {_filePath}");
                    MessageBox.Show(dlg, $"Đã ký số thành công:\n{Path.GetFileName(sfd.FileName)}", "Ký số PDF", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    LoadDocument(sfd.FileName);
                    LoadSignatures();
                    tabs.SelectedTab = verifyTab;
                }
                catch (Exception ex)
                {
                    AppLogger.Error("DigitalSignature", "Ký số PDF thất bại", ex);
                    MessageBox.Show(dlg, $"Ký số thất bại:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        };

        refreshSigBtn.Click += (_, _) => LoadSignatures();

        dlg.Controls.Add(tabs);
        UiTheme.StyleDialog(dlg);
        LoadSignatures();
        dlg.ShowDialog(this);
    }

    internal static void CreateSelfSignedPfx(string commonName, string password, string outputPfxPath)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest($"CN={commonName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation, false));
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(2));
        File.WriteAllBytes(outputPfxPath, cert.Export(X509ContentType.Pfx, password));
    }

    internal static void SignPdfWithCertificate(
        string inputPdfPath,
        string outputPdfPath,
        X509Certificate2 cert,
        string reason,
        string location,
        int pageNumber,
        int cornerMode)
    {
        using var doc = SharpPdfReader.Open(inputPdfPath, SharpPdfOpenMode.Modify);
        int targetIdx = Math.Clamp(pageNumber - 1, 0, doc.PageCount - 1);
        var page = doc.Pages[targetIdx];

        string signerCn = cert.GetNameInfo(X509NameType.SimpleName, false);
        if (string.IsNullOrWhiteSpace(signerCn)) signerCn = cert.Subject;
        DateTime now = DateTime.Now;

        double boxW = 210;
        double boxH = 58;
        double margin = 24;
        double x = cornerMode switch
        {
            1 => margin,
            _ => page.Width.Point - boxW - margin,
        };
        double y = cornerMode switch
        {
            2 => margin,
            _ => page.Height.Point - boxH - margin,
        };

        if (cornerMode != 3)
        {
            using var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            var bgBrush = new XSolidBrush(XColor.FromArgb(242, 239, 246, 255));
            var borderPen = new XPen(XColor.FromArgb(255, 37, 99, 235), 1.2);
            var titleBrush = new XSolidBrush(XColor.FromArgb(255, 30, 64, 175));
            var textBrush = new XSolidBrush(XColor.FromArgb(255, 30, 41, 59));
            var titleFont = new XFont("Segoe UI", 8.5, XFontStyleEx.Bold);
            var bodyFont = new XFont("Segoe UI", 7.5, XFontStyleEx.Regular);

            gfx.DrawRectangle(borderPen, bgBrush, x, y, boxW, boxH);
            gfx.DrawString("✓ ĐÃ KÝ SỐ ĐIỆN TỬ", titleFont, titleBrush, new XPoint(x + 8, y + 14));
            gfx.DrawString($"Ký bởi: {signerCn}", bodyFont, textBrush, new XPoint(x + 8, y + 28));
            gfx.DrawString($"Ngày: {now:dd/MM/yyyy HH:mm:ss}", bodyFont, textBrush, new XPoint(x + 8, y + 40));
            if (!string.IsNullOrWhiteSpace(reason))
            {
                string shortReason = reason.Length > 34 ? reason[..34] + "..." : reason;
                gfx.DrawString(shortReason, bodyFont, textBrush, new XPoint(x + 8, y + 51));
            }
        }

        // Tạo từ điển Chữ ký số (/Sig) với placeholder ByteRange & Contents
        var sigDict = new PdfDictionary(doc);
        doc.Internals.AddObject(sigDict);
        sigDict.Elements["/Type"] = new PdfName("/Sig");
        sigDict.Elements["/Filter"] = new PdfName("/Adobe.PPKLite");
        sigDict.Elements["/SubFilter"] = new PdfName("/adbe.pkcs7.detached");
        sigDict.Elements["/Name"] = new PdfString(signerCn, PdfStringEncoding.Unicode);
        sigDict.Elements["/Reason"] = new PdfString(reason, PdfStringEncoding.Unicode);
        sigDict.Elements["/Location"] = new PdfString(location, PdfStringEncoding.Unicode);
        sigDict.Elements["/M"] = new PdfString($"D:{now:yyyyMMddHHmmss}+07'00'");

        var byteRangeArr = new PdfArray(doc);
        byteRangeArr.Elements.Add(new PdfInteger(0));
        byteRangeArr.Elements.Add(new PdfInteger(1000000000));
        byteRangeArr.Elements.Add(new PdfInteger(1000000000));
        byteRangeArr.Elements.Add(new PdfInteger(1000000000));
        sigDict.Elements["/ByteRange"] = byteRangeArr;
        sigDict.Elements["/Contents"] = new PdfLiteral("<" + new string('0', SignatureContentsPlaceholderBytes * 2) + ">");

        // Tạo Widget Annotation (/FT /Sig)
        var widget = new PdfDictionary(doc);
        doc.Internals.AddObject(widget);
        widget.Elements["/Type"] = new PdfName("/Annot");
        widget.Elements["/Subtype"] = new PdfName("/Widget");
        widget.Elements["/FT"] = new PdfName("/Sig");
        widget.Elements["/T"] = new PdfString($"Signature_{now:yyyyMMddHHmmss}");
        widget.Elements["/F"] = new PdfInteger(132);
        widget.Elements["/P"] = page.Reference!;
        widget.Elements["/V"] = sigDict.Reference!;

        var rectArr = new PdfArray(doc);
        if (cornerMode == 3)
        {
            rectArr.Elements.Add(new PdfReal(0));
            rectArr.Elements.Add(new PdfReal(0));
            rectArr.Elements.Add(new PdfReal(0));
            rectArr.Elements.Add(new PdfReal(0));
        }
        else
        {
            double pdfY = page.Height.Point - y - boxH;
            rectArr.Elements.Add(new PdfReal(x));
            rectArr.Elements.Add(new PdfReal(pdfY));
            rectArr.Elements.Add(new PdfReal(x + boxW));
            rectArr.Elements.Add(new PdfReal(pdfY + boxH));
        }
        widget.Elements["/Rect"] = rectArr;

        var annots = page.Elements.GetArray("/Annots");
        if (annots == null)
        {
            annots = new PdfArray(doc);
            page.Elements["/Annots"] = annots;
        }
        annots.Elements.Add(widget.Reference!);

        var acroForm = doc.Internals.Catalog.Elements.GetDictionary("/AcroForm");
        if (acroForm == null)
        {
            acroForm = new PdfDictionary(doc);
            doc.Internals.Catalog.Elements["/AcroForm"] = acroForm;
        }
        acroForm.Elements["/SigFlags"] = new PdfInteger(3);
        var fields = acroForm.Elements.GetArray("/Fields");
        if (fields == null)
        {
            fields = new PdfArray(doc);
            acroForm.Elements["/Fields"] = fields;
        }
        fields.Elements.Add(widget.Reference!);

        using var ms = new MemoryStream();
        doc.Save(ms, false);
        byte[] pdfBytes = ms.ToArray();

        // Tìm vị trí /ByteRange [0 1000000000 1000000000 1000000000] và /Contents <0000...>
        byte[] brMarker = Encoding.ASCII.GetBytes("[0 1000000000 1000000000 1000000000]");
        int brPos = IndexOfBytes(pdfBytes, brMarker, 0);
        if (brPos < 0) throw new InvalidOperationException("Không tìm thấy vị trí ByteRange trong PDF.");

        byte[] contentMarker = Encoding.ASCII.GetBytes("<" + new string('0', 64));
        int contentPos = IndexOfBytes(pdfBytes, contentMarker, 0);
        if (contentPos < 0) throw new InvalidOperationException("Không tìm thấy vị trí Contents trong PDF.");

        int hexStart = contentPos + 1;
        int hexEnd = hexStart + SignatureContentsPlaceholderBytes * 2;
        int part2Start = hexEnd + 1;
        int part2Len = pdfBytes.Length - part2Start;

        string actualBr = $"[0 {contentPos} {part2Start} {part2Len}]";
        if (actualBr.Length > brMarker.Length) throw new InvalidOperationException("ByteRange vượt kích thước dự phòng.");
        string paddedBr = actualBr.PadRight(brMarker.Length, ' ');
        Array.Copy(Encoding.ASCII.GetBytes(paddedBr), 0, pdfBytes, brPos, brMarker.Length);

        // Tính SHA-256 trên 2 đoạn ByteRange
        byte[] hash;
        using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        {
            sha.AppendData(pdfBytes, 0, contentPos);
            sha.AppendData(pdfBytes, part2Start, part2Len);
            hash = sha.GetHashAndReset();
        }

        byte[] cmsDer = BuildCmsDetachedSignedData(cert, hash);
        if (cmsDer.Length > SignatureContentsPlaceholderBytes)
            throw new InvalidOperationException("Chữ ký CMS vượt quá dung lượng vùng /Contents.");

        string hexSig = Convert.ToHexString(cmsDer).ToLowerInvariant();
        byte[] hexBytes = Encoding.ASCII.GetBytes(hexSig);
        Array.Copy(hexBytes, 0, pdfBytes, hexStart, hexBytes.Length);

        File.WriteAllBytes(outputPdfPath, pdfBytes);
    }

    private static byte[] BuildCmsDetachedSignedData(X509Certificate2 cert, byte[] sha256Digest)
    {
        using var rsa = cert.GetRSAPrivateKey() ?? throw new InvalidOperationException("Không có khóa RSA.");
        byte[] sigBytes = rsa.SignHash(sha256Digest, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        var writer = new AsnWriter(AsnEncodingRules.DER);
        // ContentInfo SEQUENCE
        using (writer.PushSequence())
        {
            writer.WriteObjectIdentifier("1.2.840.113549.1.7.2"); // signedData
            using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, true)))
            {
                // SignedData SEQUENCE
                using (writer.PushSequence())
                {
                    writer.WriteInteger(1); // version

                    // digestAlgorithms SET OF AlgorithmIdentifier
                    using (writer.PushSetOf())
                    {
                        using (writer.PushSequence())
                        {
                            writer.WriteObjectIdentifier("2.16.840.1.101.3.4.2.1"); // SHA-256
                            writer.WriteNull();
                        }
                    }

                    // encapContentInfo SEQUENCE (detached data)
                    using (writer.PushSequence())
                    {
                        writer.WriteObjectIdentifier("1.2.840.113549.1.7.1"); // id-data
                    }

                    // certificates [0] IMPLICIT SET
                    using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, true)))
                    {
                        writer.WriteEncodedValue(cert.RawData);
                    }

                    // signerInfos SET OF SignerInfo
                    using (writer.PushSetOf())
                    {
                        using (writer.PushSequence())
                        {
                            writer.WriteInteger(1); // version

                            // IssuerAndSerialNumber SEQUENCE
                            using (writer.PushSequence())
                            {
                                writer.WriteEncodedValue(cert.IssuerName.RawData);
                                // SerialNumber INTEGER (big-endian, đảm bảo dương nếu bit cao = 1)
                                byte[] serialBe = cert.GetSerialNumber().Reverse().ToArray();
                                writer.WriteInteger(new System.Numerics.BigInteger(serialBe, isUnsigned: true, isBigEndian: true));
                            }

                            // digestAlgorithm
                            using (writer.PushSequence())
                            {
                                writer.WriteObjectIdentifier("2.16.840.1.101.3.4.2.1");
                                writer.WriteNull();
                            }

                            // signatureAlgorithm (rsaEncryption)
                            using (writer.PushSequence())
                            {
                                writer.WriteObjectIdentifier("1.2.840.113549.1.1.1");
                                writer.WriteNull();
                            }

                            writer.WriteOctetString(sigBytes);
                        }
                    }
                }
            }
        }
        return writer.Encode();
    }

    internal sealed class PdfSigInspectInfo
    {
        public string SignerName { get; init; } = "";
        public string Status { get; init; } = "";
        public string Reason { get; init; } = "";
        public string Location { get; init; } = "";
        public string SignedAt { get; init; } = "";
        public string Issuer { get; init; } = "";
        public string ValidityRange { get; init; } = "";
    }

    internal static List<PdfSigInspectInfo> InspectPdfDigitalSignatures(string pdfPath)
    {
        var list = new List<PdfSigInspectInfo>();
        try
        {
            byte[] pdfBytes = File.ReadAllBytes(pdfPath);
            using var doc = SharpPdfReader.Open(pdfPath, SharpPdfOpenMode.Import);
            var seen = new HashSet<string>();

            foreach (var page in doc.Pages)
            {
                var annots = page.Elements.GetArray("/Annots");
                if (annots == null) continue;
                for (int i = 0; i < annots.Elements.Count; i++)
                {
                    var annot = annots.Elements.GetDictionary(i);
                    if (annot == null || annot.Elements.GetName("/FT") != "/Sig") continue;
                    var v = annot.Elements.GetDictionary("/V");
                    if (v == null) continue;

                    string name = v.Elements.GetString("/Name");
                    string reason = v.Elements.GetString("/Reason");
                    string loc = v.Elements.GetString("/Location");
                    string m = v.Elements.GetString("/M");
                    string key = $"{name}|{m}|{reason}";
                    if (!seen.Add(key)) continue;

                    string status = "Đã nhúng chữ ký";
                    string issuer = "";
                    string validityRange = "";

                    var brArr = v.Elements.GetArray("/ByteRange");
                    if (brArr != null && brArr.Elements.Count == 4)
                    {
                        long p0 = brArr.Elements.GetInteger(0);
                        long l0 = brArr.Elements.GetInteger(1);
                        long p1 = brArr.Elements.GetInteger(2);
                        long l1 = brArr.Elements.GetInteger(3);
                        bool byteRangeOk = p0 == 0 && p1 + l1 == pdfBytes.Length && l0 > 0 && p1 > l0;

                        if (!byteRangeOk)
                        {
                            status = "⚠ Tệp đã thay đổi sau khi ký (ByteRange không khớp)";
                        }
                        else if (TryVerifySignatureCrypto(pdfBytes, p0, l0, p1, l1, out bool cryptoValid, out X509Certificate2? signerCert, out string cryptoError))
                        {
                            if (cryptoValid && signerCert != null)
                            {
                                bool expired = DateTime.Now < signerCert.NotBefore || DateTime.Now > signerCert.NotAfter;
                                status = expired
                                    ? "✓ Chữ ký hợp lệ, nhưng chứng thư đã hết hạn/chưa hiệu lực"
                                    : "✓ Chữ ký hợp lệ (đã xác thực mật mã)";
                                issuer = signerCert.GetNameInfo(X509NameType.SimpleName, true);
                                if (string.IsNullOrWhiteSpace(issuer)) issuer = signerCert.Issuer;
                                validityRange = $"{signerCert.NotBefore:dd/MM/yyyy} - {signerCert.NotAfter:dd/MM/yyyy}";
                            }
                            else
                            {
                                status = "✗ Chữ ký không hợp lệ (tệp đã bị sửa sau khi ký)";
                            }
                        }
                        else
                        {
                            status = $"Đã nhúng chữ ký (không xác thực được mật mã: {cryptoError})";
                        }
                    }

                    list.Add(new PdfSigInspectInfo
                    {
                        SignerName = string.IsNullOrWhiteSpace(name) ? "(Không rõ tên)" : name,
                        Status = status,
                        Reason = reason ?? "",
                        Location = loc ?? "",
                        SignedAt = m ?? "",
                        Issuer = issuer,
                        ValidityRange = validityRange,
                    });
                }
            }
        }
        catch { }
        return list;
    }

    /// <summary>
    /// Xác thực mật mã thực sự của chữ ký số PDF: giải mã CMS/PKCS#7 trong vùng /Contents
    /// (xác định qua khoảng trống giữa 2 đoạn /ByteRange), rồi so khớp digest + chữ ký với
    /// đúng nội dung tệp đã ký (không chỉ kiểm tra độ dài ByteRange như trước).
    /// </summary>
    private static bool TryVerifySignatureCrypto(byte[] pdfBytes, long p0, long l0, long p1, long l1,
        out bool cryptoValid, out X509Certificate2? signerCert, out string error)
    {
        cryptoValid = false;
        signerCert = null;
        error = "";
        try
        {
            int gapStart = (int)(p0 + l0);
            int gapLen = (int)(p1 - gapStart);
            if (gapLen <= 0 || gapStart + gapLen > pdfBytes.Length) { error = "vùng Contents không hợp lệ"; return false; }

            string gapText = Encoding.ASCII.GetString(pdfBytes, gapStart, gapLen);
            int lt = gapText.IndexOf('<');
            int gt = gapText.LastIndexOf('>');
            if (lt < 0 || gt <= lt) { error = "không tìm thấy /Contents dạng hex"; return false; }

            string hex = new string(gapText.Substring(lt + 1, gt - lt - 1).Where(c => !char.IsWhiteSpace(c)).ToArray());
            if (hex.Length % 2 != 0) hex = hex[..^1];
            byte[] raw = Convert.FromHexString(hex);

            int end = raw.Length;
            while (end > 0 && raw[end - 1] == 0) end--;
            byte[] cmsDer = raw[0..end];

            byte[] signedContent = new byte[l0 + l1];
            Array.Copy(pdfBytes, (int)p0, signedContent, 0, (int)l0);
            Array.Copy(pdfBytes, (int)p1, signedContent, (int)l0, (int)l1);

            var cms = new SignedCms(new ContentInfo(signedContent), detached: true);
            cms.Decode(cmsDer);
            try
            {
                cms.CheckSignature(verifySignatureOnly: true);
                cryptoValid = true;
            }
            catch
            {
                cryptoValid = false;
            }

            signerCert = cms.SignerInfos.Count > 0 ? cms.SignerInfos[0].Certificate : (cms.Certificates.Count > 0 ? cms.Certificates[0] : null);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static int IndexOfBytes(byte[] haystack, byte[] needle, int startIndex)
    {
        for (int i = startIndex; i <= haystack.Length - needle.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j]) { match = false; break; }
            }
            if (match) return i;
        }
        return -1;
    }
}

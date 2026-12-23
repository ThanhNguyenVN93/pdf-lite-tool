# Nhóm 6: Nâng cấp tiệm cận Adobe/Foxit (Advanced Editing & Standards)

Tập trung vào các khoảng trống lớn nhất so với Acrobat DC/Pro và Foxit PDF Editor. Chia thành 4 nhóm nhỏ theo tính chất công việc.

---

## 6.1. Biên tập nội dung (Content Editing)

### 1. Sửa chữ trực tiếp trong PDF (Edit Text — Redact & Overlay)
- **Mô tả:** Cho phép click vào một dòng/cụm chữ có sẵn trên trang, che (redact) vùng chữ cũ rồi vẽ đè chữ mới cùng font/size/vị trí ước lượng từ glyph gốc; giới hạn ở việc sửa trong đúng khung chữ ban đầu (không reflow toàn đoạn).
- **Lợi ích:** Sửa lỗi chính tả, đổi ngày tháng, số liệu ngắn mà không cần dựng lại cả trang như Word.
- **Gợi ý triển khai:** Dùng toạ độ glyph từ PdfiumViewer để xác định bounding box của cụm chữ; redact bằng hình chữ nhật trắng đè lên content stream cũ (giống cơ chế `Pattern Redaction` đã có), sau đó `XGraphics.DrawString` chữ mới với auto-shrink font nếu text mới dài hơn khung gốc.
- **Giới hạn:** Không hỗ trợ reflow nhiều dòng/đoạn như Acrobat Pro hay Foxit Editor (xem ghi chú cuối file).

### 2. Giữ bố cục nâng cao khi chuyển sang Word/Excel
- **Mô tả:** Cải thiện `MainForm.Conversions.cs` / `ConversionsPlus.cs` để bám theo toạ độ text/box thực tế (từ PdfiumViewer) thay vì chỉ lấy text tuần tự — giữ được cột, bảng, margin, cỡ chữ tương đối đúng vị trí gốc.
- **Lợi ích:** Giảm công sức canh lại layout thủ công sau khi convert, đặc biệt với báo cáo tài chính, hợp đồng nhiều cột.
- **Gợi ý triển khai:** Nhóm các run text theo khoảng cách dòng/cột (clustering theo toạ độ X/Y), ánh xạ sang bảng/textbox trong DOCX thay vì paragraph phẳng.

---

## 6.2. Chuẩn hoá & Bảo mật (Standards & Security)

### 3. Chuyển chuẩn lưu trữ PDF/A (PDF/A-1b, PDF/A-2b)
- **Mô tả:** Chuyển file PDF sang chuẩn PDF/A: nhúng toàn bộ font, gắn metadata XMP, output intent ICC profile, loại bỏ JavaScript/encryption/transparency không hợp lệ theo từng mức (A-1b, A-2b).
- **Lợi ích:** Đáp ứng yêu cầu lưu trữ hồ sơ pháp lý, hoá đơn điện tử, tài liệu nội bộ cần đảm bảo mở lại đúng nguyên trạng sau nhiều năm.
- **Gợi ý triển khai:** PDFsharp hỗ trợ nhúng font và chỉnh metadata; viết thêm bộ kiểm tra tuân thủ (validator) đơn giản: báo lỗi nếu phát hiện font chưa nhúng, JavaScript, hoặc encryption trước khi xuất.

### 4. Quyền hạn chi tiết khi đặt mật khẩu (Permission Password)
- **Mô tả:** Tách rõ User Password (mật khẩu mở file) và Owner Password (mật khẩu chủ sở hữu), cho phép tick chọn cấm riêng từng quyền: in ấn, copy nội dung, chỉnh sửa, điền form, trích xuất trang.
- **Lợi ích:** Chia sẻ file cho đối tác xem được nhưng không copy/in được.
- **Gợi ý triển khai:** PDFsharp (`PdfSecuritySettings`) đã hỗ trợ sẵn các cờ quyền (`PermitPrint`, `PermitExtractContent`, `PermitModifyDocument`...), chỉ cần bổ sung UI chọn quyền trong hộp thoại đặt mật khẩu hiện có.

### 5. Kiểm tra & xác thực chữ ký số (Signature Verification)
- **Mô tả:** Khi mở file đã ký số, tự kiểm tra tính toàn vẹn và hiển thị trạng thái hợp lệ/không hợp lệ, kèm thông tin chứng thư (CA cấp, hạn hiệu lực).
- **Lợi ích:** Tăng độ tin cậy khi nhận văn bản ký số từ bên ngoài, đặc biệt hồ sơ hành chính/hợp đồng điện tử.
- **Gợi ý triển khai:** Mở rộng `MainForm.DigitalSignature.cs` để đọc lại trường `/ByteRange` và `/Contents`, verify hash bằng `System.Security.Cryptography.Pkcs`.

### 6. Nhật ký thao tác file (Edit Audit Trail)
- **Mô tả:** Ghi lại lịch sử các lần mở/sửa/lưu file quan trọng (ai, khi nào, thao tác gì).
- **Lợi ích:** Truy vết trách nhiệm khi nhiều người cùng xử lý 1 bộ hồ sơ trong môi trường doanh nghiệp.
- **Gợi ý triển khai:** Tận dụng `AppLogger.cs` đã có sẵn, ghi thêm sự kiện theo từng file (hash SHA-256 làm khóa) vào `%AppData%\PdfLiteTool\audit.json`.

---

## 6.3. So sánh & Tìm kiếm (Compare & Search)

### 7. So sánh trực quan 2 trang chồng ảnh (Visual Overlay Compare)
- **Mô tả:** Mở rộng `MainForm.VisualDiffAndBook.cs`: chồng 2 trang (ảnh cũ/mới) lên nhau theo chế độ trong suốt hoặc tô màu khác biệt pixel (đỏ = mất, xanh = thêm).
- **Lợi ích:** Phát hiện lệch logo, hình ảnh, con dấu mà Text Diff không bắt được.
- **Gợi ý triển khai:** Dùng `OpenCvSharp` để align 2 ảnh render cùng DPI rồi tính `absdiff` giữa 2 ma trận pixel, tô màu vùng chênh lệch vượt ngưỡng.

### 8. So sánh hàng loạt nhiều cặp file (Batch Compare)
- **Mô tả:** Mở rộng Text Diff / Visual Overlay Compare để chạy so sánh tự động cho nhiều cặp file (ghép theo tên file trùng nhau giữa 2 thư mục), xuất báo cáo tổng hợp.
- **Lợi ích:** Rà soát nhanh một đợt hợp đồng/báo cáo sửa đổi hàng loạt thay vì so từng cặp thủ công.
- **Gợi ý triển khai:** Tái sử dụng logic `MainForm.TextDiff.cs`/`VisualDiffAndBook.cs`, chạy vòng lặp theo cặp file ghép tên, gom kết quả vào 1 file Excel/HTML tổng hợp.

### 9. Tìm kiếm nâng cao đa file (Advanced Multi-file Search)
- **Mô tả:** Tìm kiếm theo từ khóa hoặc Regex xuyên suốt nhiều file PDF trong 1 thư mục, trả về danh sách file + số trang + đoạn trích khớp.
- **Lợi ích:** Tra cứu nhanh 1 điều khoản/số hợp đồng nằm ở file nào trong hàng trăm file lưu trữ.
- **Gợi ý triển khai:** Dùng lại engine OCR/text-extract đã có, chạy song song (`Parallel.ForEach`) trên danh sách file, index kết quả tạm thời để hiển thị nhanh.

---

## 6.4. Trang & Dữ liệu tự động (Page Layout & Data Automation)

### 10. Đánh số trang nâng cao theo Section (Sectioned Page Numbering)
- **Mô tả:** Đặt kiểu số khác nhau theo từng vùng trang: số La Mã (`i, ii, iii`) cho phần mở đầu/mục lục, số Ả Rập (`1, 2, 3`) cho nội dung chính, có thể reset số ở mỗi chương.
- **Lợi ích:** Chuẩn hoá tài liệu học thuật, báo cáo, luận văn theo đúng quy cách trình bày hành chính.
- **Gợi ý triển khai:** Mở rộng tính năng Header/Footer hiện có để lưu nhiều "dải trang" (page range) với kiểu số và điểm bắt đầu riêng.

### 11. Resize/Scale toàn bộ PDF theo tỉ lệ hoặc khổ đích
- **Mô tả:** Ngoài "Chuẩn hoá A4" hiện có, thêm tùy chọn co giãn theo phần trăm tuỳ ý (vd: 90%, 141% để A4→A3) hoặc chọn khổ đích bất kỳ (Letter, A3, A5) và tự tính tỉ lệ fit.
- **Lợi ích:** In đúng tỉ lệ bản vẽ kỹ thuật, hoặc thu nhỏ/phóng to hàng loạt file trước khi gộp vào bộ hồ sơ chung khổ giấy.
- **Gợi ý triển khai:** Tính `scaleFactor` dựa trên `MediaBox` nguồn/đích, áp dụng qua `XGraphics` khi vẽ lại trang mới, giữ tâm trang không bị lệch.

### 12. Trích xuất dữ liệu theo mẫu cố định (Template Field Extraction)
- **Mô tả:** Cho người dùng vẽ khung vùng cố định trên 1 trang mẫu (vd: ô "Số hóa đơn", "Ngày", "Tổng tiền") rồi áp dụng template đó để tự OCR/trích đúng vùng ấy trên hàng loạt file có cùng bố cục, xuất ra Excel/CSV.
- **Lợi ích:** Xử lý hàng loạt hóa đơn, CCCD, phiếu thu có cùng mẫu mà không cần gõ tay lại từng trường.
- **Gợi ý triển khai:** Lưu template dưới dạng toạ độ tương đối (% theo chiều rộng/cao trang) trong JSON, tái sử dụng engine OCR từ `MainForm.SmartScan.cs`/`SmartTableQr.cs` đã có.

---

## Ghi chú về giới hạn kỹ thuật

- **Mục 6.1.1 (Edit Text)** chỉ đạt mức "sửa cụm chữ trong đúng khung gốc", **không** đạt mức reflow toàn đoạn như Acrobat Pro/Foxit Editor. Để đạt mức đó cần xây một text-layout engine riêng (text-block detector + reflow engine + content-stream rewriter) — ước tính công sức nhiều tháng, nên tách thành roadmap riêng nếu được ưu tiên sau này.
- **PDF/X** (chuẩn in ấn thương mại, khác PDF/A) không nằm trong phạm vi nhóm người dùng hiện tại của tool nên không đưa vào roadmap này.
- **Mục 6.2.3 (PDF/A)** chỉ ở mức "best effort": gỡ JavaScript/encryption, nhúng metadata XMP + OutputIntent ICC (sRGB), kèm validator báo lỗi font chưa nhúng — nhưng **không** tự nhúng lại font còn thiếu của tài liệu gốc (cần dựng lại nội dung trang, nằm ngoài phạm vi). Nên dùng công cụ thẩm định PDF/A chuyên dụng (vd. veraPDF) để kiểm tra lại trước khi lưu trữ chính thức lâu dài.
- **Mục 6.2.4 (Quyền hạn chi tiết khi đặt mật khẩu)** thực ra đã được triển khai từ trước (hộp thoại "Đặt mật khẩu mở tệp / Phân quyền chi tiết" đã có đủ các cờ `PermitPrint`, `PermitExtractContent`, `PermitModifyDocument`, `PermitAnnotations`, `PermitAssembleDocument`, `PermitFormsFill`), không cần làm thêm.
- **Mục 6.3.7 (So sánh trực quan 2 trang chồng ảnh)** cũng đã được triển khai từ trước trong `MainForm.VisualDiffAndBook.cs` (`OpenVisualPixelDiffDialog`: 3 chế độ chồng ảnh/tô màu, ngưỡng tuỳ chỉnh), không cần làm thêm — Batch Compare (6.3.8) chỉ tái sử dụng lại các hàm OpenCV của tính năng này cho trang đầu mỗi cặp file.
- **Mục 6.3.9 (Tìm kiếm đa file)** chỉ dùng lớp text PDF sẵn có (`PdfDocument.GetPdfText`), **không** có fallback OCR cho PDF scan không có lớp văn bản (muốn tìm trong PDF scan cần chạy OCR toàn bộ trước, chi phí cao nên để người dùng tự quyết). Quét tuần tự từng tệp (không dùng `Parallel.ForEach` như gợi ý ban đầu) để tránh rủi ro cập nhật UI tiến trình từ nhiều luồng cùng lúc; với vài trăm file vẫn đủ nhanh, có thể tối ưu song song sau nếu cần.
- **Mục 6.4.10 (Đánh số trang theo Section)** reset số luôn được tính theo từng dải trang do người dùng khai báo thủ công (Từ trang/Đến trang), **không** tự động dò ranh giới chương theo Bookmark như gợi ý "có thể reset số ở mỗi chương" trong mô tả gốc — việc này an toàn và dễ kiểm soát hơn, nhưng người dùng cần tự biết trang bắt đầu/kết thúc mỗi phần.
- **Mục 6.4.11 (Resize/Scale)** đã mở rộng trực tiếp hộp thoại "Đổi khổ giấy tùy chỉnh" có sẵn: thêm khổ A3 vào danh sách dựng sẵn, và thêm chế độ "co giãn theo % tuỳ ý" (giữ nguyên khổ gốc nhân thêm hệ số %) bên cạnh chế độ "chọn khổ đích rồi tự fit" đã có từ trước.
- **Mục 6.4.12 (Template Field Extraction)** chỉ áp dụng Template lên **trang đầu tiên** đã ghi trong Template của mỗi tệp (không tự dò trang tương tự trong tệp nhiều trang); độ chính xác OCR phụ thuộc engine Tesseract sẵn có của tool (không có mô hình OCR chuyên biệt hoá đơn/CCCD) và yêu cầu các tệp áp dụng phải cùng bố cục/tỉ lệ với trang mẫu đã vẽ Template. Quét tuần tự từng tệp (giống 6.3.9) để tránh xung đột cập nhật tiến trình UI.

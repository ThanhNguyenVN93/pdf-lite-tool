# PDF-lite Tool

Ứng dụng desktop Windows (WinForms + Guna.UI2) để xem và chỉnh sửa PDF, kèm OCR nhận dạng văn bản.
A Windows desktop app (WinForms + Guna.UI2) for viewing and editing PDF files, with built-in OCR.

---

## 🇻🇳 Tiếng Việt

### Tính năng

- **Xem PDF thật** qua PDFium: cuộn trang, phóng to/thu nhỏ, xoay trang, xem trước thumbnail từng trang, xem thuộc tính tài liệu.
- **Mở nhiều tab kiểu SumatraPDF**: mỗi tệp mở trong một tab riêng, giữ riêng trang/zoom/xoay/cache OCR của từng tab; đóng tab tự chuyển sang tab lân cận; hỗ trợ `Ctrl+Tab` (chuyển tab) và `Ctrl+W` (đóng tab).
- **Mở PDF có mật khẩu**: nếu tệp bị khoá, ứng dụng sẽ hỏi mật khẩu để mở, báo lỗi và cho thử lại nếu nhập sai.
- **Gộp PDF**: chọn nhiều tệp PDF, gộp thành một tệp duy nhất theo thứ tự chọn.
- **Tách trang**: tách mỗi trang của tệp đang mở thành các tệp PDF riêng lẻ.
- **Trích trang**: trích một khoảng trang tuỳ chọn (ví dụ `1-3,5`) ra tệp mới.
- **Sắp xếp lại trang**: kéo thả/di chuyển thứ tự trang bằng danh sách xem trước thumbnail, lưu thành tệp mới.
- **Lưu**: lưu lại tệp đang mở, áp dụng góc xoay đã chỉnh vào từng trang.
- **Watermark**: chèn watermark chữ tuỳ chỉnh, xoay chéo, mờ, lên mọi trang.
- **Nén PDF**: giảm dung lượng tệp bằng cách nén lại nội dung stream, đồng thời nén lại các ảnh JPEG nhúng trong tệp với chất lượng tuỳ chọn (10–95%) để giảm dung lượng sâu hơn.
- **In + Xem trước**: dùng hộp thoại in chuẩn của Windows kèm xem trước trước khi in.
- **OCR (Tesseract)**: nhận dạng văn bản trên trang đang xem, hỗ trợ tiếng Việt và tiếng Anh, hiển thị độ tin cậy, cho phép lưu kết quả ra tệp `.txt`.
  - Tiền xử lý ảnh bằng OpenCvSharp trước khi nhận dạng, có thể bật/tắt từng bước:
    - **Khử nghiêng (deskew)** — tự động phát hiện và chỉnh thẳng góc nghiêng của trang.
    - **Hiệu chỉnh phối cảnh** — dò khung trang và warp về hình chữ nhật chuẩn (hữu ích với ảnh scan/chụp).
    - **Khử bóng** — làm đều ánh sáng, loại bỏ vùng tối/bóng đổ trên trang.
    - **Nhị phân hóa** — tăng độ tương phản chữ/nền bằng adaptive threshold.
- **Tạo PDF có thể tìm kiếm**: OCR toàn bộ tài liệu rồi nhúng một lớp văn bản ẩn (có thể chọn/tìm kiếm) đè lên nội dung trang gốc, lưu thành tệp PDF mới — có thanh tiến trình cho tài liệu nhiều trang.
- **Kéo-thả mở tệp + Tệp gần đây + Nhớ phiên làm việc**: kéo tệp PDF thả vào cửa sổ để mở ngay; danh sách tệp đã mở gần đây hiện trong menu *Gần đây ▾*; tự động khôi phục các tab đang mở ở lần chạy trước.
- **Giao diện Fluent hiện đại + Dark Mode**: hỗ trợ chuyển đổi Sáng/Tối tức thì (lưu tự động), thu gọn/mở rộng 2 sidebar, đảo màu nội dung PDF khi đọc ban đêm (`Đảo màu`), và chế độ toàn màn hình (`F11`).
- **Tìm kiếm (`Ctrl+F`), Nhảy trang (`Ctrl+G`) & Copy chữ**: tìm kiếm văn bản trong PDF, nhảy nhanh tới trang, copy toàn bộ chữ trên trang, và phím tắt / cuộn chuột đầy đủ (`Ctrl+O/S/P/+/-/0`, `Ctrl+Cuộn chuột`).
- **Highlight, Che thông tin (Redaction), Đóng dấu & Chữ ký**: bôi vàng Highlight trực tiếp trên trang, che đen vĩnh viễn thông tin nhạy cảm (làm phẳng trang), đóng dấu mẫu (*ĐÃ DUYỆT*, *BẢN NHÁP*, *BÍ MẬT*...), đánh số trang, và chèn ảnh chữ ký/con dấu PNG.
- **Xử lý trang nâng cao & Chuyển đổi**: tách theo nhóm N trang, xoá trang, cắt lề (Crop), chèn trang trắng, chuẩn hoá khổ A4, so sánh 2 PDF cạnh nhau (Split View), xuất **PDF → Ảnh (PNG/JPG)**, **PDF → TXT**, **Ảnh → PDF**, **Dán ảnh Clipboard (`Ctrl+V`) → PDF**.
- **Bảo mật & Hệ thống**: đặt mật khẩu / gỡ mật khẩu PDF đã biết mật khẩu, sửa Metadata (Tiêu đề/Tác giả/Từ khoá), và tích hợp menu chuột phải Windows (*Mở bằng PDF-lite Tool*).
- **Trình đọc gốc EPUB/MOBI (reflow thật)**: EPUB và MOBI mở trong cửa sổ đọc riêng, render gốc không qua chuyển đổi PDF — reflow theo cỡ chữ, có mục lục (TOC), ảnh nhúng hiển thị đúng. Các MOBI dạng KF8/AZW3-only, nén HUFF/CDIC hoặc có DRM sẽ tự rơi về đường chuyển đổi PDF (có hỏi xác nhận).
- **Mở thêm định dạng universal**: MOBI/PRC/AZW và CBZ/CBR mở được bằng cách chuyển đổi sang PDF để xem qua trình xem PDFium sẵn có.
- **Xuất PDF → CBZ/EPUB** (chuyển đổi ngược), chọn trong menu *Chuyển đổi ▾*.
- **Cờ dòng lệnh kiểu SumatraPDF**: `PdfLiteTool.exe -page N file.pdf` mở hoặc kích hoạt cửa sổ đang chạy và nhảy thẳng tới trang N — dùng cho công cụ bên ngoài (ví dụ forward-search từ LaTeX).
- **Tự động tải lại khi file thay đổi từ bên ngoài**: nếu PDF đang mở bị ghi đè bởi một tiến trình khác (ví dụ biên dịch lại LaTeX), ứng dụng tự tải lại nội dung mới, giữ nguyên trang/zoom/xoay đang xem, không hỏi lại mật khẩu hay làm phiền người dùng.
- **Chống crash khi trang PDF lỗi**: trang PDF hỏng/không render được sẽ hiện ảnh placeholder thay vì làm sập toàn bộ ứng dụng; có thêm lưới an toàn bắt lỗi toàn cục ở mức ứng dụng.

### Công nghệ sử dụng

| Thành phần | Thư viện |
|---|---|
| Giao diện | WinForms + Guna.UI2 |
| Hiển thị/Render PDF | PdfiumViewer (PDFium) |
| Chỉnh sửa cấu trúc PDF (gộp/tách/trích/watermark/nén/mật khẩu/ảnh→PDF/text ẩn) | PdfSharp 6.x (giấy phép **AGPLv3**) |
| OCR | Tesseract (.NET wrapper, dữ liệu ngôn ngữ `tessdata_fast`) |
| Tiền xử lý ảnh OCR | OpenCvSharp4 |
| Trình đọc EPUB/MOBI gốc | WebView2 + epub.js (BSD-2-Clause) + JSZip (MIT) |
| Giải nén CBZ/CBR | SharpCompress |
| Nền tảng | .NET 8, Windows x64 |

### Lưu ý giấy phép (AGPL)

Dự án dùng **PdfSharp 6.x** theo giấy phép **AGPLv3** (miễn phí). Theo điều khoản AGPL, nếu phần mềm được phân phối hoặc chạy như một dịch vụ, mã nguồn đầy đủ của ứng dụng phải được công khai — đây là lý do repo này ở chế độ public trên GitHub.

### Build & chạy

```powershell
cd src/PdfLiteTool
dotnet build
dotnet run
```

Yêu cầu: .NET 8 SDK, Windows x64 (dự án dùng thư viện native PDFium/Tesseract/OpenCV chỉ chạy trên Windows).

---

## 🇬🇧 English

### Features

- **Real PDF viewing** via PDFium: page scrolling, zoom, rotate, thumbnail preview per page, document properties panel.
- **SumatraPDF-style tabs**: each file opens in its own tab, keeping its own page/zoom/rotation/OCR cache; closing a tab auto-switches to the neighboring one; supports `Ctrl+Tab` (switch tabs) and `Ctrl+W` (close tab).
- **Open password-protected PDFs**: prompts for a password when a file is locked, shows an error and lets you retry on a wrong password.
- **Merge PDFs**: combine multiple selected PDF files into one, in the chosen order.
- **Split pages**: split every page of the open file into separate single-page PDF files.
- **Extract pages**: extract a custom page range (e.g. `1-3,5`) into a new file.
- **Reorder pages**: reorder pages via a thumbnail-preview list, save as a new file.
- **Save**: re-save the open file, baking in any applied page rotation.
- **Watermark**: add a custom, diagonal, semi-transparent text watermark to every page.
- **Compress PDF**: reduce file size by recompressing content streams, and re-encode embedded JPEG images at a chosen quality (10–95%) for deeper compression.
- **Print + Preview**: standard Windows print dialog with print preview.
- **OCR (Tesseract)**: recognize text on the current page, supports Vietnamese and English, shows confidence score, lets you save the result as `.txt`.
  - Image preprocessing via OpenCvSharp before recognition, each step independently toggleable:
    - **Deskew** — automatically detects and corrects page tilt.
    - **Perspective correction** — detects the page boundary and warps it to a clean rectangle (useful for scans/photos).
    - **Shadow removal** — evens out lighting and removes shadowed/dark regions.
    - **Binarization** — increases text/background contrast via adaptive thresholding.
- **Searchable PDF**: OCRs the whole document and embeds an invisible, selectable/searchable text layer over the original page content, saved as a new PDF file — with a progress indicator for multi-page documents.
- **Drag & drop + Recent files + Session restore**: drag a PDF file onto the window to open it instantly; keeps a recent files list under *Recent ▾*; restores open tabs from the previous session.
- **Modern Fluent UI + Dark Mode**: instant Light/Dark theme switching (persisted), collapsible sidebars, PDF color inversion for night reading, and Fullscreen mode (`F11`).
- **Search (`Ctrl+F`), Go to Page (`Ctrl+G`) & Copy Text**: full-text search across pages, quick page jump, one-click page text copy, plus keyboard/mouse-wheel shortcuts (`Ctrl+O/S/P/+/-/0`, `Ctrl+Wheel`).
- **Highlight, Redaction, Preset Stamps & Signatures**: draw yellow highlights directly on pages, permanently redact sensitive regions (flattened), apply preset stamps (*APPROVED*, *DRAFT*, *CONFIDENTIAL*...), add page numbers, and insert PNG signature/stamp images.
- **Advanced Page Tools & Conversions**: split every N pages, delete pages, crop margins, insert blank pages, normalize to A4, side-by-side PDF comparison, **PDF → Images (PNG/JPG)**, **PDF → TXT**, **Images → PDF**, and **Clipboard Image (`Ctrl+V`) → PDF**.
- **Security & Windows Integration**: password-protect or unlock known-password PDFs, edit PDF metadata, and register/unregister Windows Explorer right-click menu (*Open with PDF-lite Tool*).
- **Native EPUB/MOBI reader (true reflow)**: EPUB and MOBI open in a dedicated reader window, rendered natively instead of converted to PDF — real reflow at any font size, a table of contents, and correctly displayed embedded images. KF8/AZW3-only, HUFF/CDIC-compressed, or DRM-protected MOBI files fall back to the PDF-conversion path (with a confirmation prompt).
- **Additional universal formats**: MOBI/PRC/AZW and CBZ/CBR open by converting to PDF for viewing through the existing PDFium viewer.
- **PDF → CBZ/EPUB export** (reverse conversion), available from the *Convert ▾* menu.
- **Sumatra-style CLI flag**: `PdfLiteTool.exe -page N file.pdf` opens or activates the running window and jumps straight to page N — useful for external tools (e.g. LaTeX forward-search).
- **Auto-reload on external change**: if the open PDF is overwritten by another process (e.g. a LaTeX recompile), the app silently reloads the new content while keeping the current page/zoom/rotation — no password re-prompt, no interruption.
- **Crash hardening for corrupt pages**: a broken/unrenderable PDF page shows a placeholder image instead of bringing down the whole app, backed by an application-level safety net for unhandled errors.

### Tech stack

| Component | Library |
|---|---|
| UI | WinForms + Guna.UI2 |
| PDF rendering | PdfiumViewer (PDFium) |
| PDF structural editing (merge/split/extract/watermark/compress/password/images-to-PDF/invisible text) | PdfSharp 6.x (**AGPLv3** license) |
| OCR | Tesseract (.NET wrapper, `tessdata_fast` language data) |
| OCR image preprocessing | OpenCvSharp4 |
| Native EPUB/MOBI reader | WebView2 + epub.js (BSD-2-Clause) + JSZip (MIT) |
| CBZ/CBR extraction | SharpCompress |
| Platform | .NET 8, Windows x64 |

### License note (AGPL)

This project uses **PdfSharp 6.x** under the **AGPLv3** free license. Under AGPL, if the software is distributed or run as a service, the full application source must be made public — which is why this repository is public on GitHub.

### Build & run

```powershell
cd src/PdfLiteTool
dotnet build
dotnet run
```

Requirements: .NET 8 SDK, Windows x64 (the native PDFium/Tesseract/OpenCV libraries used here are Windows-only).

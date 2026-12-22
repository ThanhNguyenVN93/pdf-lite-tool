# PDF-lite Tool

Ứng dụng desktop Windows (WinForms + Guna.UI2) để xem và chỉnh sửa PDF, kèm OCR nhận dạng văn bản.
A Windows desktop app (WinForms + Guna.UI2) for viewing and editing PDF files, with built-in OCR.

---

## 🇻🇳 Tiếng Việt

### Tính năng

- **Xem PDF thật** qua PDFium: cuộn trang, phóng to/thu nhỏ, xoay trang, xem trước thumbnail từng trang, xem thuộc tính tài liệu.
- **Gộp PDF**: chọn nhiều tệp PDF, gộp thành một tệp duy nhất theo thứ tự chọn.
- **Tách trang**: tách mỗi trang của tệp đang mở thành các tệp PDF riêng lẻ.
- **Trích trang**: trích một khoảng trang tuỳ chọn (ví dụ `1-3,5`) ra tệp mới.
- **Sắp xếp lại trang**: kéo thả/di chuyển thứ tự trang bằng danh sách xem trước thumbnail, lưu thành tệp mới.
- **Lưu**: lưu lại tệp đang mở, áp dụng góc xoay đã chỉnh vào từng trang.
- **Watermark**: chèn watermark chữ tuỳ chỉnh, xoay chéo, mờ, lên mọi trang.
- **Nén PDF**: giảm dung lượng tệp bằng cách nén lại nội dung stream.
- **In + Xem trước**: dùng hộp thoại in chuẩn của Windows kèm xem trước trước khi in.
- **OCR (Tesseract)**: nhận dạng văn bản trên trang đang xem, hỗ trợ tiếng Việt và tiếng Anh, hiển thị độ tin cậy, cho phép lưu kết quả ra tệp `.txt`.
  - Tiền xử lý ảnh bằng OpenCvSharp trước khi nhận dạng, có thể bật/tắt từng bước:
    - **Khử nghiêng (deskew)** — tự động phát hiện và chỉnh thẳng góc nghiêng của trang.
    - **Hiệu chỉnh phối cảnh** — dò khung trang và warp về hình chữ nhật chuẩn (hữu ích với ảnh scan/chụp).
    - **Khử bóng** — làm đều ánh sáng, loại bỏ vùng tối/bóng đổ trên trang.
    - **Nhị phân hóa** — tăng độ tương phản chữ/nền bằng adaptive threshold.

### Công nghệ sử dụng

| Thành phần | Thư viện |
|---|---|
| Giao diện | WinForms + Guna.UI2 |
| Hiển thị/Render PDF | PdfiumViewer (PDFium) |
| Chỉnh sửa cấu trúc PDF (gộp/tách/trích/watermark/nén) | PdfSharp 6.x (giấy phép **AGPLv3**) |
| OCR | Tesseract (.NET wrapper, dữ liệu ngôn ngữ `tessdata_fast`) |
| Tiền xử lý ảnh OCR | OpenCvSharp4 |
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
- **Merge PDFs**: combine multiple selected PDF files into one, in the chosen order.
- **Split pages**: split every page of the open file into separate single-page PDF files.
- **Extract pages**: extract a custom page range (e.g. `1-3,5`) into a new file.
- **Reorder pages**: reorder pages via a thumbnail-preview list, save as a new file.
- **Save**: re-save the open file, baking in any applied page rotation.
- **Watermark**: add a custom, diagonal, semi-transparent text watermark to every page.
- **Compress PDF**: reduce file size by recompressing content streams.
- **Print + Preview**: standard Windows print dialog with print preview.
- **OCR (Tesseract)**: recognize text on the current page, supports Vietnamese and English, shows confidence score, lets you save the result as `.txt`.
  - Image preprocessing via OpenCvSharp before recognition, each step independently toggleable:
    - **Deskew** — automatically detects and corrects page tilt.
    - **Perspective correction** — detects the page boundary and warps it to a clean rectangle (useful for scans/photos).
    - **Shadow removal** — evens out lighting and removes shadowed/dark regions.
    - **Binarization** — increases text/background contrast via adaptive thresholding.

### Tech stack

| Component | Library |
|---|---|
| UI | WinForms + Guna.UI2 |
| PDF rendering | PdfiumViewer (PDFium) |
| PDF structural editing (merge/split/extract/watermark/compress) | PdfSharp 6.x (**AGPLv3** license) |
| OCR | Tesseract (.NET wrapper, `tessdata_fast` language data) |
| OCR image preprocessing | OpenCvSharp4 |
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

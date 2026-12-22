# PDF-lite Tool — Ghi chú dự án

> File tổng hợp từ quá trình brainstorm. Cập nhật dần khi có quyết định mới.

## 1. Mục tiêu
Một trình PDF nhẹ kiểu SumatraPDF, nhưng có thêm convert/edit/OCR cơ bản —
không cloud, không AI phụ, không quảng cáo, portable, không cần cài đặt.

## 2. Phạm vi (Scope)

### Có (Phase 1 — MVP)
- View PDF nhẹ, nét ở mọi mức zoom (PDFium, re-render theo DPI, không scale bitmap cache)
- Fit width mặc định
- Thao tác cấu trúc cơ bản: rotate, merge, split, extract page, reorder, watermark, compress (PDFsharp)
- Export PDF → ảnh, PDF → text

### Có (Phase 2)
- OCR: tiền xử lý ảnh bằng OpenCvSharp (deskew, dewarp phối cảnh, khử bóng, binarize)
  rồi mới OCR — bắt buộc với ảnh kiểu CamScanner, nếu không pipeline OCR nào cũng sai.
- Engine OCR: Tesseract (nhẹ) hoặc PaddleOCR/PP-StructureV2 (nặng hơn, nhận diện bảng tốt hơn)
- "Reading mode" (reflow) tuỳ chọn cho PDF toàn chữ (tách biệt view gốc, bật/tắt được)

### Có (Phase 3 — sau khi Phase 1-2 ổn)
- Convert PDF ↔ Word/Excel cơ bản — chấp nhận đây là phần khó nhất, không kỳ vọng hoàn hảo
- Office-lite riêng (xem /areas/office-suite-tool.md) — Excel trước (Univer Sheets),
  Word sau (WebView2 + contenteditable + docx.js/mammoth.js), PowerPoint cuối

### Không làm (loại trừ rõ ràng, để tránh phình to như Sumatra sau này)
- Không AI chat / AI assistant tích hợp
- Không cloud sync, không tài khoản
- Không chữ ký số, không form field nâng cao
- Không track changes / collaboration real-time
- Không macro/VBA tương đương

## 3. Kiến trúc đề xuất

### IDocumentEngine — học từ SumatraPDF EngineBase
Thiết kế 1 interface trừu tượng chung cho mọi định dạng, UI không biết bên dưới là gì:
```
interface IDocumentEngine
{
    int PageCount { get; }
    Bitmap RenderPage(int pageNo, float zoom, int rotation);
    string ExtractPageText(int pageNo);
    bool SaveFileAs(string path);
    DocumentProperties GetProperties();
    IEnumerable<PageElement> GetElements(int pageNo);

    // OCR là công dân hạng nhất của interface, không phải module rời gắn sau
    bool HasOcrText(int pageNo);
    void CacheOcrPageText(int pageNo, PageText text);
}
```
Lý do: Sumatra (`src/shared/EngineBase.h`) thiết kế y hệt — RenderPage/ExtractPageText/
GetFileData/SaveFileAs/GetElements là virtual method của 1 base class chung, và đặc biệt
OCR cache (`HasOcrText`, `CacheOcrPageText`, `OcrSourceText`) nằm thẳng trong EngineBase,
không phải add-on. Nhờ đó thêm format mới (XPS, CBZ...) sau này không cần sửa UI.

### Stack kỹ thuật
- UI khung: WinForms + Guna.UI2 (giữ nguyên style các tool khác)
- Render PDF: PDFium (qua wrapper, BSD-3-Clause, dùng thương mại thoải mái)
- Edit cấu trúc PDF: PDFsharp (MIT license, an toàn cho closed-source)
- OCR: Tesseract hoặc PaddleOCR (ONNX Runtime)
- Tiền xử lý ảnh scan: OpenCvSharp
- Convert phức tạp (nếu cần): cân nhắc LibreOffice headless làm backend

## 4. Bài học từ việc đọc source SumatraPDF (clone tại ./sumatrapdf-src, GPLv3)
- Kiến trúc Engine abstraction đúng như trên — nên copy ý tưởng sang C#.
- Repo hiện tại ~281MB (gồm MuPDF submodule) — bản thân Sumatra đã không còn nhỏ.
- Đã mọc thêm nhiều tính năng ngoài dự kiến ban đầu: MergePdf, AnnotEditToolbar,
  SignDocumentDialog, MeasurementToolbar, HexView, CommandPalette, ContentEdit,
  và bất ngờ nhất: AIChatPanel.cpp (~1200 dòng) + AIClaudeCode/AICodexBuild/AIGrokBuild
  — tức là ngay cả dự án biểu tượng cho "tối giản" cũng bị feature creep theo thời gian.
- Bài học: giữ vững phần "Không làm" ở mục 2 khi tool có người dùng và áp lực thêm tính năng tới.

## 5. Ghi chú định dạng (tham khảo)
- Sumatra built-in viewer (3.7+): .docx, .xlsx, .pptx, .hwpx (tự reflow)
- Sumatra external converter (cần Office/WPS cài sẵn): .doc, .wps, .ppt, .dps
- .docx (XML, OOXML) dễ parse hơn .doc (binary OLE cũ) rất nhiều — ưu tiên hỗ trợ .docx trước

## 6. Liên kết
- Office-lite (project riêng, dùng chung triết lý nhẹ): /areas/office-suite-tool.md (ghi chú memory)
- Source tham khảo: ./sumatrapdf-src (clone GPLv3, chỉ đọc để học kiến trúc — không copy code
  trực tiếp nếu muốn giữ license closed-source cho tool của mình)

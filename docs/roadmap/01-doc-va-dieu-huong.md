# Nhóm 1: Đọc & Điều hướng (Viewer & Reading UX)

Tập trung vào trải nghiệm đọc tài liệu dài, đối chiếu nhiều trang và thao tác nhanh bằng chuột/phím tắt trong **PDF-lite Tool**.

---

## 1. Chế độ cuộn liên tục (Continuous Scroll)
- **Mô tả:** Hiển thị các trang PDF nối tiếp nhau theo chiều dọc (có khoảng cách giữa các trang) để cuộn mượt từ trang đầu tới trang cuối như Word hoặc trình duyệt Edge/Chrome.
- **Lợi ích:** Đọc tài liệu dài liền mạch, không bị khựng khi chuyển qua lại giữa các trang.
- **Gợi ý triển khai:**
  - Dùng virtualized list / render lazy chỉ các trang đang nằm trong vùng nhìn + 1–2 trang đệm trên/dưới để tiết kiệm RAM.
  - Tự động đồng bộ trang đang xem (`_selectedPage`) và highlight thumbnail ở sidebar trái theo vị trí cuộn.

## 2. Xem 2 trang cạnh nhau (2-Page / Book View)
- **Mô tả:** Hiển thị 2 trang song song (ví dụ trang 1–2 hoặc chế độ bìa riêng trang 1, rồi 2–3, 4–5).
- **Lợi ích:** Tiện đối chiếu bảng biểu trải rộng 2 trang, đọc sách/tài liệu song ngữ hoặc kiểm tra bố cục trước khi in 2 mặt.
- **Gợi ý triển khai:** Thêm nút chuyển nhanh trên thanh trạng thái hoặc Ribbon (`1 trang` / `2 trang` / `Cuộn liên tục`).

## 3. Cây mục lục PDF (Outline / Bookmarks Tree)
- **Mô tả:** Đọc cấu trúc mục lục (Bookmarks) nhúng sẵn trong file PDF và hiển thị thành cây thư mục ở sidebar trái (chuyển đổi tab *Trang* / *Mục lục*).
- **Lợi ích:** Nhảy thẳng tới đúng chương, mục, phụ lục trong giáo trình, luật, hợp đồng hoặc tài liệu kỹ thuật hàng trăm trang.
- **Gợi ý triển khai:** PDFium (`PdfDocument.Bookmarks`) hỗ trợ đọc cây bookmark kèm trang đích; click vào mục nào sẽ nhảy tới đúng trang đó.

## 4. Đánh dấu trang cá nhân (Pin / Custom Bookmarks)
- **Mô tả:** Cho phép người dùng tự gắn cờ/đánh dấu những trang quan trọng kèm ghi chú ngắn (vd: *"Bảng giá"*, *"Chữ ký giám đốc"*).
- **Lợi ích:** Mở lại file sau vài ngày vẫn nhớ ngay các trang cần xem, kể cả với file scan không có mục lục sẵn.
- **Gợi ý triển khai:** Lưu danh sách trang đánh dấu theo hash/đường dẫn file trong `%AppData%\PdfLiteTool\bookmarks.json`.

## 5. Ô nhảy nhanh số trang (`Trang [ 3 ] / 12`)
- **Mô tả:** Biến nhãn số trang trên thanh trạng thái hoặc thanh công cụ thành ô nhập trực tiếp; gõ số trang rồi bấm `Enter` để nhảy tới ngay.
- **Lợi ích:** Nhanh hơn nhiều so với kéo thanh cuộn thumbnail khi file có 50–300 trang.
- **Gợi ý triển khai:** Cho phép bấm `Ctrl + G` để focus thẳng vào ô nhập số trang.

## 6. Vừa khít cả trang (Fit Page) & Marquee Zoom
- **Mô tả:**
  - **Fit Page:** Tự tính tỉ lệ zoom để nhìn trọn 100% một trang trong màn hình (kết hợp với *Vừa rộng* và *100%*).
  - **Marquee Zoom:** Giữ phím tắt (vd: `Alt` + kéo chuột) để khoanh một vùng nhỏ trên bản vẽ/bảng số liệu và phóng to đúng vùng đó.
- **Lợi ích:** Kiểm tra nhanh bố cục toàn trang hoặc soi chi tiết bản vẽ kỹ thuật/chữ nhỏ.

## 7. Chế độ trình chiếu / Đọc tập trung (Presentation / Focus Mode)
- **Mô tả:** Ẩn toàn bộ Ribbon, tab, sidebar và thanh trạng thái; chỉ hiện trang PDF trên nền tối, dùng phím mũi tên / `Space` / click chuột để chuyển trang.
- **Lợi ích:** Dùng để trình chiếu file PDF khi họp hoặc đọc tài liệu dài không bị phân tâm.
- **Gợi ý triển khai:** Mở rộng từ chế độ Toàn màn hình (`F11`) hiện có, thêm thanh mini nổi tự ẩn khi rê chuột xuống đáy.

## 8. Lịch sử điều hướng (Back / Forward `Alt + ←` / `Alt + →`)
- **Mô tả:** Ghi nhớ các trang vừa nhảy tới (khi click link nội bộ, mục lục hoặc kết quả tìm kiếm `Ctrl+F`) để quay lại đúng trang trước đó chỉ với 1 nút bấm.
- **Lợi ích:** Tra cứu chéo giữa phần nội dung và phần phụ lục/chú thích cuối tài liệu mà không bị lạc.

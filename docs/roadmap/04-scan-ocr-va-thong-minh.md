# Nhóm 4: Quét ảnh, OCR & Tự động hóa thông minh (Scan, OCR & Smart Tools)

Tập trung vào xử lý tài liệu giấy/ảnh scan chất lượng thấp và khai thác nội dung văn bản thông minh.

---

## 1. Nhận tài liệu trực tiếp từ máy Scan (WIA / TWAIN)
- **Mô tả:** Kết nối trực tiếp với máy scan hoặc máy in đa năng qua chuẩn Windows WIA để quét 1 tờ hoặc nhiều tờ (khay ADF) thành file PDF ngay trong app.
- **Lợi ích:** Không cần dùng phần mềm scan cồng kềnh của hãng; quét xong chỉnh sửa, xoay trang, nén và lưu ngay một chỗ.

## 2. Làm sạch & Căn thẳng trang scan (Deskew & Clean Scan)
- **Mô tả:** Dùng OpenCV (app đã tích hợp sẵn `OpenCvSharp`) để:
  - Tự phát hiện góc nghiêng và xoay thẳng trang bị quét lệch.
  - Tẩy nền xám/vàng, xóa bóng gáy sách, tăng độ tương phản chữ đen trên nền trắng sạch.
- **Lợi ích:** Tài liệu scan bằng điện thoại hoặc máy photocopy cũ in ra sẽ sắc nét, sạch đẹp và tiết kiệm mực đáng kể.

## 3. Tạo PDF tìm kiếm & bôi đen được chữ (Searchable PDF)
- **Mô tả:** Chạy Tesseract OCR trên file PDF scan rồi nhúng lớp văn bản ẩn (invisible text layer) khớp đúng tọa độ từng từ lên trên ảnh gốc.
- **Lợi ích:** File giữ nguyên 100% hình thức bản scan có dấu đỏ, nhưng có thể `Ctrl+F` tìm kiếm và bôi đen copy chữ như file PDF xuất từ Word.

## 4. Trích xuất bảng biểu PDF sang Excel chuẩn cột/dòng
- **Mô tả:** Phát hiện đường kẻ ngang/dọc của bảng bằng OpenCV hoặc phân tích tọa độ chữ từ PDFium để tái tạo chính xác từng ô, hàng, cột khi xuất `.xlsx`.
- **Lợi ích:** Giảm công sức nhập liệu lại các bảng báo cáo tài chính, danh sách, bảng điểm dạng PDF.

## 5. Tách mã QR / Mã vạch trên trang PDF (QR & Barcode Reader)
- **Mô tả:** Quét tự động mã QR hoặc Barcode trên hóa đơn điện tử, căn cước, vé, công văn để copy link hoặc thông tin bên trong.
- **Lợi ích:** Kiểm tra nhanh liên kết xác thực hóa đơn/văn bản mà không cần giơ điện thoại lên quét.

## 6. Đổi tên file thông minh theo nội dung (Smart Rename)
- **Mô tả:** Tự đọc tiêu đề lớn nhất hoặc dòng số hiệu văn bản/ngày tháng ở trang đầu tiên để gợi ý tên file chuẩn (vd: `2026-12-23_Chuong-trinh-ky-niem.pdf`).
- **Lợi ích:** Dọn dẹp nhanh các thư mục tải về toàn tên file kiểu `scan001.pdf`, `document(2).pdf`.

## 7. Dịch nhanh & Tóm tắt đoạn văn bản (Translate / Quick Summary)
- **Mô tả:** Chọn vùng chữ (hoặc text OCR) rồi bấm nút dịch nhanh Anh ↔ Việt hoặc tóm tắt ý chính (kết nối API tùy chọn hoặc bộ từ điển offline).
- **Lợi ích:** Đọc tài liệu tiếng Anh chuyên ngành nhanh hơn ngay trong ứng dụng.

# Nhóm 5: Bảo mật, Văn phòng & Xử lý hàng loạt (Batch & Office)

Tập trung vào năng suất xử lý số lượng lớn tài liệu, bảo mật thông tin nhạy cảm và tự động hóa quy trình văn phòng.

---

## 1. Xử lý hàng loạt theo thư mục (Batch Processing)
- **Mô tả:** Chọn cả thư mục (hoặc kéo thả 20–50 file cùng lúc) để chạy một chuỗi tác vụ tự động: Nén dung lượng, Đóng dấu `"BẢN SAO"`, Chèn Watermark, Đánh số trang, hoặc Chuyển đổi định dạng hàng loạt.
- **Lợi ích:** Tiết kiệm hàng giờ thao tác lặp đi lặp lại khi xử lý bộ hồ sơ lớn.
- **Gợi ý triển khai:** Dùng `BackgroundWorker` / `Task.Run` kèm thanh tiến trình, báo cáo chi tiết file nào thành công/lỗi và lưu log riêng.

## 2. Tìm & Che mờ tự động theo từ khóa/mẫu (Pattern Redaction)
- **Mô tả:** Nhập danh sách từ khóa hoặc chọn mẫu có sẵn (Số CCCD/CMND, Số điện thoại, Email, Số tài khoản ngân hàng) để tự động tìm và che mờ vĩnh viễn trên toàn bộ các trang.
- **Lợi ích:** Bảo vệ dữ liệu cá nhân (Nghị định 13/2023/NĐ-CP) trước khi công khai hoặc chia sẻ hồ sơ ra ngoài.

## 3. Làm sạch siêu dữ liệu ẩn (Sanitize & Metadata Cleaner)
- **Mô tả:** Quét và xóa triệt để thông tin ẩn bên trong PDF: tên tác giả, máy tính tạo file, phần mềm xuất, chú thích ẩn, JavaScript nhúng hoặc file đính kèm ẩn.
- **Lợi ích:** Tránh rò rỉ thông tin nội bộ khi gửi tài liệu cho đối tác bên ngoài.

## 4. So sánh khác biệt văn bản giữa 2 phiên bản PDF (Text Diff)
- **Mô tả:** Nâng cấp tính năng *So sánh* hiện có: tự đối chiếu nội dung chữ giữa bản cũ và bản mới, tô màu xanh phần mới thêm và màu đỏ phần bị sửa/xóa, kèm danh sách các điểm khác biệt.
- **Lợi ích:** Rà soát hợp đồng sửa đổi giữa 2 bên cực nhanh, không bị sót chữ nhỏ bị thay đổi ngầm.

## 5. Thư mục theo dõi tự động (Watch Folder / Auto-Convert)
- **Mô tả:** Cấu hình 1 thư mục nguồn và 1 thư mục đích; hễ thả file `.docx`, `.xlsx`, ảnh hoặc PDF vào thư mục nguồn là app tự động chuyển sang PDF / nén / đóng dấu rồi xuất ra thư mục đích.
- **Lợi ích:** Tạo quy trình tự động không cần chạm tay cho bộ phận văn thư/hành chính.

## 6. Đóng gói bộ hồ sơ có Mục lục tự động (Auto-TOC Portfolio)
- **Mô tả:** Chọn nhiều file (`.pdf`, `.docx`, ảnh), tự động chuyển đổi + gộp thành 1 file PDF duy nhất, đồng thời sinh **Trang Bìa Mục Lục** ở đầu liệt kê tên từng tài liệu kèm số trang bắt đầu và link bấm nhảy thẳng tới phần đó.
- **Lợi ích:** Tạo bộ hồ sơ năng lực, hồ sơ thầu hoặc tập tài liệu họp cực kỳ chuyên nghiệp.

## 7. Gắn / Tách tệp đính kèm trong PDF (PDF Attachments)
- **Mô tả:** Xem danh sách file gốc (`.docx`, `.xlsx`, `.xml` hóa đơn) được nhúng bên trong PDF, cho phép trích xuất ra ngoài hoặc nhúng thêm file gốc vào PDF để lưu trữ đồng bộ.
- **Lợi ích:** Lưu giữ cả bản PDF để xem/in lẫn file Word/Excel gốc để sửa sau này trong cùng 1 file duy nhất.

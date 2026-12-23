# Nhóm 2: Chú thích & Biên tập trực tiếp (Annotate & Edit)

Tập trung vào việc ghi chú, điền thông tin, vẽ ký hiệu và chỉnh sửa trực quan ngay trên bề mặt trang PDF.

---

## 1. Chèn chữ trực tiếp lên PDF (Add Text / Typewriter)
- **Mô tả:** Click vào bất kỳ vị trí nào trên trang PDF để gõ chữ trực tiếp; hỗ trợ chọn font, cỡ chữ, màu chữ, in đậm/nghiêng và kéo di chuyển vị trí.
- **Lợi ích:** Điền nhanh đơn từ, biểu mẫu scan, ghi ngày tháng hoặc bổ sung thông tin vào file PDF không có sẵn ô nhập.
- **Gợi ý triển khai:** Lưu đối tượng text theo tọa độ PDF point, khi Lưu sẽ vẽ thẳng vào trang qua `PdfSharp` (`XGraphics.DrawString`) với font hỗ trợ đầy đủ tiếng Việt Unicode.

## 2. Bút ký tay & Vẽ tự do (Freehand Pen / Signature Pad)
- **Mô tả:** Vẽ nét tự do bằng chuột/bút cảm ứng trực tiếp lên trang, hoặc mở khung ký tay riêng để ký mượt rồi lưu lại làm mẫu chữ ký dùng nhiều lần.
- **Lợi ích:** Ký nháy, ký duyệt tài liệu nhanh gọn mà không cần in ra ký tay rồi scan lại.
- **Gợi ý triển khai:** Làm mượt nét vẽ bằng đường cong Bézier / Catmull-Rom, hỗ trợ chọn độ dày nét và màu mực (xanh dương, đen, đỏ).

## 3. Vẽ hình khối & Ký hiệu đánh dấu (Shapes & Markup)
- **Mô tả:** Bộ công cụ vẽ khung chữ nhật, hình tròn/elip, mũi tên chỉ dẫn, đường thẳng, gạch chân (`Underline`) và gạch ngang (`Strikethrough`).
- **Lợi ích:** Rất hữu ích khi duyệt hợp đồng, góp ý bản thiết kế, khoanh vùng lỗi trên bản vẽ hoặc bài làm.
- **Gợi ý triển khai:** Hỗ trợ chỉnh màu viền, độ dày viền, độ trong suốt nền (fill opacity).

## 4. Ghi chú dán (Sticky Notes / Comments)
- **Mô tả:** Gắn icon ghi chú tại một điểm bất kỳ trên trang; rê chuột hoặc click vào để xem/sửa nội dung góp ý dài mà không che mất chữ gốc của tài liệu.
- **Lợi ích:** Phù hợp khi rà soát văn bản cần ghi nhiều nhận xét chi tiết cho người soạn thảo.
- **Gợi ý triển khai:** Hiển thị danh sách toàn bộ ghi chú của tài liệu ở sidebar phải để nhảy tới từng điểm cần sửa.

## 5. Hoàn tác & Làm lại (Undo / Redo `Ctrl+Z` / `Ctrl+Y`)
- **Mô tả:** Ghi lại lịch sử các thao tác biên tập (highlight, che mờ, chèn chữ, vẽ hình, xoay/xoá trang) để hoàn tác ngay khi thao tác nhầm.
- **Lợi ích:** Tạo cảm giác an toàn tuyệt đối khi chỉnh sửa tài liệu quan trọng.
- **Gợi ý triển khai:** Dùng mô hình Command Stack cho các thao tác chưa lưu (hoặc snapshot trang trước khi ghi đè).

## 6. Điền biểu mẫu PDF có sẵn (Fillable AcroForms)
- **Mô tả:** Tự nhận diện các trường nhập liệu chuẩn PDF (`TextField`, `CheckBox`, `RadioButton`, `ComboBox`) để người dùng nhập trực tiếp và lưu lại.
- **Lợi ích:** Xử lý mượt các biểu mẫu hành chính, hồ sơ thuế, đơn xin việc dạng PDF tương tác.

## 7. Gộp phẳng chú thích (Flatten Annotations)
- **Mô tả:** Chuyển toàn bộ chữ viết thêm, highlight, chữ ký, dấu đóng thành nội dung cố định không thể tách rời hay chỉnh sửa trên trang PDF.
- **Lợi ích:** Đảm bảo người nhận không thể xóa chữ ký, di chuyển dấu mộc hoặc gỡ phần che mờ thông tin nhạy cảm.

## 8. Sao chép vùng ảnh nhanh (Snapshot / Capture Area)
- **Mô tả:** Kéo chọn một vùng bất kỳ (biểu đồ, bảng, hình ảnh) trên trang PDF để copy thẳng vào Clipboard ở độ nét cao (300 DPI) hoặc lưu thành ảnh PNG.
- **Lợi ích:** Cắt nhanh một bảng số liệu hay sơ đồ từ PDF để dán vào Word, PowerPoint, Zalo/Email.

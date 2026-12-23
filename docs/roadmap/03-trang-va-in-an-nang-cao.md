# Nhóm 3: Xử lý Trang & In ấn nâng cao (Page & Print Pro)

Tập trung vào các thao tác tổ chức trang linh hoạt và tối ưu chi phí giấy mực, bố cục khi in ấn thực tế.

---

## 1. Gộp nhiều trang lên 1 tờ giấy (N-up: 2-in-1, 4-in-1, 6-in-1)
- **Mô tả:** Dàn 2, 4 hoặc 6 trang PDF nhỏ gọn vào cùng 1 mặt giấy (có tùy chọn vẽ đường viền ngăn cách và thứ tự ngang/dọc).
- **Lợi ích:** Tiết kiệm 50–75% giấy khi in tài liệu tham khảo, slide bài giảng hoặc bản nháp kiểm tra.
- **Gợi ý triển khai:** Tích hợp trực tiếp vào `ModernPrintDialog` và thêm tùy chọn xuất ra file PDF mới dạng N-up.

## 2. In đóng quyển (Booklet Printing)
- **Mô tả:** Tự động sắp xếp lại thứ tự trang theo chuẩn đóng gáy (vd: tài liệu 8 trang -> tờ 1: `8 | 1` mặt trước, `2 | 7` mặt sau) để in 2 mặt xong gấp đôi lại thành cuốn sách/tờ rơi.
- **Lợi ích:** Làm sổ tay hội nghị, chương trình đại hội, tài liệu phát tay chuyên nghiệp chỉ với máy in A4 thông thường.

## 3. Chèn Header & Footer chuyên nghiệp
- **Mô tả:** Thêm tiêu đề đầu trang / chân trang tùy biến (trái, giữa, phải) với các biến tự động như `{TenFile}`, `{Ngay}`, `{Trang}/{TongTrang}`.
- **Lợi ích:** Đóng bộ văn bản hành chính, phụ lục hồ sơ thầu hoặc tài liệu nội bộ nhanh chóng.

## 4. Chèn nhanh trang từ file khác tại vị trí đang xem (Insert PDF Here)
- **Mô tả:** Click chuột phải vào thumbnail trang (hoặc nút trên Ribbon) để chèn 1 file PDF khác hoặc ảnh vào *trước* hoặc *sau* trang hiện tại.
- **Lợi ích:** Không cần mở hộp thoại Gộp PDF riêng khi chỉ muốn bổ sung 1–2 tờ phụ lục vào giữa tài liệu.

## 5. Chia đôi 1 trang thành 2 trang (Split Half / Poster)
- **Mô tả:** Cắt đôi mỗi trang theo chiều dọc hoặc chiều ngang (ví dụ: sách scan chụp 2 trang trên 1 ảnh ngang -> tách thành 2 trang A4 dọc riêng biệt).
- **Lợi ích:** Đọc và in sách scan, báo cáo khổ A3 thành khổ A4 cực kỳ gọn gàng.

## 6. Tách PDF theo Dung lượng tối đa hoặc theo Mục lục
- **Mô tả:**
  - **Theo dung lượng:** Tự động chia file PDF lớn thành nhiều phần nhỏ sao cho mỗi phần dưới ngưỡng (vd: `< 5 MB`, `< 10 MB`).
  - **Theo mục lục:** Tự tách mỗi chương/mục trong Bookmark thành 1 file PDF đặt tên theo tiêu đề chương.
- **Lợi ích:** Giải quyết bài toán nộp hồ sơ lên cổng dịch vụ công hoặc gửi email bị giới hạn dung lượng file đính kèm.

## 7. Lưu cấu hình In thành Preset (Print Profiles)
- **Mô tả:** Lưu lại các bộ thiết lập hay dùng trong `ModernPrintDialog` (vd: *"A4 - 2 mặt - Đen trắng"*, *"A4 - 1 mặt - Ngang - Màu"*) để chọn 1 click là in ngay.
- **Lợi ích:** Tránh phải chỉnh lại từng mục mỗi khi mở file mới.

## 8. Cân bằng kích thước & Căn lề đồng bộ (Uniform Margins)
- **Mô tả:** Ngoài *Chuẩn hoá A4*, thêm tùy chọn canh lề đồng đều (trên/dưới/trái/phải) hoặc tự động bù lề đóng gáy (Gutter Margin) cho trang chẵn/lẻ.
- **Lợi ích:** Khi đóng quyển hoặc bấm ghim lề trái không bị mất chữ ở phần gáy.

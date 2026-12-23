# PDF-lite Tool — Licensing Service

Cloudflare Worker (free tier) tự động hoá bán License Key PRO:
khách chuyển khoản → SePay báo webhook → Worker sinh key (ký bằng đúng
private key mà app dùng để xác thực) → gửi email qua Resend.

## Kiến trúc

```
Khách hàng (trang /mua-pro trên WordPress)
   │ 1. nhập email, bấm Mua PRO
   ▼
POST /api/orders ──────────────► Worker tạo mã đơn hàng (vd PDFA1B2C3),
                                  lưu KV, trả về QR VietQR
   │
   │ 2. khách quét QR, chuyển khoản (nội dung CK chứa mã đơn hàng)
   ▼
SePay phát hiện giao dịch ─────► POST /api/sepay-webhook
                                  Worker: khớp mã đơn hàng, kiểm tra số tiền,
                                  sinh License Key (RSA-SHA256, cùng private
                                  key app dùng), lưu KV, gửi email qua Resend
   │
   │ 3. trang /mua-pro poll GET /api/orders/:id mỗi 3s
   ▼
Hiện License Key ngay trên trang + khách cũng nhận được qua email
```

## Cài đặt lần đầu

### 1. Cài wrangler (CLI Cloudflare)

```powershell
cd licensing-service
npm install
npx wrangler login
```

### 2. Tạo KV namespace lưu đơn hàng

```powershell
npx wrangler kv namespace create ORDERS_KV
```

Lệnh trên in ra 1 `id`. Dán `id` đó vào `wrangler.toml`, mục `[[kv_namespaces]]`,
thay cho `REPLACE_WITH_KV_NAMESPACE_ID`.

### 3. Set 3 secret (KHÔNG commit các giá trị này vào git)

**Private key ký license** — file PEM đã được convert sẵn tại:
`<scratchpad>/keyconv/pdflite_private_key_pkcs8.pem` (đường dẫn đầy đủ đã
báo trong chat lúc convert). Đây là đúng cặp khoá app đang dùng để xác thực
(`PublicKeyXml` trong `LicenseManager.cs`), nên key sinh ra từ Worker sẽ hợp
lệ với app hiện tại, không cần đổi gì bên C#.

```powershell
npx wrangler secret put PDFLITE_PRIVATE_KEY_PEM
```
(Lệnh sẽ nhắc bạn dán nội dung — mở file PEM, copy toàn bộ, dán vào, Enter.
Sau khi set xong, **xoá file PEM đó khỏi máy** để không lưu secret dạng
plaintext lâu dài.)

**Resend API key** (lấy trong dashboard Resend, mục API Keys):
```powershell
npx wrangler secret put RESEND_API_KEY
```

**SePay webhook secret** (tự đặt 1 chuỗi ngẫu nhiên, dùng để xác thực webhook
từ SePay gọi vào Worker — xem bước 5):
```powershell
npx wrangler secret put SEPAY_WEBHOOK_SECRET
```

### 4. Deploy Worker

```powershell
npx wrangler deploy
```

Wrangler sẽ in ra URL dạng `https://pdflite-licensing.<subdomain>.workers.dev`.
Copy URL này.

### 5. Cấu hình webhook trên SePay

Vào dashboard SePay → Cấu hình Webhook:
- URL: `https://pdflite-licensing.<subdomain>.workers.dev/api/sepay-webhook`
- Header xác thực: `Authorization: Apikey <giá trị bạn đã đặt ở SEPAY_WEBHOOK_SECRET>`
- Tài khoản nhận: VietinBank, số TK `0397474464` (đã khớp với `wrangler.toml`)

### 6. Verify domain gửi email trên Resend

Vào Resend dashboard → Domains → thêm `nguyenthanhdev.com`, làm theo hướng
dẫn thêm bản ghi DNS (SPF/DKIM) do Resend cung cấp. Sau khi domain hiện
"Verified", email gửi từ `pro@nguyenthanhdev.com` (đã cấu hình trong
`wrangler.toml`, biến `RESEND_FROM_EMAIL`) mới gửi được — nếu muốn đổi địa
chỉ gửi, sửa biến đó rồi `wrangler deploy` lại.

### 7. Dán trang /mua-pro vào WordPress

Mở `wordpress-snippet.html`, sửa dòng `WORKER_URL` thành URL Worker thật ở
bước 4 (hoặc domain riêng nếu bạn gắn custom route cho Worker). Vào
WordPress → Pages → Add New → slug đặt là `mua-pro` → thêm block
"Custom HTML" → dán toàn bộ nội dung file vào → Publish.

## Kiểm tra thử

1. Mở trang `/mua-pro`, nhập 1 email thật của bạn, bấm Mua PRO.
2. Chuyển khoản đúng số tiền + đúng nội dung (mã đơn hàng) vào tài khoản
   VietinBank đã cấu hình.
3. Trong vài giây, SePay gọi webhook, Worker sinh key, trang tự hiện key,
   đồng thời có email gửi tới.
4. Dán key vào app PDF-lite Tool (bản Commercial), bấm Kích hoạt PRO —
   phải báo thành công, vì cùng cặp khoá RSA với app.

## Chi phí

Toàn bộ chạy trên free tier: Cloudflare Workers (100.000 request/ngày),
Workers KV (free tier đủ dùng cho vài trăm đơn/ngày), Resend (100
email/ngày). SePay có gói miễn phí giới hạn số giao dịch/tháng — kiểm tra
lại hạn mức hiện tại trên dashboard SePay nếu lượng đơn tăng cao.

## Bảo trì / thay đổi giá

Sửa `PRICE_VND` trong `wrangler.toml`, chạy `npx wrangler deploy` lại.
Không cần đổi gì ở app C# hay trang WordPress (trang luôn hiển thị giá cố
định `199.000đ` trong HTML — nếu đổi giá, nhớ sửa luôn dòng hiển thị trong
`wordpress-snippet.html` cho khớp).

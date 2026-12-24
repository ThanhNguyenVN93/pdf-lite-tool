// PDF-lite Tool — Licensing service (Cloudflare Worker, free tier)
// Routes:
//   POST /api/orders            { email } -> { orderId, amount, qrUrl }
//   GET  /api/orders/:id        -> { status, licenseKey? }
//   POST /api/sepay-webhook     (called by SePay) -> matches transfer content to an order, issues the key
//   POST /api/activate          { key, deviceId } -> enforces a max-devices-per-key limit

function corsHeaders(env) {
  return {
    "Access-Control-Allow-Origin": env.ALLOWED_ORIGIN,
    "Access-Control-Allow-Methods": "GET,POST,OPTIONS",
    "Access-Control-Allow-Headers": "Content-Type",
  };
}

function json(data, status, env) {
  return new Response(JSON.stringify(data), {
    status,
    headers: { "Content-Type": "application/json", ...corsHeaders(env) },
  });
}

const DEFAULT_PRODUCT_ID = "pdflite";

function getProducts(env) {
  return JSON.parse(env.PRODUCTS_JSON);
}

function getProduct(env, productId) {
  const products = getProducts(env);
  return products[productId] || null;
}

function privateKeySecretName(productId) {
  return `${productId.toUpperCase()}_PRIVATE_KEY_PEM`;
}

// "ORD" prefix is just the order-code scheme shared by every product (matched
// back out of the bank-transfer content in handleSepayWebhook); it's unrelated
// to a product's own license-key prefix (e.g. "PDFLITE-PRO-").
function makeOrderId() {
  const rand = crypto.randomUUID().replace(/-/g, "").slice(0, 6).toUpperCase();
  return `ORD${rand}`;
}

function bytesToBase64(bytes) {
  let binary = "";
  const chunkSize = 0x8000;
  for (let i = 0; i < bytes.length; i += chunkSize) {
    binary += String.fromCharCode(...bytes.subarray(i, i + chunkSize));
  }
  return btoa(binary);
}

function pemToArrayBuffer(pem) {
  const b64 = pem
    .replace(/-----BEGIN (PRIVATE|PUBLIC) KEY-----/, "")
    .replace(/-----END (PRIVATE|PUBLIC) KEY-----/, "")
    .replace(/\s+/g, "");
  const binary = atob(b64);
  const bytes = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
  return bytes.buffer;
}

async function importPrivateKey(pem) {
  const keyData = pemToArrayBuffer(pem);
  return crypto.subtle.importKey(
    "pkcs8",
    keyData,
    { name: "RSASSA-PKCS1-v1_5", hash: "SHA-256" },
    false,
    ["sign"],
  );
}

async function importPublicKey(pem) {
  const keyData = pemToArrayBuffer(pem);
  return crypto.subtle.importKey(
    "spki",
    keyData,
    { name: "RSASSA-PKCS1-v1_5", hash: "SHA-256" },
    false,
    ["verify"],
  );
}

function base64ToBytes(b64) {
  const binary = atob(b64);
  const bytes = new Uint8Array(binary.length);
  for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
  return bytes;
}

// Verifies a <PREFIX>-... key's signature against the matching product's public key.
// The product is identified by which configured keyPrefix the key starts with, so
// callers (older app builds included) don't need to pass a separate productId.
// Mirrors LicenseManager.VerifyKeyString on the C# side (signature + expiry only;
// device-limit enforcement lives only here on the server).
async function verifyLicenseKey(keyString, env) {
  const trimmed = keyString.trim();
  const products = getProducts(env);
  const match = Object.values(products).find((p) =>
    trimmed.toUpperCase().startsWith(p.keyPrefix.toUpperCase()),
  );
  if (!match) return { ok: false, error: "Không nhận diện được loại license key này" };

  const cleaned = trimmed.slice(match.keyPrefix.length);
  const parts = cleaned.split(".");
  if (parts.length !== 2) return { ok: false, error: "Định dạng key không hợp lệ" };

  const payloadBytes = base64ToBytes(parts[0]);
  const sigBytes = base64ToBytes(parts[1]);

  const pubKey = await importPublicKey(match.publicKeyPem);
  const valid = await crypto.subtle.verify(
    { name: "RSASSA-PKCS1-v1_5" },
    pubKey,
    sigBytes,
    payloadBytes,
  );
  if (!valid) return { ok: false, error: "Chữ ký key không hợp lệ" };

  let payload;
  try {
    payload = JSON.parse(new TextDecoder().decode(payloadBytes));
  } catch {
    return { ok: false, error: "Dữ liệu key bị hỏng" };
  }
  if (!payload || !payload.Customer) return { ok: false, error: "Dữ liệu key bị hỏng" };

  return { ok: true, payload };
}

async function sha256Hex(text) {
  const bytes = new TextEncoder().encode(text);
  const digest = await crypto.subtle.digest("SHA-256", bytes);
  return [...new Uint8Array(digest)].map((b) => b.toString(16).padStart(2, "0")).join("");
}

// Payload field order and format MUST byte-match LicenseManager.LicensePayload's
// System.Text.Json serialization in the C# app (Customer, IssuedAt, ExpiresAt; no
// spaces), since the RSA signature is computed over these exact bytes. Keep the
// "Customer" value to plain ASCII (letters/digits/@/./_/- and space) so JSON escaping
// never diverges between .NET's default encoder and JS's JSON.stringify.
function safeCustomerName(raw) {
  return raw.replace(/[^\x20-\x7E]/g, "").slice(0, 120).trim() || "Khach hang";
}

async function generateLicenseKey(customer, env, productId, product) {
  const payload = {
    Customer: safeCustomerName(customer),
    IssuedAt: new Date().toISOString().slice(0, 10),
    ExpiresAt: "LIFETIME",
  };
  const json = JSON.stringify(payload);
  const payloadBytes = new TextEncoder().encode(json);

  const key = await importPrivateKey(env[privateKeySecretName(productId)]);
  const sigBuffer = await crypto.subtle.sign({ name: "RSASSA-PKCS1-v1_5" }, key, payloadBytes);

  return `${product.keyPrefix}${bytesToBase64(payloadBytes)}.${bytesToBase64(new Uint8Array(sigBuffer))}`;
}

async function sendLicenseEmail(toEmail, licenseKey, env, product) {
  const html = `
    <p>Cảm ơn bạn đã mua <b>${product.name}</b> (vĩnh viễn)!</p>
    <p>License Key của bạn:</p>
    <pre style="background:#f4f4f4;padding:12px;border-radius:6px;white-space:pre-wrap;word-break:break-all;">${licenseKey}</pre>
    <p>Cách kích hoạt: mở ứng dụng → bấm vào bất kỳ tính năng PRO nào → dán key vào ô "Nhập License Key" → bấm "Kích hoạt PRO".</p>
    <p>Giữ email này để dùng lại key khi cần cài lại máy.</p>
  `;
  const res = await fetch("https://api.resend.com/emails", {
    method: "POST",
    headers: {
      Authorization: `Bearer ${env.RESEND_API_KEY}`,
      "Content-Type": "application/json",
    },
    body: JSON.stringify({
      from: env.RESEND_FROM_EMAIL,
      to: toEmail,
      subject: `License Key ${product.name} của bạn`,
      html,
    }),
  });
  if (!res.ok) {
    console.error("Resend send failed", res.status, await res.text());
  }
}

function buildQrUrl(orderId, amount, env) {
  // VietinBank qua SePay yêu cầu nội dung chuyển khoản phải bắt đầu bằng "SEVQR"
  // để SePay nhận được báo biến động số dư, nếu không webhook sẽ không bao giờ bắn.
  const params = new URLSearchParams({
    amount: String(amount),
    addInfo: `SEVQR ${orderId}`,
    accountName: env.BANK_ACCOUNT_NAME,
  });
  return `https://img.vietqr.io/image/${env.BANK_BIN}-${env.BANK_ACCOUNT_NO}-compact2.png?${params.toString()}`;
}

async function handleCreateOrder(request, env) {
  let body;
  try {
    body = await request.json();
  } catch {
    return json({ error: "Invalid JSON" }, 400, env);
  }
  const email = (body.email || "").trim();
  if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email)) {
    return json({ error: "Email không hợp lệ" }, 400, env);
  }

  const productId = (body.product || DEFAULT_PRODUCT_ID).trim();
  const product = getProduct(env, productId);
  if (!product) {
    return json({ error: "Sản phẩm không hợp lệ" }, 400, env);
  }

  const orderId = makeOrderId();
  const amount = Number(product.priceVnd);
  const order = { email, product: productId, amount, status: "pending", createdAt: new Date().toISOString() };

  // Pending orders expire after 24h if never paid, to keep KV tidy.
  await env.ORDERS_KV.put(`order:${orderId}`, JSON.stringify(order), { expirationTtl: 86400 });

  return json({ orderId, amount, qrUrl: buildQrUrl(orderId, amount, env) }, 200, env);
}

async function handleGetOrder(orderId, env) {
  const raw = await env.ORDERS_KV.get(`order:${orderId}`);
  if (!raw) return json({ error: "Không tìm thấy đơn hàng" }, 404, env);
  const order = JSON.parse(raw);
  return json({ status: order.status, licenseKey: order.licenseKey || null }, 200, env);
}

async function handleSepayWebhook(request, env) {
  const auth = request.headers.get("Authorization") || "";
  if (auth !== `Apikey ${env.SEPAY_WEBHOOK_SECRET}`) {
    return json({ error: "Unauthorized" }, 401, env);
  }

  let body;
  try {
    body = await request.json();
  } catch {
    return json({ error: "Invalid JSON" }, 400, env);
  }

  // SePay payload fields: transferType ("in"/"out"), transferAmount, content/description.
  if (body.transferType !== "in") return json({ ok: true, skipped: "not an inbound transfer" }, 200, env);

  const content = `${body.content || ""} ${body.description || ""}`.toUpperCase();
  // Accept both the new "ORD" order-code prefix and the old "PDF" one, so any
  // order already in flight when this deployed still gets matched correctly.
  const match = content.match(/(?:ORD|PDF)[0-9A-F]{6}/);
  if (!match) return json({ ok: true, skipped: "no order code found" }, 200, env);

  const orderId = match[0];
  const raw = await env.ORDERS_KV.get(`order:${orderId}`);
  if (!raw) return json({ ok: true, skipped: "order not found" }, 200, env);

  const order = JSON.parse(raw);
  if (order.status === "completed") return json({ ok: true, skipped: "already completed" }, 200, env);

  const transferAmount = Number(body.transferAmount || 0);
  if (transferAmount < order.amount) {
    return json({ ok: true, skipped: "amount too low", expected: order.amount, got: transferAmount }, 200, env);
  }

  // Orders created before multi-product support have no "product" field.
  const productId = order.product || DEFAULT_PRODUCT_ID;
  const product = getProduct(env, productId);
  if (!product) return json({ ok: false, error: `Unknown product "${productId}" on order` }, 500, env);

  const licenseKey = await generateLicenseKey(order.email, env, productId, product);
  order.status = "completed";
  order.licenseKey = licenseKey;
  order.completedAt = new Date().toISOString();

  // No TTL now: keep the completed order (and its key) around for support/lookups.
  await env.ORDERS_KV.put(`order:${orderId}`, JSON.stringify(order));

  await sendLicenseEmail(order.email, licenseKey, env, product);

  return json({ ok: true, orderId }, 200, env);
}

const MAX_DEVICES_PER_KEY = 2;

async function handleActivate(request, env) {
  let body;
  try {
    body = await request.json();
  } catch {
    return json({ ok: false, error: "Invalid JSON" }, 400, env);
  }

  const keyString = (body.key || "").trim();
  const deviceId = (body.deviceId || "").trim();
  if (!keyString || !deviceId) {
    return json({ ok: false, error: "Thiếu key hoặc deviceId" }, 400, env);
  }

  const verified = await verifyLicenseKey(keyString, env);
  if (!verified.ok) {
    return json({ ok: false, error: verified.error }, 400, env);
  }

  const licenseId = await sha256Hex(keyString);
  const kvKey = `license-devices:${licenseId}`;
  const raw = await env.ORDERS_KV.get(kvKey);
  const record = raw ? JSON.parse(raw) : { devices: [] };

  if (!record.devices.includes(deviceId)) {
    if (record.devices.length >= MAX_DEVICES_PER_KEY) {
      return json({
        ok: false,
        error: `License này đã được kích hoạt trên ${MAX_DEVICES_PER_KEY} thiết bị tối đa. Liên hệ hỗ trợ để chuyển máy.`,
      }, 403, env);
    }
    record.devices.push(deviceId);
    await env.ORDERS_KV.put(kvKey, JSON.stringify(record));
  }

  return json({ ok: true, customer: verified.payload.Customer }, 200, env);
}

// ALLOWED_ORIGIN can hold a comma-separated list (e.g. during the temporary
// landing-page mirror while the main domain is down); reflect whichever of
// those matches the caller's Origin, falling back to the first entry.
function resolveEnvForRequest(request, env) {
  const allowed = (env.ALLOWED_ORIGIN || "").split(",").map((s) => s.trim()).filter(Boolean);
  const origin = request.headers.get("Origin") || "";
  const resolvedOrigin = allowed.includes(origin) ? origin : allowed[0] || "";
  return { ...env, ALLOWED_ORIGIN: resolvedOrigin };
}

export default {
  async fetch(request, rawEnv) {
    const env = resolveEnvForRequest(request, rawEnv);
    const url = new URL(request.url);

    if (request.method === "OPTIONS") {
      return new Response(null, { headers: corsHeaders(env) });
    }

    if (url.pathname === "/api/orders" && request.method === "POST") {
      return handleCreateOrder(request, env);
    }

    const orderMatch = url.pathname.match(/^\/api\/orders\/([A-Z0-9]+)$/i);
    if (orderMatch && request.method === "GET") {
      return handleGetOrder(orderMatch[1].toUpperCase(), env);
    }

    if (url.pathname === "/api/sepay-webhook" && request.method === "POST") {
      return handleSepayWebhook(request, env);
    }

    if (url.pathname === "/api/activate" && request.method === "POST") {
      return handleActivate(request, env);
    }

    return json({ error: "Not found" }, 404, env);
  },
};

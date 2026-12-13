// Origin công khai của cổng khi web chạy sau gateway (task T2.13f, báo cáo V2 lần 4 mục L11).
//
// Next 14 dựng `req.url`/`req.nextUrl` từ hostname và cổng mà máy chủ Next lắng nghe (ví dụ
// `http://localhost:3000` hay `http://0.0.0.0:3000` ở bản standalone), không từ header Host. Sau gateway, chuyển
// hướng dựng bằng `new URL(path, req.url)` sẽ trỏ về địa chỉ nội bộ đó. Hàm ở đây lấy origin trình duyệt thực sự
// gọi tới từ `X-Forwarded-Proto`/`X-Forwarded-Host` (gateway đặt; Next tự điền từ Host khi không có) rồi `Host`,
// sai dạng thì về origin của `req.nextUrl`. Chạy được ở middleware (Edge) và route handler.

/** Phần của NextRequest mà các hàm dưới cần; khai riêng để kiểm thử không phải dựng NextRequest. */
export interface OriginSource {
  headers: Headers;
  nextUrl: Pick<URL, "protocol" | "host" | "origin">;
}

// Tên máy hoặc IPv4, IPv6 trong ngoặc vuông, cổng tuỳ chọn. Không nhận `/`, `@`, khoảng trắng.
const HOST_PATTERN = /^(?:[A-Za-z0-9](?:[A-Za-z0-9.-]*[A-Za-z0-9])?|\[[0-9A-Fa-f:.]+\])(?::\d{1,5})?$/;

/** Giá trị đầu của header nhiều giá trị (`a, b` → `a`); rỗng thì null. */
function firstValue(value: string | null): string | null {
  const v = value?.split(",")[0]?.trim();
  return v ? v : null;
}

function forwardedProto(source: OriginSource): "http:" | "https:" {
  const proto = firstValue(source.headers.get("x-forwarded-proto"))?.toLowerCase();
  if (proto === "https" || proto === "http") return `${proto}:`;
  return source.nextUrl.protocol === "https:" ? "https:" : "http:";
}

/** Host (kèm cổng nếu có) mà trình duyệt gọi tới. */
export function publicHost(source: OriginSource): string {
  for (const candidate of [firstValue(source.headers.get("x-forwarded-host")), firstValue(source.headers.get("host"))]) {
    if (candidate && HOST_PATTERN.test(candidate)) return candidate.toLowerCase();
  }
  return source.nextUrl.host;
}

/** Origin công khai, ví dụ `https://san.cantho.gov.vn`. */
export function publicOrigin(source: OriginSource): string {
  const origin = `${forwardedProto(source)}//${publicHost(source)}`;
  try {
    return new URL(origin).origin;
  } catch {
    return source.nextUrl.origin;
  }
}

/** URL tuyệt đối trên origin công khai cho một đường dẫn nội bộ (bắt đầu bằng `/`). */
export function publicUrl(source: OriginSource, path: string): URL {
  return new URL(path, publicOrigin(source));
}

/** Cookie phiên đặt cờ Secure khi trình duyệt gọi bằng https (kể cả khi gateway kết thúc TLS). */
export function isSecureRequest(source: OriginSource): boolean {
  return forwardedProto(source) === "https:";
}

/**
 * Yêu cầu có cùng nguồn với cổng không (chặn login CSRF): header `Origin` phải có và trỏ đúng host trình duyệt đã gọi
 * tới. So host thay vì cả origin vì gateway kết thúc TLS có thể không chuyển `X-Forwarded-Proto`; trang khác nguồn
 * không tự đặt được `Origin`, `Host` hay `X-Forwarded-Host` trong trình duyệt.
 */
export function isSameOriginRequest(source: OriginSource): boolean {
  const origin = source.headers.get("origin");
  if (!origin) return false;
  let parsed: URL;
  try {
    parsed = new URL(origin);
  } catch {
    return false;
  }
  if (parsed.protocol !== "http:" && parsed.protocol !== "https:") return false;
  return parsed.host === publicHost(source);
}

import type { Portal } from "@/lib/env";

/**
 * Địa chỉ lối vào cổng quản trị trên trang đăng nhập công dân (Login.dc.html: "Cán bộ nghiệp vụ đăng
 * nhập tại cổng quản trị nội bộ").
 *
 * Cổng quản trị không có mặt trên ingress công khai (docs/02 mục 2.1), nên ở bản build citizen-web
 * đường tương đối "/admin" là 404. Khi đó lấy origin cổng quản trị từ ADMIN_PORTAL_URL (đọc lúc chạy);
 * biến chưa đặt hoặc không phải URL http(s) tuyệt đối thì trả null để ẩn liên kết.
 * Máy phát triển (một tiến trình phục vụ cả hai vùng) dùng "/admin" cùng origin khi chưa đặt biến.
 */
export function adminPortalHref(portal: Portal, configuredUrl: string | undefined): string | null {
  const raw = configuredUrl?.trim();
  if (raw) {
    try {
      const url = new URL(raw);
      if (url.protocol === "https:" || url.protocol === "http:") return url.toString();
    } catch {
      // URL sai cú pháp: coi như chưa đặt.
    }
  }
  return portal === "all" ? "/admin" : null;
}

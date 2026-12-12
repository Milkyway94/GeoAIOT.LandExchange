export type Portal = "citizen" | "admin" | "all";

/** Đơn vị triển khai: citizen-web, admin-web, hoặc cả hai trên máy phát triển. */
export function currentPortal(): Portal {
  const p = process.env.NEXT_PUBLIC_PORTAL;
  return p === "citizen" || p === "admin" ? p : "all";
}

/** MSW chỉ bật khi đặt rõ NEXT_PUBLIC_API_MOCKING=enabled (dev, kiểm thử, chụp ảnh). */
export function isMockingEnabled(): boolean {
  return process.env.NEXT_PUBLIC_API_MOCKING === "enabled";
}

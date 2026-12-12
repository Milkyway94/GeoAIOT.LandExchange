"use client";

import { useOfficer } from "@/layout/useOfficer";

/**
 * Mã quyền của cán bộ đang đăng nhập, đọc từ GET /admin/me (không từ token, D-08).
 * Chỉ dùng để ẩn hoặc vô hiệu thao tác trên giao diện; quyền thực thi ở backend (8.6 F7).
 */
export function useCan(): (permission: string) => boolean {
  const officer = useOfficer();
  const perms = officer.data?.permissions ?? [];
  return (permission: string) => perms.includes(permission);
}

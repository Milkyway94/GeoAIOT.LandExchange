"use client";

import { LogOut } from "lucide-react";
import { useState } from "react";
import { logoutOfficer } from "./session";

/**
 * Nút "Đăng xuất" ở khối người dùng cuối thanh dọc cổng quản trị (cạnh nút đổi giao diện).
 * Artboard quản trị (AdminDashboard.dc.html, OfficerSessions.dc.html) không vẽ nút này; đặt ở
 * khối người dùng vì đó là nơi duy nhất trên khung gắn với tài khoản đang đăng nhập, dùng biểu
 * tượng đăng xuất và màu --err như nút đăng xuất của artboard (OfficerSessions, M-Account).
 */
export function OfficerLogoutButton() {
  const [busy, setBusy] = useState(false);
  async function handleClick(): Promise<void> {
    if (busy) return;
    setBusy(true);
    await logoutOfficer();
  }
  return (
    <button
      type="button"
      className="tg tg--sm a-logout"
      onClick={() => void handleClick()}
      disabled={busy}
      aria-busy={busy}
      aria-label="Đăng xuất"
      title="Đăng xuất"
    >
      <LogOut size={14} aria-hidden="true" />
    </button>
  );
}

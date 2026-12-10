"use client";

import { FileText, House, MapPinned, Search, UserRound, type LucideIcon } from "lucide-react";
import Link from "next/link";
import { usePathname } from "next/navigation";
import { CITIZEN_TABS, isActive } from "./routes";

const ICONS: Record<string, LucideIcon> = {
  "/": House,
  "/tra-cuu": Search,
  "/thua-dat-cua-toi": MapPinned,
  "/tong-quan": FileText,
  "/tai-khoan": UserRound,
};

/** Thanh tab dưới 5 tab trên điện thoại (8.5, M-Main.dc.html). Vùng chạm tối thiểu 44px (8.8). */
export function CitizenTabBar() {
  const pathname = usePathname();
  return (
    <nav className="c-tabbar" aria-label="Điều hướng nhanh">
      {CITIZEN_TABS.map((t) => {
        const Icon = ICONS[t.href] ?? House;
        const active = isActive(pathname, t.href);
        return (
          <Link
            key={t.href}
            href={t.href}
            className={active ? "tab on" : "tab"}
            aria-current={active ? "page" : undefined}
          >
            <span className="tabi">
              <Icon size={20} strokeWidth={2} aria-hidden="true" />
            </span>
            <span>{t.label}</span>
          </Link>
        );
      })}
    </nav>
  );
}

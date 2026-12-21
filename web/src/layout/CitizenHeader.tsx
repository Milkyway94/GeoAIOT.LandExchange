"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { ThemeToggle } from "@/design";
import { AccountSlot } from "@/features/citizen/session/AccountSlot";
import { localityText } from "@/lib/locality";
import { BrandMark } from "./BrandMark";
import { CITIZEN_NAV, isActive } from "./routes";

/** Thanh đầu trang cổng công dân theo Main.dc.html: cao 60px, nav 7 mục, nút đăng nhập. */
export function CitizenHeader() {
  const pathname = usePathname();
  const t = localityText();
  return (
    <header className="c-header">
      <Link href="/" className="c-brand" aria-label={`${t.siteName} — Trang chủ`}>
        <BrandMark />
        <span className="c-brand__text">
          <span className="c-brand__kicker">Sàn giao dịch</span>
          <span className="c-brand__name">{t.locality ? `Đất đai ${t.locality}` : "Sàn giao dịch đất đai"}</span>
        </span>
      </Link>
      <nav className="c-nav" aria-label="Điều hướng chính">
        {CITIZEN_NAV.map((item) => {
          const active = isActive(pathname, item.href);
          return (
            <Link
              key={item.href}
              href={item.href}
              className={active ? "c-nav__link c-nav__link--on" : "c-nav__link"}
              aria-current={active ? "page" : undefined}
            >
              {item.label}
            </Link>
          );
        })}
      </nav>
      <div className="c-header__actions">
        <ThemeToggle />
        {/* Công dân chỉ đăng nhập bằng VNeID (CLAUDE.md ràng buộc 4, D-08). Đã đăng nhập thì hiện khối người dùng (T2.8). */}
        <AccountSlot />
      </div>
    </header>
  );
}

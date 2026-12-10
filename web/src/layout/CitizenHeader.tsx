"use client";

import { UserRound } from "lucide-react";
import Link from "next/link";
import { usePathname } from "next/navigation";
import { ButtonLink, ThemeToggle } from "@/design";
import { BrandMark } from "./BrandMark";
import { CITIZEN_NAV, isActive } from "./routes";

/** Thanh đầu trang cổng công dân theo Main.dc.html: cao 60px, nav 6 mục, nút đăng nhập. */
export function CitizenHeader() {
  const pathname = usePathname();
  return (
    <header className="c-header">
      <Link href="/" className="c-brand" aria-label="Sàn giao dịch đất đai TP. Cần Thơ — Trang chủ">
        <BrandMark />
        <span className="c-brand__text">
          <span className="c-brand__name">Sàn giao dịch đất đai</span>
          <span className="c-brand__city">TP. CẦN THƠ</span>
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
        {/* Công dân chỉ đăng nhập bằng VNeID (CLAUDE.md ràng buộc 4, D-08). Không có đăng ký, mật khẩu. */}
        <ButtonLink href="/dang-nhap" size="sm" icon={<UserRound size={15} aria-hidden="true" />}>
          Đăng nhập bằng VNeID
        </ButtonLink>
      </div>
    </header>
  );
}

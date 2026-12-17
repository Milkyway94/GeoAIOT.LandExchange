import { CircleHelp, ShieldCheck } from "lucide-react";
import Link from "next/link";
import type { ReactNode } from "react";
import { ThemeToggle } from "@/design";
import { BrandMark } from "@/layout/BrandMark";
import { localityText } from "@/lib/locality";

/** Khung tối giản của Onboarding.dc.html: thương hiệu, trạng thái đã đăng nhập VNeID, trợ giúp, đổi giao diện. */
export function OnboardingShell({ children }: { children: ReactNode }) {
  const t = localityText();
  return (
    <>
      <a href="#noi-dung" className="skip-link">
        Bỏ qua đến nội dung chính
      </a>
      <header className="c-header ob-header">
        <Link href="/" className="c-brand" aria-label={`${t.siteName} — Trang chủ`}>
          <BrandMark />
          <span className="c-brand__text">
            <span className="c-brand__name">Sàn giao dịch đất đai</span>
            {t.localityUpper && <span className="c-brand__city">{t.localityUpper}</span>}
          </span>
        </Link>
        <div className="c-header__actions">
          <span className="ob-header__who">
            <ShieldCheck size={15} aria-hidden="true" /> Đã đăng nhập bằng VNeID
          </span>
          <Link href="/huong-dan" className="ob-header__help">
            <CircleHelp size={15} aria-hidden="true" /> Trợ giúp
          </Link>
          <ThemeToggle />
        </div>
      </header>
      <main id="noi-dung" className="ob-main">
        {children}
      </main>
    </>
  );
}

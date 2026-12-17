import { Info } from "lucide-react";
import Link from "next/link";
import { Suspense, type ReactNode } from "react";
import { ThemeToggle, WipInline } from "@/design";
import { BrandMark } from "@/layout/BrandMark";
import { currentPortal } from "@/lib/env";
import { localityText } from "@/lib/locality";
import { getRuntimeConfig } from "@/lib/runtimeConfig";
import { adminPortalHref } from "./adminPortalLink";
import { VneidLoginButton } from "./VneidLoginButton";

/**
 * C-05 Đăng nhập — Login.dc.html. Theo D-08 và docs/07 C-05: chỉ dựng đường VNeID; không có form
 * mật khẩu, không đăng ký, không quên mật khẩu, không chữ ký số hay Cổng DVCQG làm đường đăng nhập.
 */
interface LoginPageProps {
  /** Thay khối đăng nhập, dùng ở bước quay về từ VNeID (/dang-nhap/xu-ly). */
  children?: ReactNode;
}

export function LoginPage({ children }: LoginPageProps = {}) {
  // ADMIN_PORTAL_URL đọc lúc chạy (task T4.20), không nhúng lúc build.
  const cfg = getRuntimeConfig();
  const adminHref = adminPortalHref(currentPortal(), cfg.adminPortalUrl);
  // Tên địa phương đọc lúc chạy (task T4.27); chưa cấu hình thì bỏ phần tên địa phương.
  const t = localityText(cfg);
  return (
    <div className="l-shell">
      <aside className="l-hero" aria-label="Giới thiệu sàn">
        <Link href="/" className="l-brand">
          <BrandMark />
          <span className="l-brand__text">
            <span className="l-brand__name">Sàn giao dịch đất đai</span>
            {t.localityUpper && <span className="l-brand__city">{t.localityUpper}</span>}
          </span>
        </Link>
        <div className="l-hero__body">
          <p className="l-hero__title">Cổng giao dịch đất đai của chính quyền số</p>
          <p className="l-hero__text">
            Nền tảng giao dịch quyền sử dụng đất do {t.agencyName} vận hành, ghi mốc xử lý hồ sơ lên sổ cái điện tử
            do nhiều cơ quan cùng vận hành và xác nhận.
          </p>
          <Link href="/huong-dan" className="l-hero__link">
            Hướng dẫn giao dịch và thủ tục
          </Link>
        </div>
        <div className="l-hero__foot">{t.agencyShort} · Sổ cái điện tử</div>
      </aside>

      <div className="l-panel">
        <div className="l-top">
          <ThemeToggle />
          <Link href="/huong-dan" className="l-help">
            Trợ giúp
          </Link>
        </div>
        <main className="l-center" id="noi-dung">
          <div className="l-form">
            <h1 className="l-title">Đăng nhập</h1>
            <p className="l-lead">Công dân và người đại diện tổ chức đăng nhập bằng tài khoản định danh điện tử.</p>
            <Suspense fallback={null}>{children ?? <VneidLoginButton />}</Suspense>
            <div className="l-info">
              <Info size={16} aria-hidden="true" className="l-info__icon" />
              <div>
                <p className="l-info__title">Không có đăng nhập bằng mật khẩu</p>
                <p className="l-info__text">
                  Từ 01/7/2024, cổng dịch vụ công chỉ cho phép đăng nhập bằng tài khoản định danh điện tử. Nếu chưa có
                  VNeID mức 2, bạn đăng ký tại Công an phường, xã hoặc trên ứng dụng VNeID.
                </p>
              </div>
            </div>
            {adminHref && (
              <p className="l-note">
                Cán bộ nghiệp vụ đăng nhập tại{" "}
                {/* Thẻ <a> thường: cổng quản trị là đơn vị triển khai khác, không prefetch RSC. */}
                <a href={adminHref} className="l-note__link">
                  cổng quản trị nội bộ
                </a>
              </p>
            )}
          </div>
        </main>
        <footer className="l-footer">
          <span>© 2026 {t.agencyShort}</span>
          <WipInline title="AI định giá" />
          <span className="l-footer__links">
            <Link href="/dieu-khoan">Điều khoản</Link>
            <Link href="/dieu-khoan#bao-mat">Bảo mật</Link>
          </span>
        </footer>
      </div>
    </div>
  );
}

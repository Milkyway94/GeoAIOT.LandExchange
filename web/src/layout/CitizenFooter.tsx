import Link from "next/link";
import { BrandMark } from "./BrandMark";

interface FooterGroup {
  title: string;
  links: readonly { href: string; label: string }[];
}

// Nhóm liên kết theo Main.dc.html; mỗi liên kết trỏ đúng route docs/07.
// Tin tức (C-22) và Tra cứu mã xác minh (C-21) vào từ chân trang (docs/07 mục 2).
const GROUPS: readonly FooterGroup[] = [
  {
    title: "Dịch vụ",
    links: [
      { href: "/tra-cuu", label: "Tra cứu thửa đất" },
      { href: "/ho-so/chon-hinh-thuc", label: "Đăng ký giao dịch" },
      { href: "/ban-do", label: "Bản đồ đất đai" },
      { href: "/tra-cuu-ma-xac-minh", label: "Tra cứu mã xác minh" },
    ],
  },
  {
    title: "Hỗ trợ",
    links: [
      { href: "/huong-dan", label: "Hướng dẫn sử dụng" },
      { href: "/tin-tuc", label: "Tin tức và thông báo" },
      { href: "/phan-anh", label: "Góp ý phản ánh" },
    ],
  },
  {
    title: "Pháp lý",
    links: [
      { href: "/dieu-khoan", label: "Điều khoản sử dụng" },
      { href: "/dieu-khoan#bao-mat", label: "Chính sách bảo mật" },
    ],
  },
];

export function CitizenFooter() {
  return (
    <footer className="c-footer">
      <div className="c-footer__grid">
        <div>
          <div className="c-footer__brand">
            <BrandMark size={32} />
            <span className="c-footer__name">Sàn giao dịch đất đai</span>
          </div>
          {/* CẦN CHỐT: FOOTER-ADDR — địa chỉ và thông tin cơ quan chủ quản trên chân trang chờ Sở NN&MT xác nhận (8.6 F8). */}
          <p className="c-footer__agency">
            Sở Nông nghiệp và Môi trường
            <br />
            TP. Cần Thơ
          </p>
        </div>
        {GROUPS.map((g) => (
          <nav key={g.title} aria-label={g.title}>
            <div className="c-footer__head">{g.title}</div>
            <ul className="c-footer__list">
              {g.links.map((l) => (
                <li key={l.href}>
                  <Link href={l.href} className="c-footer__link">
                    {l.label}
                  </Link>
                </li>
              ))}
            </ul>
          </nav>
        ))}
      </div>
      <div className="c-footer__bottom">
        <span>© 2026 Sàn giao dịch đất đai TP. Cần Thơ · Sở NN&amp;MT TP. Cần Thơ</span>
      </div>
    </footer>
  );
}

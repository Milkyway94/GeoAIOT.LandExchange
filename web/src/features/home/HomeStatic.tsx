import {
  BookOpen,
  ChartNoAxesColumn,
  FileCheck,
  Layers,
  Lock,
  MapPin,
  Scale,
  Search,
  ShieldCheck,
  Sparkles,
  type LucideIcon,
} from "lucide-react";
import Link from "next/link";
import { WipBlock } from "@/design";

const QUICK: readonly { href: string; label: string; icon: LucideIcon }[] = [
  { href: "/tra-cuu", label: "Tra cứu thửa đất", icon: Search },
  { href: "/ban-do", label: "Quy hoạch sử dụng đất", icon: Layers },
  { href: "/ban-do", label: "Bản đồ đất đai", icon: MapPin },
  { href: "/tra-cuu", label: "Thông tin giao dịch", icon: ChartNoAxesColumn },
  { href: "/tong-quan", label: "Theo dõi hồ sơ", icon: FileCheck },
  { href: "/huong-dan", label: "Hướng dẫn thủ tục", icon: BookOpen },
];

/** Lối tắt 6 nhóm dịch vụ (C-01). Biểu tượng không đặt trong ô nền pastel (8.6 C4). */
export function HomeQuickAccess() {
  return (
    <nav className="c-section h-quick" aria-label="Lối tắt dịch vụ">
      {QUICK.map((q) => (
        <Link key={q.label} href={q.href} className="h-quick__item">
          <q.icon size={20} strokeWidth={2} aria-hidden="true" className="h-quick__icon" />
          <span>{q.label}</span>
        </Link>
      ))}
    </nav>
  );
}

// CẦN CHỐT: D-07 — số liệu số hoá chưa thống nhất; hợp đồng GET /market-prices chưa định nghĩa trường
// tổng hợp. Chưa tính được thì hiển thị dấu gạch, không hiển thị số 0 (docs/07 C-01).
const STATS: readonly string[] = [
  "thửa đất đã số hoá",
  "giao dịch trên sàn",
  "phường, xã triển khai",
  "tỷ lệ số hoá",
];

export function HomeStats() {
  return (
    <section className="c-section" aria-label="Số liệu tổng hợp">
      <dl className="h-stats">
        {STATS.map((label) => (
          <div key={label} className="cd h-stat">
            <dt className="h-stat__label">{label}</dt>
            <dd className="tn h-stat__value" aria-label={`${label}: chưa có số liệu`}>
              —
            </dd>
          </div>
        ))}
      </dl>
    </section>
  );
}

const WHY: readonly { title: string; body: string; icon: LucideIcon }[] = [
  {
    title: "Kiểm tra pháp lý trước khi công bố",
    body: "Mỗi thửa đất được đối chiếu đủ bốn khoản tại Điều 55 Luật Kinh doanh bất động sản 2023 với hồ sơ địa chính của thành phố, trước khi tin được đăng. Thửa không đủ điều kiện không xuất hiện trên sàn.",
    icon: ShieldCheck,
  },
  {
    title: "Giá công khai, chống hai giá",
    body: "Giá các bên khai báo được đối chiếu với bảng giá đất của thành phố nhân hệ số K. Khai thấp hơn quá mức quy định sẽ bị gắn cờ và chuyển cán bộ rà soát, nên giá trên sàn là giá dùng để tính thuế.",
    icon: Scale,
  },
  {
    title: "Mốc xử lý ghi bất biến",
    body: "Mọi lần tiếp nhận, duyệt hay từ chối đều được ghi lên sổ cái điện tử do nhiều cơ quan cùng vận hành và xác nhận. Mốc đã ghi thì không cơ quan nào sửa hay xoá được về sau, và bạn tra lại được bằng mã xác minh in trên biên nhận.",
    icon: Lock,
  },
];

export function HomeWhy() {
  return (
    <section className="c-section" aria-labelledby="h-why-title">
      <h2 id="h-why-title" className="h-sub-title">
        Vì sao giao dịch qua sàn
      </h2>
      <p className="c-lead">Ba việc cơ quan làm thay bạn trước khi một thửa đất được công bố</p>
      <div className="h-why">
        {WHY.map((w) => (
          <article key={w.title} className="cd h-why__item">
            <w.icon size={20} strokeWidth={2} aria-hidden="true" className="h-why__icon" />
            <h3 className="h-why__title">{w.title}</h3>
            <p className="h-why__body">{w.body}</p>
          </article>
        ))}
      </div>
    </section>
  );
}

const GUIDES: readonly string[] = [
  "Đăng nhập bằng VNeID và hoàn thiện hồ sơ",
  "Nộp hồ sơ giao dịch quyền sử dụng đất",
  "Quy trình xác minh pháp lý và đăng bộ",
];

export function HomeGuides() {
  return (
    <section className="cd h-side-block" aria-labelledby="h-guides-title">
      <div className="h-block-head">
        <h3 id="h-guides-title" className="h-block-title h-block-title--sm">
          Hướng dẫn
        </h3>
      </div>
      <ul className="h-guides">
        {GUIDES.map((g) => (
          <li key={g}>
            <Link href="/huong-dan" className="h-guide">
              {g}
            </Link>
          </li>
        ))}
      </ul>
    </section>
  );
}

// Tám bước hiển thị theo docs/03 mục 6.1 (đường của hình thức chuyển nhượng).
const STEPS: readonly { name: string; note: string }[] = [
  { name: "Nháp", note: "Tạo hồ sơ" },
  { name: "Gửi duyệt", note: "Nộp hồ sơ" },
  { name: "Xác thực pháp lý", note: "Kiểm Điều 55" },
  { name: "Đăng sàn", note: "Công khai" },
  { name: "Đặt cọc", note: "Giữ tại Kho bạc" },
  { name: "Ký hợp đồng", note: "Công chứng" },
  { name: "Đăng bộ", note: "Sang tên" },
  { name: "Hoàn tất", note: "Cấp Giấy chứng nhận" },
];

export function HomeProcess() {
  return (
    <section className="c-section--band c-section--band-sf" aria-labelledby="h-process-title">
      <h2 id="h-process-title" className="c-h2">
        Quy trình giao dịch
      </h2>
      <p className="c-lead">Tám bước của giao dịch chuyển nhượng quyền sử dụng đất qua sàn</p>
      <ol className="h-steps">
        {STEPS.map((s, i) => (
          <li key={s.name} className="h-step">
            <span className="tn h-step__no">{i + 1}</span>
            <span className="h-step__name">{s.name}</span>
            <span className="h-step__note">{s.note}</span>
          </li>
        ))}
      </ol>
    </section>
  );
}

const LEGAL: readonly { title: string; note: string }[] = [
  { title: "Luật Đất đai 2024", note: "Số 31/2024/QH15 — Quy định về quản lý, sử dụng đất đai" },
  { title: "Luật Kinh doanh bất động sản 2023", note: "Số 29/2023/QH15 — Điều kiện giao dịch qua sàn điện tử" },
  { title: "Nghị định 101/2024/NĐ-CP", note: "Quy định về sàn giao dịch bất động sản điện tử" },
  { title: "Nghị quyết 202/2025/QH15", note: "Sáp nhập Hậu Giang, Sóc Trăng vào TP. Cần Thơ" },
];

export function HomeLegal() {
  return (
    <section className="c-section--band" aria-labelledby="h-legal-title">
      <h2 id="h-legal-title" className="c-h2 h-legal__head">
        Căn cứ pháp lý
      </h2>
      <ul className="h-legal">
        {LEGAL.map((l) => (
          <li key={l.title} className="cd h-legal__item">
            <span className="h-legal__title">{l.title}</span>
            <span className="h-legal__note">{l.note}</span>
          </li>
        ))}
      </ul>
    </section>
  );
}

/** Ba khối AI ở trạng thái "đang phát triển" (QĐ-2, 8.7a). Không số liệu, không thao tác. */
export function HomeAiWip() {
  return (
    <section className="c-section--band c-section--band-sf" aria-labelledby="h-ai-title">
      <h2 id="h-ai-title" className="c-h2">
        Chức năng trí tuệ nhân tạo đang phát triển
      </h2>
      <p className="c-lead">
        Ba chức năng dưới đây thuộc lộ trình phát triển của sàn. Hiện chưa hoạt động và không nhận thao tác.
      </p>
      <div className="h-ai">
        <WipBlock
          icon={<Sparkles size={18} />}
          title="AI định giá bất động sản"
          description="Ước lượng giá tham khảo cho thửa đất từ dữ liệu giao dịch đã công bố và bảng giá đất, để người dân có thêm căn cứ đối chiếu với giá bên bán niêm yết."
        />
        <WipBlock
          icon={<FileCheck size={18} />}
          title="AI xác thực hồ sơ"
          description="Đọc giấy tờ đính kèm trong hồ sơ, đối chiếu thông tin các bên khai với dữ liệu địa chính và nêu những điểm cán bộ cần kiểm tra lại."
        />
        <WipBlock
          icon={<Search size={18} />}
          title="AI gợi ý tìm kiếm"
          description="Diễn giải câu tra cứu viết bằng lời thường ngày thành bộ lọc phường xã, loại đất, khoảng giá và khoảng diện tích."
        />
      </div>
    </section>
  );
}

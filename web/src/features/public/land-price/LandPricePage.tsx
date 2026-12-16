"use client";

import { Download, FileText } from "lucide-react";
import { API_BASE_URL } from "@/api/client";
import { Badge } from "@/design";
import { legacyProvinces, withLocality } from "@/lib/locality";
import { LookupForm } from "./LookupForm";
import { MarketPriceBlock } from "./MarketPriceBlock";
import { PlanningLookup } from "./PlanningLookup";
import { CompareBlock, PriceTable } from "./PriceBlocks";
import { periodLabel } from "./landPriceView";
import { useLandPriceLookup, type LandPriceLookup } from "./useLandPriceLookup";

const SECTIONS = [
  { id: "gia-khu-vuc", label: "Giá đất theo khu vực" },
  { id: "quy-hoach", label: "Quy hoạch thửa đất" },
  { id: "giao-dich", label: "Giá giao dịch thực tế" },
] as const;

/** Căn cứ pháp lý; tên địa phương và địa bàn trước sắp xếp đọc lúc chạy (task T4.27). */
function legalBases(): readonly { title: string; note: string }[] {
  const legacy = legacyProvinces().map((p) => p.name);
  return [
    { title: "Luật Đất đai 2024", note: "Quy định về bảng giá đất, giá đất cụ thể" },
    {
      title: withLocality("Bảng giá đất"),
      note: legacy.length > 0 ? `Bao gồm địa bàn trước sắp xếp: ${legacy.join(", ")}` : "Áp dụng trên toàn địa bàn",
    },
    { title: "Hệ số điều chỉnh giá đất", note: "Hệ số K theo loại đất và khu vực" },
  ];
}

/** Kỳ bảng giá đang áp dụng, lấy từ `meta.period` của GET /land-prices hoặc GET /land-prices/zones. */
function PeriodBadge({ lookup }: { lookup: LandPriceLookup }) {
  const p = periodLabel(lookup.price.data?.meta?.period ?? lookup.zones.data?.meta?.period);
  if (!p) return null;
  return (
    <p className="lp-period">
      <Badge tone="ok">Bảng giá áp dụng từ {p.effectiveFrom}</Badge>
      <span>{p.name}</span>
    </p>
  );
}

/** C-12 Tra cứu giá đất và quy hoạch — LandPriceLookup.dc.html. */
export function LandPricePage() {
  const lookup = useLandPriceLookup();
  return (
    <div className="p-narrow">
      <div className="p-head">
        <h1 className="c-page-title">Tra cứu giá đất và quy hoạch</h1>
        <p className="p-lead">
          Bảng giá đất do UBND thành phố ban hành, thông tin quy hoạch từng thửa, và giá giao dịch thực tế đã công bố. Thông
          tin công khai, không cần đăng nhập.
        </p>
        <PeriodBadge lookup={lookup} />
      </div>
      <nav className="tabs p-anchors" aria-label="Các phần của trang">
        {SECTIONS.map((s) => (
          <a key={s.id} href={`#${s.id}`} className="tb">
            {s.label}
          </a>
        ))}
      </nav>
      <LookupForm lookup={lookup} />
      <div className="p-grid">
        <div className="p-col">
          <PriceTable lookup={lookup} />
          <CompareBlock lookup={lookup} />
          <MarketPriceBlock />
        </div>
        <aside className="p-col">
          <PlanningLookup />
          <section className="cd p-side" aria-labelledby="lp-legal-title">
            <h2 id="lp-legal-title" className="sec">
              Căn cứ pháp lý
            </h2>
            <ul className="p-doclist">
              {legalBases().map((b) => (
                <li key={b.title}>
                  <FileText size={15} aria-hidden="true" />
                  <span>
                    <strong>{b.title}</strong>
                    <span className="p-doclist__note">{b.note}</span>
                  </span>
                </li>
              ))}
            </ul>
          </section>
          <section className="cd p-side p-side--info" aria-labelledby="lp-kinds-title">
            <h2 id="lp-kinds-title" className="sec">
              Ba loại giá, đừng lẫn
            </h2>
            <p>
              <strong>Giá bảng</strong> — nhà nước ban hành, dùng tính thuế và lệ phí.
            </p>
            <p>
              <strong>Giá cụ thể</strong> — xác định riêng cho từng trường hợp thu hồi, giao đất; do Chủ tịch UBND cấp xã quyết
              định.
            </p>
            <p>
              <strong>Giá giao dịch</strong> — giá hai bên thoả thuận thật, công bố trên sàn này.
            </p>
          </section>
          <section className="cd p-side" aria-labelledby="lp-dl-title">
            <h2 id="lp-dl-title" className="sec">
              Tải dữ liệu
            </h2>
            <div className="p-downloads">
              <a className="btn btn--secondary btn--sm" href={`${API_BASE_URL}/land-prices/export`} download>
                <Download size={15} aria-hidden="true" /> Bảng giá đất toàn thành phố (Excel)
              </a>
              <a className="btn btn--secondary btn--sm" href={`${API_BASE_URL}/market-prices/export`} download>
                <Download size={15} aria-hidden="true" /> Dữ liệu giá giao dịch (CSV)
              </a>
            </div>
            <p className="p-side__note">Dữ liệu mở, miễn phí, dùng được cho nghiên cứu và báo chí.</p>
          </section>
        </aside>
      </div>
    </div>
  );
}

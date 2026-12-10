"use client";

import { useQuery } from "@tanstack/react-query";
import { Download, FileText, Info } from "lucide-react";
import { API_BASE_URL, api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, EmptyState } from "@/design";
import { formatVnd } from "@/lib/format";
import { MarketPriceBlock } from "./MarketPriceBlock";
import { PlanningLookup } from "./PlanningLookup";
import { formatK, periodLabel, positionLabel, zoneName } from "./landPriceView";

const SECTIONS = [
  { id: "gia-khu-vuc", label: "Giá đất theo khu vực" },
  { id: "quy-hoach", label: "Quy hoạch thửa đất" },
  { id: "giao-dich", label: "Giá giao dịch thực tế" },
] as const;

const LEGAL_BASES: readonly { title: string; note: string }[] = [
  { title: "Luật Đất đai 2024", note: "Quy định về bảng giá đất, giá đất cụ thể" },
  { title: "Bảng giá đất TP. Cần Thơ", note: "Bao gồm địa bàn Sóc Trăng và Hậu Giang cũ" },
  { title: "Hệ số điều chỉnh giá đất", note: "Hệ số K theo loại đất và khu vực" },
];

function useLandPrices() {
  return useQuery({ queryKey: ["land-prices"], queryFn: () => unwrap(api.pricing.GET("/land-prices")) });
}

function PeriodBadge() {
  const q = useLandPrices();
  const p = q.data ? periodLabel(q.data.data?.period) : null;
  if (!p) return null;
  return (
    <p className="lp-period">
      <Badge tone="ok">Bảng giá áp dụng từ {p.effectiveFrom}</Badge>
      <span>{p.name}</span>
    </p>
  );
}

/** Bảng giá theo vị trí (UI-14 phần giá bảng). Không rõ kỳ bảng giá thì không hiển thị số (docs/07 C-12). */
function PriceTable() {
  const query = useLandPrices();
  return (
    <section id="gia-khu-vuc" className="cd lp-block" aria-labelledby="lp-table-title">
      <QueryBlock
        query={query}
        blockName="Bảng giá đất"
        isEmpty={(d) => (d.data?.positions ?? []).length === 0}
        empty={{
          title: "Tuyến đường chưa có trong bảng giá",
          reason: "Thử tra theo thửa đất ở khối Quy hoạch thửa đất, hoặc xem trên bản đồ đất đai.",
        }}
      >
        {(d) => {
          const data = d.data;
          const period = periodLabel(data?.period);
          const k = formatK(data?.k_coefficient);
          return (
            <>
              <div className="lp-block__head">
                <div>
                  <h2 id="lp-table-title" className="lp-block__title">
                    {zoneName(data?.zone) ?? "Bảng giá đất"}
                  </h2>
                  <p className="lp-block__sub">
                    {data?.land_type?.name ?? "—"} · Giá theo vị trí tính từ mặt tiền đường
                  </p>
                </div>
                <MockNote />
              </div>
              {period ? (
                <div className="table-wrap">
                  <table className="table lp-table">
                    <caption className="sr-only">Giá bảng theo vị trí, đơn vị đồng trên mét vuông</caption>
                    <thead>
                      <tr>
                        <th scope="col">Vị trí</th>
                        <th scope="col">Mô tả</th>
                        <th scope="col" className="num">
                          Giá bảng (đ/m²)
                        </th>
                        <th scope="col" className="num">
                          Sau hệ số K {k}
                        </th>
                      </tr>
                    </thead>
                    <tbody>
                      {(data?.positions ?? []).map((p) => (
                        <tr key={p.position_code ?? p.position_desc} className="tr">
                          <td>
                            <span className="lp-pos">{positionLabel(p.position_code)}</span>
                          </td>
                          <td>{p.position_desc ?? "—"}</td>
                          <td className="num">{formatVnd(p.price_per_m2)}</td>
                          <td className="num lp-table__k">{formatVnd(p.price_after_k_per_m2)}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              ) : (
                <EmptyState
                  title="Chưa xác định được kỳ bảng giá đang áp dụng"
                  reason="Một con số giá không rõ kỳ áp dụng là thông tin sai, nên trang không hiển thị số. Vui lòng thử lại sau."
                />
              )}
              <p className="lp-note">
                <Info size={15} aria-hidden="true" />
                <span>
                  {data?.notice ?? "Giá bảng là căn cứ tính thuế, lệ phí và tiền sử dụng đất, không phải giá thị trường."} Hệ số
                  điều chỉnh K do UBND thành phố ban hành hằng năm.
                </span>
              </p>
            </>
          );
        }}
      </QueryBlock>
    </section>
  );
}

/** C-12 Tra cứu giá đất và quy hoạch — LandPriceLookup.dc.html. */
export function LandPricePage() {
  return (
    <div className="p-narrow">
      <div className="p-head">
        <h1 className="c-page-title">Tra cứu giá đất và quy hoạch</h1>
        <p className="p-lead">
          Bảng giá đất do UBND thành phố ban hành, thông tin quy hoạch từng thửa, và giá giao dịch thực tế đã công bố. Thông
          tin công khai, không cần đăng nhập.
        </p>
        <PeriodBadge />
      </div>
      <nav className="tabs p-anchors" aria-label="Các phần của trang">
        {SECTIONS.map((s) => (
          <a key={s.id} href={`#${s.id}`} className="tb">
            {s.label}
          </a>
        ))}
      </nav>
      {/* CẦN CHỐT: hợp đồng GET /land-prices chưa có tham số phường, xã, đường, loại đất; GET /land-prices/compare
          chưa đặc tả trường — bộ lọc khu vực và khối "So sánh các đường" chưa dựng được (xem báo cáo T1.10). */}
      <div className="p-grid">
        <div className="p-col">
          <PriceTable />
          <MarketPriceBlock />
        </div>
        <aside className="p-col">
          <PlanningLookup />
          <section className="cd p-side" aria-labelledby="lp-legal-title">
            <h2 id="lp-legal-title" className="sec">
              Căn cứ pháp lý
            </h2>
            <ul className="p-doclist">
              {LEGAL_BASES.map((b) => (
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

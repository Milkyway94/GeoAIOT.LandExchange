import Link from "next/link";
import { Badge, listingStatusView } from "@/design";
import { formatArea, formatDate, formatPricePerM2, formatPriceShort, unitName } from "@/lib/format";
import type { ListingSummary } from "../listing/ListingCard";
import { listingHref } from "../listing/listingView";

/** Cách hiển thị "Bảng" của C-02 (UI-01). Trên điện thoại chuyển thành danh sách thẻ bằng CSS (docs/07 mục 6.2). */
export function ListingTable({ rows }: { rows: readonly ListingSummary[] }) {
  return (
    <div className="cd table-wrap">
      <table className="table s-table">
        <caption className="sr-only">Kết quả tra cứu tin rao bán</caption>
        <thead>
          <tr>
            <th scope="col">Thửa đất</th>
            <th scope="col">Phường, xã</th>
            <th scope="col" className="num">
              Diện tích
            </th>
            <th scope="col" className="num">
              Giá niêm yết
            </th>
            <th scope="col" className="num">
              Đơn giá
            </th>
            <th scope="col">Trạng thái</th>
            <th scope="col">Ngày đăng</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((l) => {
            const st = listingStatusView(l.status);
            return (
              <tr key={l.id} className="tr">
                <td data-label="Thửa đất">
                  <Link href={listingHref(l.id, "tra-cuu")} className="s-table__link">
                    {l.title}
                  </Link>
                  <div className="tn s-table__sub">
                    Tờ {l.map_sheet_no ?? "—"} · Thửa {l.parcel_no ?? "—"}
                  </div>
                </td>
                <td data-label="Phường, xã">{unitName(l.admin_unit)}</td>
                <td data-label="Diện tích" className="num">
                  {formatArea(l.area_m2)}
                </td>
                <td data-label="Giá niêm yết" className="num">
                  {formatPriceShort(l.price_vnd)}
                </td>
                <td data-label="Đơn giá" className="num">
                  {formatPricePerM2(l.price_per_m2)}
                </td>
                <td data-label="Trạng thái">
                  <Badge tone={st.tone}>{st.label}</Badge>
                </td>
                <td data-label="Ngày đăng" className="tn">
                  {formatDate(l.published_at)}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

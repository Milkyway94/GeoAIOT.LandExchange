import { ImageOff } from "lucide-react";
import Link from "next/link";
import type { components } from "@/api/generated/transaction-service";
import { Badge, listingStatusView } from "@/design";
import { formatArea, formatDate, formatPricePerM2, formatPriceShort } from "@/lib/format";
import { useLandTypes, type LandType } from "../catalog/catalogs";
import { listingHref } from "./listingView";

export type ListingSummary = components["schemas"]["ListingSummary"];

/**
 * Tiêu đề kiểu Search.dc.html: "Đất ở tại đô thị — 120 m²". LandTypeRef có thể thiếu `name` (CC-136): lấy tên từ
 * GET /land-types theo mã; vẫn không có tên thì dùng tiêu đề tin (không bao giờ hiện "undefined", G14).
 */
export function listingHeading(l: ListingSummary, landTypes?: readonly LandType[]): string {
  const code = l.land_type?.code;
  const name = l.land_type?.name?.trim() || (code ? landTypes?.find((t) => t.code === code)?.name?.trim() : undefined);
  return name ? `${name} — ${formatArea(l.area_m2)}` : l.title;
}

/** Tiêu đề tin có tra tên loại đất từ danh mục (đệm một giờ). */
export function useListingHeading(): (l: ListingSummary) => string {
  const types = useLandTypes().data?.data;
  return (l) => listingHeading(l, types);
}

/** Chỉ nhận ảnh http(s) hoặc đường dẫn nội bộ; mọi lược đồ khác bị bỏ (chống javascript:, data:). */
export function safeImageUrl(url: string | null | undefined): string | null {
  if (!url) return null;
  if (url.startsWith("/") && !url.startsWith("//")) return url;
  try {
    const u = new URL(url);
    return u.protocol === "https:" || u.protocol === "http:" ? url : null;
  } catch {
    return null;
  }
}

/** Một dòng kết quả tra cứu (Search.dc.html). Dòng không phải thẻ lồng thẻ: nằm trong danh sách của một khối. */
export function ListingCard({ listing: l, from }: { listing: ListingSummary; from?: "tra-cuu" | "ban-do" }) {
  const st = listingStatusView(l.status);
  const img = safeImageUrl(l.cover_image_url);
  const heading = useListingHeading();
  return (
    <article className="cd lc">
      <div className="lc__media">
        {img ? (
          // eslint-disable-next-line @next/next/no-img-element -- ảnh từ kho tài liệu qua URL ký sẵn, không qua bộ tối ưu ảnh
          <img src={img} alt="" width={140} height={100} loading="lazy" />
        ) : (
          <span className="lc__noimg">
            <ImageOff size={18} aria-hidden="true" />
            <span>Chưa có ảnh</span>
          </span>
        )}
      </div>
      <div className="lc__body">
        <div className="lc__title-row">
          <h3 className="lc__title">
            <Link href={listingHref(l.id, from)}>{heading(l)}</Link>
          </h3>
          <Badge tone={st.tone}>{st.label}</Badge>
        </div>
        {l.address_display ? <p className="lc__addr">{l.address_display}</p> : null}
        <p className="lc__meta tn">
          <span>
            Tờ BĐ: {l.map_sheet_no ?? "—"} · Thửa: {l.parcel_no ?? "—"}
          </span>
          {l.land_type ? <span>Mục đích: {l.land_type.code}</span> : null}
          {l.certificate_no ? <span>GCN: {l.certificate_no}</span> : null}
        </p>
      </div>
      <div className="lc__side">
        <span className="tn lc__price">{formatPriceShort(l.price_vnd)}</span>
        <span className="tn lc__unit">
          {formatPricePerM2(l.price_per_m2)}
          {l.published_at ? ` · Đăng ${formatDate(l.published_at)}` : ""}
        </span>
      </div>
    </article>
  );
}

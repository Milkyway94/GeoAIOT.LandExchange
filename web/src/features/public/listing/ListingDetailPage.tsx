"use client";

import { useQuery } from "@tanstack/react-query";
import { ImageOff, MapPin } from "lucide-react";
import Link from "next/link";
import { useEffect, useRef } from "react";
import { api } from "@/api/client";
import { ApiError, unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, ButtonLink, EmptyState, listingStatusView } from "@/design";
import { formatArea, formatDate, formatPricePerM2, formatPriceShort } from "@/lib/format";
import type { components } from "@/api/generated/transaction-service";
import { ListingAside } from "./ListingAside";
import { ListingCard, safeImageUrl, useListingHeading } from "./ListingCard";
import { AnchorBlock, Article55Block, ProgressBlock } from "./ListingLegal";
import { OWNERSHIP_LABEL, TERM_LABEL, isListingInactive, type ViewSource } from "./listingView";

type ListingDetail = components["schemas"]["ListingDetail"];

const UUID_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

function Gallery({ listing }: { listing: ListingDetail }) {
  const images = (listing.media ?? []).filter((m) => m.media_type === "image");
  const cover = images.find((m) => m.is_cover) ?? images[0];
  const src = safeImageUrl(cover?.url);
  return (
    <div className="ld-gallery">
      {src ? (
        // eslint-disable-next-line @next/next/no-img-element -- ảnh tin qua URL ký sẵn của kho tài liệu
        <img src={src} alt={cover?.caption ?? listing.title} width={960} height={360} className="ld-gallery__main" />
      ) : (
        <div className="ld-gallery__main ld-gallery__empty">
          <ImageOff size={22} aria-hidden="true" />
          <span>Người đăng chưa tải ảnh thửa đất</span>
        </div>
      )}
    </div>
  );
}

function ParcelInfo({ listing: l }: { listing: ListingDetail }) {
  const p = l.parcel;
  const term = p?.term_type ? TERM_LABEL[p.term_type] : "—";
  const rows: [string, string][] = [
    ["Mã thửa đất", p?.parcel_code ?? "—"],
    ["Số tờ bản đồ", p?.map_sheet_no ?? l.map_sheet_no ?? "—"],
    ["Số thửa", p?.parcel_no ?? l.parcel_no ?? "—"],
    ["Số GCN", p?.certificate_no ?? l.certificate_no ?? "—"],
    ["Ngày cấp GCN", formatDate(p?.certificate_issued_date)],
    ["Hình thức SD", p?.ownership_form ? OWNERSHIP_LABEL[p.ownership_form] : "—"],
    ["Thời hạn SD", p?.term_end_date ? `${term}, đến ${formatDate(p.term_end_date)}` : term],
    ["Nguồn gốc SD", p?.use_origin ?? "—"],
    ["Quy hoạch", p?.planning_status ?? "—"],
  ];
  return (
    <section className="cd ld-block" aria-labelledby="ld-parcel-title">
      <h2 id="ld-parcel-title" className="ld-block__title">
        Thông tin chi tiết thửa đất
      </h2>
      <dl className="ld-kv">
        {rows.map(([k, v]) => (
          <div key={k} className={k === "Quy hoạch" ? "ld-kv__row ld-kv__row--wide" : "ld-kv__row"}>
            <dt>{k}</dt>
            <dd className={k.startsWith("Mã") || k.startsWith("Số") ? "tn" : undefined}>{v}</dd>
          </div>
        ))}
      </dl>
    </section>
  );
}

function Similar({ id }: { id: string }) {
  const query = useQuery({
    queryKey: ["listings", id, "similar"],
    queryFn: () => unwrap(api.transaction.GET("/listings/{id}/similar", { params: { path: { id }, query: { page_size: 3 } } })),
  });
  if (query.isSuccess && (query.data.data ?? []).length === 0) return null;
  return (
    <section className="ld-similar" aria-labelledby="ld-similar-title">
      <h2 id="ld-similar-title" className="ld-block__title">
        Tin tương đồng cùng phường, xã và loại đất
      </h2>
      <QueryBlock query={query} blockName="Tin tương đồng">
        {(d) => (
          <ul className="s-list">
            {(d.data ?? []).map((l) => (
              <li key={l.id}>
                <ListingCard listing={l} />
              </li>
            ))}
          </ul>
        )}
      </QueryBlock>
    </section>
  );
}

function useRecordView(id: string, source: ViewSource, enabled: boolean) {
  const sent = useRef(false);
  useEffect(() => {
    if (!enabled || sent.current) return;
    sent.current = true;
    // Ghi lượt xem, máy chủ trả 204; lỗi không ảnh hưởng hiển thị (POST /listings/{id}/views, không lưu IP).
    void api.transaction.POST("/listings/{id}/views", { params: { path: { id } }, body: { source } }).catch(() => undefined);
  }, [id, source, enabled]);
}

function Detail({ listing: l }: { listing: ListingDetail }) {
  const st = listingStatusView(l.status);
  const listingHeading = useListingHeading();
  const inactive = isListingInactive(l.status);
  const facts: [string, string][] = [
    ["Diện tích", formatArea(l.area_m2)],
    ["Giá niêm yết", formatPriceShort(l.price_vnd)],
    ["Đơn giá", formatPricePerM2(l.price_per_m2)],
    ["Mục đích SD", l.land_type?.code ?? "—"],
  ];
  return (
    <div className="ld-layout">
      <div className="ld-main">
        {inactive ? (
          <div className="cd cd--alert-warn ld-inactive" role="status">
            <strong>Tin không còn hiệu lực.</strong> Tin đã gỡ hoặc đã hết hạn; thông tin dưới đây chỉ để tra lại.{" "}
            <Link href="/tra-cuu">Tra cứu tin khác →</Link>
          </div>
        ) : null}
        <Gallery listing={l} />
        <section className="cd ld-block">
          <div className="ld-title-row">
            <h1 className="ld-title">{listingHeading(l)}</h1>
            <Badge tone={st.tone}>{st.label}</Badge>
            <MockNote />
          </div>
          {l.address_display ? (
            <p className="ld-addr">
              <MapPin size={15} aria-hidden="true" /> {l.address_display}
            </p>
          ) : null}
          <dl className="ld-facts">
            {facts.map(([k, v]) => (
              <div key={k}>
                <dt>{k}</dt>
                <dd className="tn">{v}</dd>
              </div>
            ))}
          </dl>
          {l.description ? <p className="ld-text">{l.description}</p> : null}
        </section>
        <ParcelInfo listing={l} />
        <Article55Block listing={l} />
        <ProgressBlock listing={l} />
        <AnchorBlock listing={l} />
        <Similar id={l.id} />
      </div>
      <ListingAside listing={l} />
    </div>
  );
}

/** C-04 Chi tiết thửa đất và tin rao bán — PropertyDetail.dc.html. */
export function ListingDetailPage({ id, source = "direct" }: { id: string; source?: ViewSource }) {
  const valid = UUID_RE.test(id);
  const query = useQuery({
    queryKey: ["listings", id],
    queryFn: () => unwrap(api.transaction.GET("/listings/{id}", { params: { path: { id } } })),
    enabled: valid,
    retry: (count, err) => !(err instanceof ApiError && err.kind === "not_found") && count < 1,
  });
  useRecordView(id, source, query.isSuccess);

  const notFound = !valid || (query.error instanceof ApiError && query.error.kind === "not_found");
  return (
    <div className="p-wide">
      <nav className="crumbs" aria-label="Đường dẫn phân cấp">
        <Link href="/">Trang chủ</Link>
        <span aria-hidden="true">›</span>
        <Link href="/tra-cuu">Tra cứu</Link>
        <span aria-hidden="true">›</span>
        <span aria-current="page" className={query.data?.data?.case_code ? "mono" : undefined}>
          {query.data?.data?.case_code ?? "Chi tiết tin"}
        </span>
      </nav>
      {notFound ? (
        <div className="cd">
          <EmptyState
            title="Không tìm thấy tin rao bán"
            reason="Tin có thể đã bị gỡ, đã hết hạn hoặc đường dẫn không đúng."
            action={
              <ButtonLink href="/tra-cuu" variant="secondary" size="sm">
                Sang trang tra cứu
              </ButtonLink>
            }
          />
        </div>
      ) : (
        <QueryBlock query={query} blockName="Chi tiết tin rao bán" forbiddenWhat="xem tin rao bán này">
          {(d) => (d.data ? <Detail listing={d.data} /> : null)}
        </QueryBlock>
      )}
    </div>
  );
}

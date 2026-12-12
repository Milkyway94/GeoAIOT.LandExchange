"use client";

import { useMutation } from "@tanstack/react-query";
import { Bookmark, ChartLine, FileText, MapPin } from "lucide-react";
import Link from "next/link";
import { api } from "@/api/client";
import { ApiError, errorMessage, unwrap } from "@/api/errors";
import { Button, ButtonLink, WipBlock } from "@/design";
import { formatPricePerM2, formatPriceShort, unitName } from "@/lib/format";
import type { components } from "@/api/generated/transaction-service";

type ListingDetail = components["schemas"]["ListingDetail"];

/** Tuỳ chọn thông báo mặc định khi lưu tin, theo giá trị mặc định của lược đồ PUT /me/saved-listings. */
const SAVE_DEFAULTS = { notify_price_change: true, notify_delisted: true } as const;

const coordFmt = new Intl.NumberFormat("vi-VN", { minimumFractionDigits: 4, maximumFractionDigits: 4 });

function SaveButton({ listingId }: { listingId: string }) {
  const save = useMutation({
    mutationFn: () =>
      unwrap(
        // PUT idempotent tạo hoặc cập nhật saved_listing, không nhận If-Match (docs/04 mục 1.8, task T1.C6).
        api.transaction.PUT("/me/saved-listings/{listing_id}", {
          params: { path: { listing_id: listingId } },
          body: SAVE_DEFAULTS,
        }),
      ),
  });
  const needsLogin = save.error instanceof ApiError && save.error.kind === "unauthorized";
  return (
    <>
      <Button variant="secondary" icon={<Bookmark size={15} aria-hidden="true" />} onClick={() => save.mutate()} disabled={save.isPending}>
        {save.isSuccess ? "Đã lưu tin" : "Lưu tin"}
      </Button>
      {save.isError ? (
        <p className="ld-aside__msg" role="alert">
          {needsLogin ? (
            <>
              Cần đăng nhập bằng VNeID để lưu tin.{" "}
              <Link href={`/dang-nhap?quay_lai=${encodeURIComponent(`/tin/${listingId}`)}`}>Đăng nhập</Link>
            </>
          ) : (
            errorMessage(save.error)
          )}
        </p>
      ) : null}
    </>
  );
}

/** Cột phải của C-04: giá, đối chiếu bảng giá, khối AI đang phát triển, vị trí, đơn vị xác thực. */
export function ListingAside({ listing: l }: { listing: ListingDetail }) {
  // Chỉ tin đang công bố mới nhận đăng ký giao dịch; chờ xác minh, đã cọc, hết hạn thì không.
  const canRegister = l.status === "published";
  const unit = l.parcel?.admin_unit ?? l.admin_unit;
  const c = l.parcel?.centroid ?? l.centroid;
  return (
    <aside className="ld-aside">
      <section className="cd ld-aside__block" aria-label="Giá niêm yết">
        <p className="tn ld-price">{formatPriceShort(l.price_vnd)} đồng</p>
        <p className="tn ld-price__unit">≈ {formatPricePerM2(l.price_per_m2)}</p>
        <div className="ld-aside__actions">
          {!canRegister ? null : (
            <ButtonLink href="/ho-so/chon-hinh-thuc" icon={<FileText size={15} aria-hidden="true" />}>
              Đăng ký giao dịch
            </ButtonLink>
          )}
          <SaveButton listingId={l.id} />
        </div>
      </section>

      <section className="cd ld-aside__block" aria-labelledby="ld-compare-title">
        <h2 id="ld-compare-title" className="sec">
          Đối chiếu bảng giá đất
        </h2>
        <p className="ld-aside__lead">Giá niêm yết do bên bán khai báo, không phải giá do cơ quan nhà nước xác định.</p>
        <dl className="ld-aside__kv">
          <div>
            <dt>Giá niêm yết</dt>
            <dd className="tn">{formatPriceShort(l.price_vnd)}</dd>
          </div>
          <div>
            <dt>Đơn giá niêm yết</dt>
            <dd className="tn">{formatPricePerM2(l.price_per_m2)}</dd>
          </div>
          <div>
            <dt>Bảng giá đất × hệ số K</dt>
            <dd className="ld-aside__warn">Chưa đối chiếu</dd>
          </div>
        </dl>
        <Link href="/gia-dat" className="h-more">
          Tra cứu bảng giá đất{unit ? ` — ${unitName(unit)}` : ""} →
        </Link>
        <p className="ld-aside__note">
          Khi hồ sơ giao dịch được nộp, hệ thống đối chiếu giá các bên khai báo với bảng giá đất nhân hệ số K. Khai thấp hơn
          bảng giá quá 10% thì hồ sơ được gắn cờ rủi ro và chuyển cán bộ rà soát.
        </p>
      </section>

      <WipBlock
        icon={<ChartLine size={16} />}
        title="AI định giá tham khảo"
        description="Ước lượng giá tham khảo cho thửa đất từ dữ liệu giao dịch đã công bố, đặt cạnh phần đối chiếu bảng giá đất ở trên để người xem tự so sánh. Không thay thế giá do cơ quan nhà nước xác định."
      />

      <section className="cd ld-aside__block" aria-labelledby="ld-loc-title">
        <h2 id="ld-loc-title" className="sec">
          Vị trí
        </h2>
        <p className="ld-aside__lead">
          {unitName(unit)}
          {c?.lat !== undefined && c?.lon !== undefined ? (
            <span className="tn">
              {" "}
              · {coordFmt.format(c.lat)}° B · {coordFmt.format(c.lon)}° Đ
            </span>
          ) : null}
        </p>
        <ButtonLink href="/ban-do" variant="secondary" size="sm" icon={<MapPin size={15} aria-hidden="true" />}>
          Xem bản đồ
        </ButtonLink>
      </section>

      <section className="cd ld-aside__block" aria-labelledby="ld-unit-title">
        <h2 id="ld-unit-title" className="sec">
          Đơn vị xác thực
        </h2>
        <p className="ld-aside__lead">{l.verified_by_agency ?? "Chưa có đơn vị xác thực"}</p>
        {l.contact_phone_masked ? (
          <p className="ld-aside__lead tn">Liên hệ người đăng: {l.contact_phone_masked}</p>
        ) : null}
      </section>
    </aside>
  );
}

"use client";

import { useQuery } from "@tanstack/react-query";
import { useState, type FormEvent } from "react";
import { api } from "@/api/client";
import { ApiError, errorMessage, isPriceReferenceUnavailable, unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { Button, LoadingState } from "@/design";
import { formatArea, formatVnd } from "@/lib/format";
import { landTypeName, useLandTypes } from "../catalog/catalogs";
import { formatK, positionLabel } from "./landPriceView";

const PARCEL_CODE_MAX = 40;

type Props = {
  code: string;
};

function ParcelPriceResult({ code }: Props) {
  const landTypes = useLandTypes();
  const query = useQuery({
    queryKey: ["land-prices", "parcel", code],
    queryFn: () => unwrap(api.pricing.GET("/land-prices/parcel/{parcel_code}", { params: { path: { parcel_code: code } } })),
    retry: false,
  });
  if (query.isPending) return <LoadingState label="Đang tra giá tham chiếu của thửa đất" lines={2} />;
  if (query.isError) {
    const err = query.error;
    // 422 PRICE_REFERENCE_UNAVAILABLE: nêu rõ chưa có giá, không hiển thị số thay thế (docs/04 mục 1.5, QT-C7).
    if (isPriceReferenceUnavailable(err)) {
      return (
        <p className="lp-parcel__msg" role="status">
          {errorMessage(err)} Cán bộ sẽ đối chiếu thủ công khi hồ sơ được nộp; công dân vẫn khai giá được.
        </p>
      );
    }
    const notFound = err instanceof ApiError && err.kind === "not_found";
    return (
      <p className="lp-parcel__msg" role="alert">
        {notFound ? "Không tìm thấy thửa đất. Kiểm tra lại mã thửa trên Giấy chứng nhận." : errorMessage(err)}
      </p>
    );
  }
  const p = query.data.data;
  if (!p) return null;
  return (
    <>
    <dl className="ld-kv-rows lp-parcel__result" aria-label={`Giá tham chiếu thửa ${p.parcel_code}`}>
      <div>
        <dt>Thửa đất</dt>
        <dd className="tn">
          {p.parcel_code} · {formatArea(p.area_m2)} · {landTypeName(landTypes.data?.data, p.land_type?.code, p.land_type?.name)}
        </dd>
      </div>
      <div>
        <dt>Vùng giá, vị trí</dt>
        <dd>
          {p.zone.name} · {positionLabel(p.position_code)}
        </dd>
      </div>
      <div>
        <dt>Giá bảng × hệ số K</dt>
        <dd className="tn">
          {formatVnd(p.price_per_m2)} × {formatK(p.k_coefficient)} = {formatVnd(p.price_after_k_per_m2)} đ/m²
        </dd>
      </div>
      <div>
        <dt>Giá tham chiếu nhà nước</dt>
        <dd className="tn lp-table__k">{formatVnd(p.total_vnd)} đồng</dd>
      </div>
    </dl>
    <MockNote />
    </>
  );
}

/**
 * "Hoặc tra theo thửa đất" (LandPriceLookup.dc.html): GET /land-prices/parcel/{parcel_code}.
 * Giá tham chiếu = giá bảng × K × diện tích; là giá nhà nước, không phải giá thị trường.
 */
export function ParcelPriceLookup() {
  const [draft, setDraft] = useState("");
  const [code, setCode] = useState("");

  function handleSubmit(e: FormEvent<HTMLFormElement>): void {
    e.preventDefault();
    setCode(draft.trim().slice(0, PARCEL_CODE_MAX));
  }

  return (
    <div className="lp-parcel">
      <form className="lp-parcel__form" onSubmit={handleSubmit}>
        <label htmlFor="lp-parcel-price" className="lp-parcel__label">
          Hoặc tra theo thửa đất:
        </label>
        <input
          id="lp-parcel-price"
          className="field__control"
          value={draft}
          onChange={(e) => setDraft(e.target.value)}
          placeholder="Nhập mã thửa đất trên Giấy chứng nhận"
          maxLength={PARCEL_CODE_MAX}
          autoComplete="off"
        />
        <Button type="submit" variant="secondary" size="sm" disabled={draft.trim() === ""}>
          Tra giá thửa
        </Button>
      </form>
      {code ? <ParcelPriceResult key={code} code={code} /> : null}
    </div>
  );
}

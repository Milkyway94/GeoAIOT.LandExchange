"use client";

import { useQuery } from "@tanstack/react-query";
import { useState, type FormEvent } from "react";
import { api } from "@/api/client";
import { ApiError, unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { Button, EmptyState } from "@/design";
import { formatArea } from "@/lib/format";

const PARCEL_CODE_MAX = 40;

/**
 * Khối "Quy hoạch thửa đất" (C-12). Thông tin thửa lấy GET /parcels/{parcel_code} (PublicParcel);
 * GET /map/parcels/{code}/planning trả object chưa đặc tả trường nên chưa dùng
 * (CẦN CHỐT, xem báo cáo T1.10 mục Cần sửa hợp đồng).
 */
export function PlanningLookup() {
  const [draft, setDraft] = useState("");
  const [code, setCode] = useState("");
  const query = useQuery({
    queryKey: ["parcels", code],
    queryFn: () => unwrap(api.landParcel.GET("/parcels/{parcel_code}", { params: { path: { parcel_code: code } } })),
    enabled: code !== "",
    retry: false,
  });

  function handleSubmit(e: FormEvent<HTMLFormElement>): void {
    e.preventDefault();
    setCode(draft.trim().slice(0, PARCEL_CODE_MAX));
  }

  const notFound = query.error instanceof ApiError && query.error.kind === "not_found";
  return (
    <section id="quy-hoach" className="cd p-side" aria-labelledby="lp-plan-title">
      <h2 id="lp-plan-title" className="sec">
        Quy hoạch thửa đất
      </h2>
      <form className="lp-plan__form" onSubmit={handleSubmit}>
        <label htmlFor="lp-parcel" className="field__label">
          Mã thửa đất
        </label>
        <div className="lp-plan__row">
          <input
            id="lp-parcel"
            className="field__control"
            value={draft}
            onChange={(e) => setDraft(e.target.value)}
            placeholder="Nhập mã thửa trên Giấy chứng nhận"
            maxLength={PARCEL_CODE_MAX}
            autoComplete="off"
          />
          <Button type="submit" size="sm" disabled={draft.trim() === ""}>
            Tra cứu
          </Button>
        </div>
      </form>
      {code === "" ? (
        <p className="p-side__note">Nhập mã thửa để xem mục đích sử dụng và tình trạng quy hoạch.</p>
      ) : notFound ? (
        <EmptyState title="Không tìm thấy thửa đất" reason="Kiểm tra lại mã thửa trên Giấy chứng nhận." />
      ) : (
        <QueryBlock query={query} blockName="Thông tin thửa đất">
          {(d) => {
            const p = d.data;
            return (
              <>
                <dl className="ld-kv-rows">
                  <div>
                    <dt>Phường, xã</dt>
                    <dd>{p?.admin_unit?.name ?? "—"}</dd>
                  </div>
                  <div>
                    <dt>Diện tích</dt>
                    <dd className="tn">{formatArea(p?.area_m2)}</dd>
                  </div>
                  <div>
                    <dt>Mục đích sử dụng</dt>
                    <dd>{p?.land_type?.name ?? "—"}</dd>
                  </div>
                  <div>
                    <dt>Quy hoạch</dt>
                    <dd>{p?.planning_status ?? "—"}</dd>
                  </div>
                </dl>
                <MockNote />
              </>
            );
          }}
        </QueryBlock>
      )}
    </section>
  );
}

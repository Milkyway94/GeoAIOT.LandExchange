"use client";

import { useQuery } from "@tanstack/react-query";
import { useState, type FormEvent } from "react";
import { api } from "@/api/client";
import { ApiError, unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { Button, EmptyState } from "@/design";
import { formatArea, unitName } from "@/lib/format";

const PARCEL_CODE_MAX = 40;

/**
 * Kết luận quy hoạch từ ParcelPlanning (task T1.C6). is_affected null là chưa có dữ liệu, không bao giờ
 * hiển thị thành "không vướng quy hoạch". Loại quy hoạch, tên dự án chưa có nguồn (CẦN CHỐT: T1.9-PLANNING-LAYER).
 */
export function planningVerdict(p: { is_affected?: boolean | null; planning_affected_area_m2?: number | null } | undefined): string {
  if (p?.is_affected === true) {
    return `Vướng quy hoạch${p.planning_affected_area_m2 ? `, diện tích ảnh hưởng ${formatArea(p.planning_affected_area_m2)}` : ""}`;
  }
  if (p?.is_affected === false) return "Không vướng quy hoạch";
  return "Chưa có dữ liệu quy hoạch";
}

function PlanningRow({ code }: { code: string }) {
  const query = useQuery({
    queryKey: ["map", "planning", code],
    queryFn: () => unwrap(api.landParcel.GET("/map/parcels/{parcel_code}/planning", { params: { path: { parcel_code: code } } })),
    retry: false,
  });
  const p = query.data?.data;
  const text = query.isPending ? "Đang tra…" : query.isError ? "Không tra được thông tin quy hoạch" : planningVerdict(p);
  return (
    <>
      <div>
        <dt>Quy hoạch</dt>
        <dd>{text}</dd>
      </div>
      {p?.planning_status ? (
        <div>
          <dt>Ghi chú quy hoạch (VNPT iLIS)</dt>
          <dd>{p.planning_status}</dd>
        </div>
      ) : null}
    </>
  );
}

/**
 * Khối "Quy hoạch thửa đất" (C-12). Thông tin thửa lấy GET /parcels/{parcel_code} (PublicParcel), tình trạng
 * quy hoạch lấy GET /map/parcels/{parcel_code}/planning (ParcelPlanning).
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
                    <dd>{unitName(p?.admin_unit)}</dd>
                  </div>
                  <div>
                    <dt>Diện tích</dt>
                    <dd className="tn">{formatArea(p?.area_m2)}</dd>
                  </div>
                  <div>
                    <dt>Mục đích sử dụng</dt>
                    <dd>{p?.land_type?.name ?? "—"}</dd>
                  </div>
                  <PlanningRow code={code} />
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

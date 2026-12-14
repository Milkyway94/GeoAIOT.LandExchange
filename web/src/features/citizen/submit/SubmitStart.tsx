"use client";

import { useMutation, useQuery } from "@tanstack/react-query";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import { Badge, Button, ButtonLink, EmptyState } from "@/design";
import { formatArea } from "@/lib/format";
import { submitGate, tradeStatusView } from "../parcels/parcelView";
import { CitizenBlock } from "../shared/CitizenBlock";
import { SUBMIT_CASE_TYPES, SUBMIT_CASE_TYPE_LABEL, type SubmitCaseType } from "./submitView";

function newIdempotencyKey(): string {
  return typeof crypto !== "undefined" && "randomUUID" in crypto ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`;
}

function CaseTypeChoice({ parcelCode, initialType }: { parcelCode: string; initialType: string | null }) {
  const router = useRouter();
  // Hình thức chọn sẵn từ C-17 (?hinh_thuc=); chỉ nhận hai giá trị của màn này.
  const [type, setType] = useState<SubmitCaseType | null>(initialType === "transfer" || initialType === "gift" ? initialType : null);
  // Một khoá cho mỗi lần mở bước: bấm lại không tạo hai hồ sơ nháp.
  const [idemKey] = useState(newIdempotencyKey);
  const allowed = useQuery({
    queryKey: ["allowed-case-types", parcelCode],
    queryFn: () =>
      unwrap(api.transaction.GET("/me/parcels/{parcel_code}/allowed-case-types", { params: { path: { parcel_code: parcelCode } } })),
  });
  const create = useMutation({
    mutationFn: (t: SubmitCaseType) =>
      unwrap(
        api.transaction.POST("/cases", {
          params: { header: { "Idempotency-Key": idemKey } },
          body: { parcel_code: parcelCode, case_type: t },
        }),
      ),
    onSuccess: (r) => {
      if (r.data?.id) router.replace(`/ho-so/tao?ho_so=${encodeURIComponent(r.data.id)}&buoc=2`);
    },
  });
  return (
    <section className="cd sb-sec" aria-labelledby="sb-type">
      <h2 id="sb-type" className="cc-h3">
        Hình thức giao dịch
      </h2>
      <CitizenBlock query={allowed} blockName="Hình thức giao dịch" forbiddenWhat="tạo hồ sơ trên thửa đất này">
        {(d) => (
          <fieldset className="sb-types">
            <legend className="sr-only">Chọn hình thức</legend>
            {SUBMIT_CASE_TYPES.map((t) => {
              const row = d.data?.allowed?.find((a) => a.case_type === t);
              const ok = row?.allowed === true;
              return (
                <label key={t} className={ok ? "sb-type" : "sb-type is-disabled"}>
                  <input type="radio" name="case_type" value={t} disabled={!ok} checked={type === t} onChange={() => setType(t)} />
                  <span>
                    <strong>{SUBMIT_CASE_TYPE_LABEL[t]}</strong>
                    {!ok ? (
                      <span className="sb-type__why">
                        {row?.reason ?? "Hình thức này chưa mở được trên thửa đất."}
                        {row?.blocking_case_code ? ` (hồ sơ ${row.blocking_case_code})` : ""}
                      </span>
                    ) : null}
                  </span>
                </label>
              );
            })}
          </fieldset>
        )}
      </CitizenBlock>
      {create.isError ? (
        <p className="field__error" role="alert">
          {errorMessage(create.error)}
        </p>
      ) : null}
      <div className="sb-actions">
        <ButtonLink href="/ho-so/chon-hinh-thuc" variant="secondary">
          Quay lại
        </ButtonLink>
        <Button disabled={!type || create.isPending} onClick={() => type && create.mutate(type)}>
          {create.isPending ? "Đang tạo hồ sơ nháp…" : "Tạo hồ sơ nháp và tiếp tục"}
        </Button>
      </div>
    </section>
  );
}

/** Bước 1: chọn thửa (nếu chưa có ?thua=) rồi chọn hình thức. Tạo hồ sơ nháp bằng POST /cases kèm Idempotency-Key. */
export function SubmitStart({ parcelCode, initialType = null }: { parcelCode: string | null; initialType?: string | null }) {
  const router = useRouter();
  const parcels = useQuery({
    queryKey: ["me-parcels"],
    queryFn: () => unwrap(api.landParcel.GET("/me/parcels", { params: { query: { page: 1, page_size: 50 } } })),
  });
  return (
    <>
      <section className="cd sb-sec" aria-labelledby="sb-parcel">
        <h2 id="sb-parcel" className="cc-h3">
          Thửa đất
        </h2>
        <CitizenBlock
          query={parcels}
          blockName="Thửa đất của tôi"
          forbiddenWhat="xem thửa đất"
          isEmpty={(d) => (d.data ?? []).length === 0}
          empty={{
            title: "Chưa có thửa đất nào đứng tên bạn",
            reason: "Chỉ nộp được hồ sơ trên thửa đất đã số hoá và đứng tên bạn. Xem mục Thửa đất của tôi để gửi yêu cầu đối chiếu.",
          }}
        >
          {(d) => (
            <ul className="sb-parcels">
              {(d.data ?? []).map((p) => {
                const gate = submitGate(p);
                const view = tradeStatusView(p.trade_status);
                const selected = p.parcel_code === parcelCode;
                return (
                  <li key={p.id} className={selected ? "sb-parcel is-selected" : "sb-parcel"}>
                    <label>
                      <input
                        type="radio"
                        name="parcel"
                        checked={selected}
                        disabled={!gate.allowed}
                        onChange={() => router.replace(`/ho-so/tao?thua=${encodeURIComponent(p.parcel_code)}`)}
                      />
                      <span className="sb-parcel__body">
                        <span className="mono">{p.parcel_code}</span>
                        <span>{p.address_text ?? "—"}</span>
                        <span className="cc-muted tn">
                          {formatArea(p.area_m2)} · {p.land_type?.name ?? p.land_type?.code ?? "—"}
                        </span>
                        {!gate.allowed ? <span className="sb-type__why">{gate.reason}</span> : null}
                      </span>
                      <Badge tone={view.tone}>{view.label}</Badge>
                    </label>
                  </li>
                );
              })}
            </ul>
          )}
        </CitizenBlock>
      </section>
      {parcelCode ? (
        <CaseTypeChoice key={parcelCode} parcelCode={parcelCode} initialType={initialType} />
      ) : (
        <EmptyState title="Chọn thửa đất để tiếp tục" reason="Hình thức giao dịch mở được tuỳ theo tình trạng của từng thửa." />
      )}
    </>
  );
}

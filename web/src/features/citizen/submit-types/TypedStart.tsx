"use client";

import { useMutation } from "@tanstack/react-query";
import { usePathname, useRouter } from "next/navigation";
import { type FormEvent, useState } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import { Badge, Button, ButtonLink, EmptyState, TextField } from "@/design";
import { CASE_TYPE_LABEL } from "@/features/cases/caseListView";
import { formatArea } from "@/lib/format";
import { tradeStatusView } from "../parcels/parcelView";
import { CitizenBlock } from "../shared/CitizenBlock";
import { useAllowedCaseTypes, useMyParcels } from "./queries";
import { ScopeFields } from "./ScopeFields";
import { AREA_DECIMALS, fromApiNumber, validateScope, type ScopeValue, type TypedCaseType } from "./typeView";

function newIdempotencyKey(): string {
  return typeof crypto !== "undefined" && "randomUUID" in crypto ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`;
}

const NOUN: Readonly<Record<TypedCaseType, string>> = { mortgage: "thế chấp", lease: "cho thuê", inheritance: "thừa kế" };

interface CreateProps {
  caseType: TypedCaseType;
  parcelCode: string;
}

/** Kết luận mở được hay không trên thửa đã chọn và nút tạo hồ sơ nháp (POST /cases kèm Idempotency-Key). */
function CreateDraft({ caseType, parcelCode }: CreateProps) {
  const router = useRouter();
  const pathname = usePathname();
  const allowed = useAllowedCaseTypes(parcelCode);
  const [idemKey] = useState(newIdempotencyKey);
  const [scope, setScope] = useState<ScopeValue>({ isPartial: true, area: "", description: "" });
  const [scopeErrors, setScopeErrors] = useState<{ area?: string; description?: string }>({});
  const row = allowed.data?.data?.allowed?.find((a) => a.case_type === caseType);
  const requiresPartial = row?.requires_partial === true;
  const maxUnits = fromApiNumber(row?.max_partial_area_m2 ?? allowed.data?.data?.remaining_partial_area_m2, AREA_DECIMALS);
  const create = useMutation({
    mutationFn: (partial: ReturnType<typeof validateScope>["fields"] | null) =>
      unwrap(
        api.transaction.POST("/cases", {
          params: { header: { "Idempotency-Key": idemKey } },
          body: { parcel_code: parcelCode, case_type: caseType, ...(partial ?? {}) },
        }),
      ),
    onSuccess: (r) => {
      if (r.data?.id) router.replace(`${pathname}?ho_so=${encodeURIComponent(r.data.id)}&buoc=2`);
    },
  });
  function onSubmit(e: FormEvent) {
    e.preventDefault();
    if (!requiresPartial) {
      create.mutate(null);
      return;
    }
    const v = validateScope(scope, maxUnits);
    setScopeErrors(v.errors);
    if (Object.keys(v.errors).length === 0) create.mutate(v.fields);
  }
  return (
    <form className="cd sb-sec" onSubmit={onSubmit} noValidate aria-labelledby="st-open">
      <h2 id="st-open" className="cc-h3">
        Hình thức {NOUN[caseType]} trên thửa <span className="mono">{parcelCode}</span>
      </h2>
      <CitizenBlock query={allowed} blockName="Hình thức giao dịch" forbiddenWhat="tạo hồ sơ trên thửa đất này">
        {() =>
          row?.allowed ? (
            <>
              <p className="st-card__verdict is-ok">Thửa {parcelCode} mở được hình thức {NOUN[caseType]}.</p>
              {requiresPartial ? (
                <>
                  <p className="cc-sub">Thửa đang có hồ sơ một phần khác nên hồ sơ này phải là hồ sơ một phần thửa, khai ngay từ bước này.</p>
                  <ScopeFields
                    idPrefix="st-start"
                    noun={NOUN[caseType]}
                    value={scope}
                    onChange={setScope}
                    parcelAreaM2={allowed.data?.data?.area_m2 ?? 0}
                    maxUnits={maxUnits}
                    wholeDisabledReason="Không chọn được vì thửa đang có hồ sơ một phần khác"
                    errors={scopeErrors}
                  />
                </>
              ) : null}
            </>
          ) : (
            <p className={caseType === "inheritance" ? "st-card__verdict is-na" : "st-card__verdict is-warn"}>
              {row?.reason ?? `Hình thức ${NOUN[caseType]} chưa mở được trên thửa đất.`}
              {row?.blocking_case_code ? <> (hồ sơ <span className="mono">{row.blocking_case_code}</span>)</> : null}
            </p>
          )
        }
      </CitizenBlock>
      {create.isError ? (
        <p className="field__error" role="alert">
          {errorMessage(create.error)}
        </p>
      ) : null}
      <div className="sb-actions">
        <ButtonLink href={`/ho-so/chon-hinh-thuc?thua=${encodeURIComponent(parcelCode)}`} variant="secondary">
          Quay lại chọn hình thức
        </ButtonLink>
        <Button type="submit" disabled={!row?.allowed || create.isPending || !allowed.isSuccess}>
          {create.isPending ? "Đang tạo hồ sơ nháp…" : "Tạo hồ sơ nháp và tiếp tục"}
        </Button>
      </div>
    </form>
  );
}

/** Thửa di sản không đứng tên người khai: nhập mã thửa ghi trên Giấy chứng nhận của người để lại di sản. */
function InheritanceParcelInput() {
  const router = useRouter();
  const pathname = usePathname();
  const [code, setCode] = useState("");
  const [error, setError] = useState<string | undefined>();
  return (
    <form
      className="st-inh-parcel"
      onSubmit={(e) => {
        e.preventDefault();
        const v = code.trim();
        if (!v) {
          setError("Nhập mã thửa đất ghi trên Giấy chứng nhận của người để lại di sản.");
          return;
        }
        setError(undefined);
        router.replace(`${pathname}?thua=${encodeURIComponent(v)}`);
      }}
    >
      {/* CẦN CHỐT: T3.5-INHERITANCE-PARCEL — /me/parcels chỉ trả thửa đứng tên người khai; chưa có đường tra thửa di sản. */}
      <TextField
        id="st-inh-code"
        label="Mã thửa di sản"
        value={code}
        onChange={(e) => setCode(e.target.value)}
        error={error}
        hint="Thửa di sản đứng tên người để lại di sản nên không nằm trong danh sách thửa đất của bạn."
      />
      <Button type="submit" variant="secondary">
        Chọn thửa này
      </Button>
    </form>
  );
}

interface TypedStartProps {
  caseType: TypedCaseType;
  parcelCode: string | null;
}

/** Bước 1 của C-18..C-20: chọn thửa đất rồi tạo hồ sơ nháp. Hình thức mở được hay không do allowed-case-types quyết định. */
export function TypedStart({ caseType, parcelCode }: TypedStartProps) {
  const router = useRouter();
  const pathname = usePathname();
  const parcels = useMyParcels();
  const inheritance = caseType === "inheritance";
  return (
    <>
      <section className="cd sb-sec" aria-labelledby="st-pick">
        <h2 id="st-pick" className="cc-h3">
          {inheritance ? "Chọn thửa di sản" : "Chọn thửa đất"}
        </h2>
        {inheritance ? <InheritanceParcelInput /> : null}
        <CitizenBlock
          query={parcels}
          blockName="Thửa đất của tôi"
          forbiddenWhat="xem thửa đất"
          isEmpty={(d) => !inheritance && (d.data ?? []).length === 0}
          empty={{
            title: `Không có thửa đất nào để mở hình thức ${CASE_TYPE_LABEL[caseType].toLowerCase()}`,
            reason: "Chỉ nộp được hồ sơ trên thửa đất đã số hoá và đứng tên bạn.",
            action: (
              <ButtonLink href="/ho-so/chon-hinh-thuc" size="sm">
                Về chọn hình thức giao dịch
              </ButtonLink>
            ),
          }}
        >
          {(d) => (
            <ul className="sb-parcels">
              {(d.data ?? []).map((p) => {
                const view = tradeStatusView(p.trade_status);
                const selected = p.parcel_code === parcelCode;
                const blocked = p.sync_status !== "matched" || p.trade_status === "locked" || p.trade_status === "not_digitized";
                return (
                  <li key={p.id} className={selected ? "sb-parcel is-selected" : "sb-parcel"}>
                    <label>
                      <input
                        type="radio"
                        name="parcel"
                        checked={selected}
                        disabled={blocked}
                        onChange={() => router.replace(`${pathname}?thua=${encodeURIComponent(p.parcel_code)}`)}
                      />
                      <span className="sb-parcel__body">
                        <span className="mono">{p.parcel_code}</span>
                        <span>{p.address_text ?? "—"}</span>
                        <span className="cc-muted tn">
                          {formatArea(p.area_m2)} · {p.land_type?.name ?? p.land_type?.code ?? "—"}
                        </span>
                        {blocked ? <span className="sb-type__why">{p.trade_status_reason ?? "Thửa đất chưa nộp hồ sơ được."}</span> : null}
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
        <CreateDraft key={parcelCode} caseType={caseType} parcelCode={parcelCode} />
      ) : (
        <EmptyState title="Chọn thửa đất để tiếp tục" reason={`Hình thức ${NOUN[caseType]} mở được tuỳ theo tình trạng của từng thửa.`} />
      )}
    </>
  );
}

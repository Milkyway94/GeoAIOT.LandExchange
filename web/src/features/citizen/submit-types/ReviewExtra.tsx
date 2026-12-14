"use client";

import type { ReactNode } from "react";
import type { components } from "@/api/generated/transaction-service";
import { formatArea, formatDate, formatVnd } from "@/lib/format";
import { useMe } from "../session/useCitizenSession";
import { creatorHeir, creatorShareUnits, heirRowsFromParties, heirTotal } from "./heirs";
import { AREA_DECIMALS, formatAreaUnits, formatPctUnits, fromApiNumber, partiesOf, type ShareTotal, type TypedCaseType } from "./typeView";

type Detail = components["schemas"]["CitizenCaseDetail"];

const RENT_CYCLE: Readonly<Record<string, string>> = {
  monthly: "Một tháng một lần",
  quarterly: "Ba tháng một lần",
  yearly: "Một năm một lần",
  lump_sum: "Trả một lần cho cả thời hạn",
};

/** Tổng phần nhận đã lưu của hồ sơ thừa kế (dùng ở bước xem lại và cột phải). */
export function useSavedShareTotal(detail: Detail): { total: ShareTotal; parcelUnits: number } {
  const me = useMe();
  const meMasked = me.data?.data?.national_id_masked ?? null;
  const mode = detail.inheritance_detail?.share_mode ?? "percentage";
  const parcelUnits = fromApiNumber(detail.parcel?.area_m2, AREA_DECIMALS) ?? 0;
  const creator = creatorHeir(detail.parties, meMasked);
  const total = heirTotal(heirRowsFromParties(detail.parties, meMasked, mode), creatorShareUnits(creator, mode), Boolean(creator), mode, parcelUnits);
  return { total, parcelUnits };
}

function Row({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div>
      <dt className="lb">{label}</dt>
      <dd className="vl">{children}</dd>
    </div>
  );
}

function scopeText(d: Detail): string {
  return d.is_partial ? `Một phần · ${formatArea(d.partial_area_m2)}${d.partial_description ? ` · ${d.partial_description}` : ""}` : "Toàn bộ thửa";
}

function InheritanceRows({ detail }: { detail: Detail }) {
  const { total } = useSavedShareTotal(detail);
  const decedent = partiesOf(detail.parties, "decedent")[0];
  const heirs = partiesOf(detail.parties, "heir");
  return (
    <>
      <Row label="Người để lại di sản">{decedent ? `${decedent.full_name ?? ""} · ${decedent.national_id_masked ?? ""}` : "Chưa khai"}</Row>
      <Row label="Căn cứ">{detail.inheritance_detail ? (detail.inheritance_detail.basis === "will" ? "Theo di chúc" : "Theo pháp luật") : "Chưa khai"}</Row>
      <Row label="Người nhận">
        {heirs.length} người · tổng {formatPctUnits(total.pctUnits)} ({formatAreaUnits(total.areaUnits)})
      </Row>
    </>
  );
}

/** Dòng thông tin riêng theo hình thức ở bước 4 "Xem lại và phí". */
export function ReviewExtra({ detail, caseType }: { detail: Detail; caseType: TypedCaseType }) {
  if (caseType === "mortgage") {
    const m = detail.mortgage_detail;
    return (
      <>
        <Row label="Bên nhận thế chấp">{m?.credit_institution_name ?? "Chưa khai"}</Row>
        <Row label="Số tiền được bảo đảm">{m ? formatVnd(m.secured_amount_vnd) : "Chưa khai"}</Row>
        <Row label="Thời hạn">{m ? `${formatDate(m.term_from)} – ${m.term_to ? formatDate(m.term_to) : (m.term_note ?? "theo nghĩa vụ được bảo đảm")}` : "Chưa khai"}</Row>
        <Row label="Phạm vi thế chấp">{scopeText(detail)}</Row>
      </>
    );
  }
  if (caseType === "lease") {
    const l = detail.lease_detail;
    const lessee = partiesOf(detail.parties, "lessee")[0];
    return (
      <>
        <Row label="Bên thuê">{lessee?.full_name ?? "Chưa khai"}</Row>
        <Row label="Thời hạn thuê">{l ? `${formatDate(l.lease_from)} – ${formatDate(l.lease_to)}` : "Chưa khai"}</Row>
        <Row label="Giá thuê">{l ? `${formatVnd(l.rent_amount_vnd)} · ${RENT_CYCLE[l.rent_cycle] ?? l.rent_cycle}` : "Chưa khai"}</Row>
        <Row label="Phần đất cho thuê">{scopeText(detail)}</Row>
      </>
    );
  }
  return <InheritanceRows detail={detail} />;
}

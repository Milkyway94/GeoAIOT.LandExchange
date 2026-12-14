"use client";

import { Plus, Trash2 } from "lucide-react";
import { type FormEvent, useEffect, useState } from "react";
import type { components } from "@/api/generated/transaction-service";
import { Badge, Button, TextField } from "@/design";
import { useMe } from "../session/useCitizenSession";
import { creatorHeir, creatorShareUnits, heirRowsFromParties, heirTotal, rowShareUnits, validateHeirs, type HeirRow } from "./heirs";
import { SaveBar } from "./SaveBar";
import { ShareTotalBlock } from "./ShareTotalBlock";
import { AREA_DECIMALS, NATIONAL_ID_PATTERN, areaOfPct, formatAreaUnits, formatPctUnits, fromApiNumber, partiesOf, pctOfArea, type ShareMode } from "./typeView";
import { useDraftSave } from "./useDraftSave";

type Detail = components["schemas"]["CitizenCaseDetail"];
type Basis = components["schemas"]["InheritanceBasis"];

interface FormProps {
  detail: Detail;
  onDirty: (dirty: boolean) => void;
  onNext: () => void;
}

let rowSeq = 0;
const newRow = (): HeirRow => {
  rowSeq += 1;
  return { key: `new-${rowSeq}`, nationalId: "", masked: null, fullName: null, relation: "", share: "" };
};

interface HeirTableProps {
  rows: readonly HeirRow[];
  mode: ShareMode;
  parcelUnits: number;
  creator: { name: string; masked: string | null; relation: string | null; units: number } | null;
  errors: Record<string, { nationalId?: string; share?: string }>;
  onChange: (key: string, patch: Partial<HeirRow>) => void;
  onRemove: (key: string) => void;
}

function equivalent(units: number | null, mode: ShareMode, parcelUnits: number): string {
  if (units === null) return "—";
  return mode === "percentage" ? formatAreaUnits(areaOfPct(units, parcelUnits)) : formatPctUnits(pctOfArea(units, parcelUnits));
}

function HeirTable({ rows, mode, parcelUnits, creator, errors, onChange, onRemove }: HeirTableProps) {
  const shareLabel = mode === "percentage" ? "Phần được nhận (%)" : "Phần được nhận (m²)";
  return (
    <div className="table-wrap st-heirs-wrap">
      <table className="table st-heirs">
        <caption className="sr-only">Danh sách người nhận thừa kế</caption>
        <thead>
          <tr>
            <th scope="col">Người nhận</th>
            <th scope="col">Quan hệ với người để lại di sản</th>
            <th scope="col">{shareLabel}</th>
            <th scope="col">{mode === "percentage" ? "Diện tích tương ứng" : "Tỷ lệ tương ứng"}</th>
            <th scope="col">
              <span className="sr-only">Thao tác</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {creator ? (
            <tr className="st-heirs__me">
              <td data-label="Người nhận">
                <strong>{creator.name}</strong> <Badge tone="i">Người khai hồ sơ</Badge>
                <span className="mono cc-sub">{creator.masked}</span>
              </td>
              <td data-label="Quan hệ">{creator.relation ?? "—"}</td>
              <td data-label={shareLabel} className="tn">
                {creator.units > 0 ? (mode === "percentage" ? formatPctUnits(creator.units) : formatAreaUnits(creator.units)) : "Chưa khai"}
              </td>
              <td data-label="Tương ứng" className="tn">
                {creator.units > 0 ? equivalent(creator.units, mode, parcelUnits) : "—"}
              </td>
              <td />
            </tr>
          ) : null}
          {rows.map((r, i) => {
            const units = rowShareUnits(r, mode);
            const err = errors[r.key] ?? {};
            return (
              <tr key={r.key}>
                <td data-label="Người nhận">
                  {r.fullName ? <span className="cc-sub">{r.fullName}</span> : null}
                  <TextField
                    id={`st-heir-id-${r.key}`}
                    dense
                    label={`Số định danh người nhận ${i + 1}`}
                    inputMode="numeric"
                    autoComplete="off"
                    placeholder={r.masked ?? "12 chữ số"}
                    value={r.nationalId}
                    onChange={(e) => onChange(r.key, { nationalId: e.target.value.replace(/[^0-9]/g, "").slice(0, 12) })}
                    error={err.nationalId}
                    hint={NATIONAL_ID_PATTERN.test(r.nationalId) || r.masked ? "Đối chiếu với VNeID" : undefined}
                  />
                </td>
                <td data-label="Quan hệ">
                  <TextField
                    id={`st-heir-rel-${r.key}`}
                    dense
                    label={`Quan hệ của người nhận ${i + 1}`}
                    value={r.relation}
                    onChange={(e) => onChange(r.key, { relation: e.target.value })}
                  />
                </td>
                <td data-label={shareLabel}>
                  <TextField
                    id={`st-heir-share-${r.key}`}
                    dense
                    label={`Phần của người nhận ${i + 1}`}
                    inputMode="decimal"
                    value={r.share}
                    onChange={(e) => onChange(r.key, { share: e.target.value })}
                    error={err.share}
                  />
                </td>
                <td data-label="Tương ứng" className="tn">
                  {equivalent(units, mode, parcelUnits)}
                </td>
                <td>
                  <Button type="button" variant="secondary" size="sm" onClick={() => onRemove(r.key)} aria-label={`Xoá người nhận ${i + 1}`}>
                    <Trash2 size={14} aria-hidden="true" /> Xoá
                  </Button>
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

/** C-19 bước 2 — Người nhận thừa kế: người để lại di sản, căn cứ, danh sách người nhận, tổng đúng 100% (SubmitInheritance.dc.html). */
export function InheritanceForm({ detail, onDirty, onNext }: FormProps) {
  const me = useMe();
  const meMasked = me.data?.data?.national_id_masked ?? null;
  const idt = detail.inheritance_detail ?? null;
  const decedent = partiesOf(detail.parties, "decedent")[0] ?? null;
  const parcelUnits = fromApiNumber(detail.parcel?.area_m2, AREA_DECIMALS) ?? 0;
  const [mode, setMode] = useState<ShareMode>(idt?.share_mode ?? "percentage");
  const [rows, setRows] = useState<HeirRow[]>(() => heirRowsFromParties(detail.parties, meMasked, idt?.share_mode ?? "percentage"));
  const [decedentId, setDecedentId] = useState("");
  const [basis, setBasis] = useState<Basis>(idt?.basis ?? "law");
  const [willNo, setWillNo] = useState(idt?.will_document_no ?? "");
  const [willNotary, setWillNotary] = useState(idt?.will_notary_organization ?? "");
  const [declNo, setDeclNo] = useState(idt?.declaration_document_no ?? "");
  const [partiesDirty, setPartiesDirty] = useState(false);
  const [dirty, setDirty] = useState(false);
  const [errors, setErrors] = useState<{ decedent?: string; willNo?: string; heirs?: string }>({});
  const [rowErrors, setRowErrors] = useState<Record<string, { nationalId?: string; share?: string }>>({});
  const { save, precheck } = useDraftSave(detail);
  useEffect(() => onDirty(dirty), [dirty, onDirty]);
  // Dòng người khai chỉ nhận ra được khi GET /me về; dựng lại danh sách lúc đó nếu chưa sửa gì.
  useEffect(() => {
    if (meMasked && !partiesDirty) setRows(heirRowsFromParties(detail.parties, meMasked, mode));
  }, [meMasked, detail.parties, mode, partiesDirty]);

  const creatorParty = creatorHeir(detail.parties, meMasked);
  const creatorUnits = creatorShareUnits(creatorParty, mode);
  const total = heirTotal(rows, creatorUnits, Boolean(creatorParty), mode, parcelUnits);
  const savedTotal = heirTotal(heirRowsFromParties(detail.parties, meMasked, mode), creatorUnits, Boolean(creatorParty), mode, parcelUnits);

  function editRows(fn: (rs: HeirRow[]) => HeirRow[]) {
    setRows(fn);
    setPartiesDirty(true);
    setDirty(true);
  }
  const touch =
    <T,>(fn: (v: T) => void) =>
    (v: T) => {
      fn(v);
      setDirty(true);
    };

  function onSubmit(e: FormEvent) {
    e.preventDefault();
    const found: typeof errors = {};
    const needParties = partiesDirty || decedentId !== "" || !decedent;
    if (needParties && !NATIONAL_ID_PATTERN.test(decedentId)) {
      found.decedent = decedent
        ? "Nhập lại số định danh đầy đủ của người để lại di sản: hệ thống chỉ trả số đã che, cần nhập lại khi lưu thay đổi danh sách."
        : "Số định danh cá nhân của người để lại di sản gồm 12 chữ số.";
    }
    if (basis === "will" && !willNo.trim()) found.willNo = "Nhập số, ký hiệu di chúc.";
    const heirs = needParties ? validateHeirs(rows, mode) : { rowErrors: {}, parties: [] };
    if (needParties && rows.length === 0 && !creatorParty) found.heirs = "Thêm ít nhất một người nhận thừa kế.";
    setErrors(found);
    setRowErrors(heirs.rowErrors);
    if (Object.keys(found).length > 0 || heirs.parties === null) return;
    const patch = needParties
      ? { parties: [{ role: "decedent" as const, party_kind: "citizen" as const, national_id: decedentId }, ...heirs.parties] }
      : null;
    save.mutate(
      {
        patch,
        detail: {
          kind: "inheritance",
          build: (fresh) => ({
            decedent_party_id: partiesOf(fresh.parties, "decedent")[0]?.id ?? "",
            basis,
            will_document_no: basis === "will" ? willNo.trim() : null,
            will_notary_organization: basis === "will" ? willNotary.trim() || null : null,
            declaration_document_no: declNo.trim() || null,
            share_mode: mode,
          }),
        },
      },
      {
        onSuccess: () => {
          setDirty(false);
          setPartiesDirty(false);
          setDecedentId("");
        },
      },
    );
  }

  const blockReason = savedTotal.ok ? null : "Tổng phần được nhận đã lưu chưa bằng đúng 100% diện tích thửa đất nên chưa tiếp tục được.";

  return (
    <form className="cd sb-sec" onSubmit={onSubmit} noValidate aria-labelledby="st-inh">
      <h2 id="st-inh" className="cc-h3">
        Người nhận thừa kế
      </h2>
      <fieldset className="ac-fs">
        <legend className="cc-h4">Người để lại di sản</legend>
        <p className="cc-sub">Thông tin lấy từ Cơ sở dữ liệu quốc gia về dân cư và hồ sơ địa chính. Bạn chỉ cần nộp giấy chứng tử để cơ quan đối chiếu.</p>
        {decedent ? (
          <dl className="sb-review">
            <div>
              <dt className="lb">Họ và tên</dt>
              <dd className="vl">{decedent.full_name}</dd>
            </div>
            <div>
              <dt className="lb">Số định danh cá nhân</dt>
              <dd className="vl mono">{decedent.national_id_masked ?? "—"}</dd>
            </div>
          </dl>
        ) : null}
        <TextField
          id="st-decedent"
          label="Số định danh cá nhân của người để lại di sản"
          required={!decedent}
          inputMode="numeric"
          autoComplete="off"
          value={decedentId}
          onChange={(e) => touch(setDecedentId)(e.target.value.replace(/[^0-9]/g, "").slice(0, 12))}
          error={errors.decedent}
        />
      </fieldset>
      <fieldset className="ac-fs">
        <legend className="cc-h4">Căn cứ thừa kế</legend>
        <div className="st-scope__opts">
          <label className="st-opt">
            <input type="radio" name="st-basis" checked={basis === "law"} onChange={() => touch(setBasis)("law")} />
            <span>
              <strong>Theo pháp luật</strong>
              <span className="cc-sub">Không có di chúc; có văn bản phân chia di sản đã công chứng</span>
            </span>
          </label>
          <label className="st-opt">
            <input type="radio" name="st-basis" checked={basis === "will"} onChange={() => touch(setBasis)("will")} />
            <span>
              <strong>Theo di chúc</strong>
              <span className="cc-sub">Có di chúc hợp pháp</span>
            </span>
          </label>
        </div>
        <div className="st-grid2">
          {basis === "will" ? (
            <>
              <TextField id="st-will-no" label="Số, ký hiệu di chúc" required value={willNo} onChange={(e) => touch(setWillNo)(e.target.value)} error={errors.willNo} />
              <TextField id="st-will-notary" label="Tổ chức công chứng di chúc" value={willNotary} onChange={(e) => touch(setWillNotary)(e.target.value)} />
            </>
          ) : null}
          <TextField id="st-decl-no" label="Số văn bản phân chia di sản đã công chứng" value={declNo} onChange={(e) => touch(setDeclNo)(e.target.value)} />
        </div>
      </fieldset>
      <p className="cd st-info sb-note">
        Bạn không phải nộp giấy tờ nhân thân. Số định danh cá nhân của từng người nhận được hệ thống đối chiếu với VNeID, nên không ai
        phải nộp giấy tờ nhân thân.
      </p>
      <fieldset className="ac-fs">
        <legend className="cc-h4">Người nhận thừa kế</legend>
        <div className="st-mode" role="group" aria-label="Cách chia phần">
          <span className="lb">Cách chia phần:</span>
          <label className="cc-radio">
            <input
              type="radio"
              name="st-mode"
              checked={mode === "percentage"}
              onChange={() => {
                setMode("percentage");
                editRows((rs) => rs.map((r) => ({ ...r, share: "" })));
              }}
            />
            Theo tỷ lệ phần trăm
          </label>
          <label className="cc-radio">
            <input
              type="radio"
              name="st-mode"
              checked={mode === "area"}
              onChange={() => {
                setMode("area");
                editRows((rs) => rs.map((r) => ({ ...r, share: "" })));
              }}
            />
            Theo diện tích
          </label>
        </div>
        <HeirTable
          rows={rows}
          mode={mode}
          parcelUnits={parcelUnits}
          creator={
            creatorParty
              ? { name: creatorParty.full_name ?? "", masked: creatorParty.national_id_masked ?? null, relation: creatorParty.relation_to_subject ?? null, units: creatorUnits }
              : null
          }
          errors={rowErrors}
          onChange={(key, patch) => editRows((rs) => rs.map((r) => (r.key === key ? { ...r, ...patch } : r)))}
          onRemove={(key) => editRows((rs) => rs.filter((r) => r.key !== key))}
        />
        {creatorParty && creatorUnits === 0 ? (
          // CẦN CHỐT: T3.5-HEIR-CREATOR-SHARE — PATCH /cases/{id} giữ nguyên dòng người lập hồ sơ, chưa có trường khai phần của dòng này.
          <p className="cc-sub">Phần được nhận của người khai hồ sơ chưa khai được trên sàn; cán bộ đối chiếu theo văn bản phân chia di sản.</p>
        ) : null}
        {errors.heirs ? (
          <p className="field__error" role="alert">
            {errors.heirs}
          </p>
        ) : null}
        <div>
          <Button type="button" variant="secondary" size="sm" onClick={() => editRows((rs) => [...rs, newRow()])}>
            <Plus size={14} aria-hidden="true" /> Thêm người nhận
          </Button>
        </div>
        <ShareTotalBlock total={total} parcelAreaUnits={parcelUnits} />
        <p className="cc-sub">
          Phần được nhận khai ở đây phải đúng với di chúc hoặc văn bản phân chia di sản đã công chứng. Cán bộ đối chiếu hai nguồn này ở
          bước thẩm định phần được nhận.
        </p>
      </fieldset>
      <SaveBar save={save} precheck={precheck} dirty={dirty} blockReason={blockReason} onNext={onNext} />
    </form>
  );
}

"use client";

import { Plus, Trash2 } from "lucide-react";
import { type FormEvent, useEffect, useState } from "react";
import type { components } from "@/api/generated/transaction-service";
import { Badge, Button, TextField } from "@/design";
import { heirRowsFromParties, heirTotal, inheritanceParties, newHeirRow, reviewFlags, rowShareUnits, validateHeirs, type HeirRow, type ReviewFlag } from "./heirs";
import { SaveBar } from "./SaveBar";
import { ShareTotalBlock } from "./ShareTotalBlock";
import { AREA_DECIMALS, areaOfPct, formatAreaUnits, formatPctUnits, fromApiNumber, partiesOf, pctOfArea, type ShareMode } from "./typeView";
import { useDraftSave } from "./useDraftSave";

type Detail = components["schemas"]["CitizenCaseDetail"];
type Basis = components["schemas"]["InheritanceBasis"];

interface FormProps {
  detail: Detail;
  onDirty: (dirty: boolean) => void;
  onNext: () => void;
}

interface HeirTableProps {
  rows: readonly HeirRow[];
  mode: ShareMode;
  parcelUnits: number;
  errors: Record<string, { nationalId?: string; share?: string }>;
  onChange: (key: string, patch: Partial<HeirRow>) => void;
  onRemove: (key: string) => void;
}

function equivalent(units: number | null, mode: ShareMode, parcelUnits: number): string {
  if (units === null) return "—";
  return mode === "percentage" ? formatAreaUnits(areaOfPct(units, parcelUnits)) : formatPctUnits(pctOfArea(units, parcelUnits));
}

interface WhoProps {
  row: HeirRow;
  n: number;
  error: string | undefined;
  onChange: (patch: Partial<HeirRow>) => void;
}

/** Ô "Người nhận": dòng đã lưu hiện họ tên và số đã che (không nhập lại); dòng mới nhập số định danh. */
function HeirWho({ row, n, error, onChange }: WhoProps) {
  return (
    <>
      {row.fullName ? <strong>{row.fullName}</strong> : null}{" "}
      {row.isMe ? <Badge tone="i">Người khai hồ sơ</Badge> : null}
      {row.isMinor ? <Badge tone="w">Chưa đủ 18 tuổi</Badge> : null}
      {row.residesAbroad ? <Badge tone="w">Đang ở nước ngoài</Badge> : null}
      {row.id ? (
        <span className="mono cc-sub">{row.masked ?? "—"} · Từ VNeID</span>
      ) : (
        <TextField
          id={`st-heir-id-${row.key}`}
          dense
          label={`Số định danh người nhận ${n}`}
          inputMode="numeric"
          autoComplete="off"
          placeholder="12 chữ số"
          value={row.nationalId}
          onChange={(e) => onChange({ nationalId: e.target.value.replace(/[^0-9]/g, "").slice(0, 12) })}
          error={error}
          hint="Đối chiếu với VNeID"
        />
      )}
      <label className="cc-check">
        <input type="checkbox" checked={row.residesAbroad} onChange={() => onChange({ residesAbroad: !row.residesAbroad })} aria-label={`Người nhận ${n} đang ở nước ngoài`} />
        Đang ở nước ngoài
      </label>
    </>
  );
}

function HeirTable({ rows, mode, parcelUnits, errors, onChange, onRemove }: HeirTableProps) {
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
          {rows.map((r, i) => {
            const n = i + 1;
            const err = errors[r.key] ?? {};
            return (
              <tr key={r.key} className={r.isMe ? "st-heirs__me" : undefined}>
                <td data-label="Người nhận">
                  <HeirWho row={r} n={n} error={err.nationalId} onChange={(patch) => onChange(r.key, patch)} />
                </td>
                <td data-label="Quan hệ">
                  <TextField id={`st-heir-rel-${r.key}`} dense label={`Quan hệ của người nhận ${n}`} value={r.relation} onChange={(e) => onChange(r.key, { relation: e.target.value })} />
                </td>
                <td data-label={shareLabel}>
                  <TextField
                    id={`st-heir-share-${r.key}`}
                    dense
                    label={`Phần của người nhận ${n}`}
                    inputMode="decimal"
                    value={r.share}
                    onChange={(e) => onChange(r.key, { share: e.target.value })}
                    error={err.share}
                  />
                </td>
                <td data-label="Tương ứng" className="tn">
                  {equivalent(rowShareUnits(r, mode), mode, parcelUnits)}
                </td>
                <td>
                  {r.isMe ? null : (
                    <Button type="button" variant="secondary" size="sm" onClick={() => onRemove(r.key)} aria-label={`Xoá người nhận ${n}`}>
                      <Trash2 size={14} aria-hidden="true" /> Xoá
                    </Button>
                  )}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

/** Khối "Cần cán bộ xét riêng" (artboard SubmitInheritance): vẫn gửi được, thời gian xử lý dài hơn. */
function SpecialReview({ flags }: { flags: readonly ReviewFlag[] }) {
  if (flags.length === 0) return null;
  return (
    <section className="cd cd--alert-warn sb-note" aria-labelledby="st-special">
      <h3 id="st-special" className="cc-h4">
        Cần cán bộ xét riêng
      </h3>
      <p className="cc-sub">
        {flags.length} người nhận trong danh sách thuộc diện phải xét thêm, hồ sơ vẫn gửi được nhưng thời gian xử lý dài hơn mức thông thường.
      </p>
      <ul className="st-plain">
        {flags.flatMap((f) => [
          ...(f.minor
            ? [
                <li key={`${f.name}-minor`}>
                  <strong>{f.name} chưa đủ 18 tuổi.</strong> Phần di sản của người chưa thành niên phải có người đại diện theo pháp luật đứng ra
                  thực hiện thủ tục, và cán bộ kiểm tư cách người đại diện trước khi đăng ký biến động.
                </li>,
              ]
            : []),
          ...(f.abroad
            ? [
                <li key={`${f.name}-abroad`}>
                  <strong>{f.name} đang ở nước ngoài.</strong> Quyền sử dụng đất của người Việt Nam ở nước ngoài bị giới hạn theo Luật Đất đai.
                  Hồ sơ cần cán bộ xét duyệt riêng — nên liên hệ Văn phòng Đăng ký đất đai thành phố trước khi gửi. Nếu người nhận ở nước
                  ngoài không trực tiếp làm thủ tục được, phải có văn bản uỷ quyền hợp pháp hoá lãnh sự.
                </li>,
              ]
            : []),
        ])}
      </ul>
    </section>
  );
}

interface DecedentProps {
  detail: Detail;
  diedOn: string;
  residence: string;
  onDiedOn: (v: string) => void;
  onResidence: (v: string) => void;
}

/** Người để lại di sản: dòng decedent do hệ thống tạo khi lập hồ sơ (QT-C2a); ngày mất, nơi thường trú cuối khai theo giấy chứng tử. */
function DecedentBlock({ detail, diedOn, residence, onDiedOn, onResidence }: DecedentProps) {
  const decedent = partiesOf(detail.parties, "decedent")[0] ?? null;
  const me = (detail.parties ?? []).find((p) => p.is_me && p.role === "heir");
  return (
    <fieldset className="ac-fs">
      <legend className="cc-h4">Người để lại di sản</legend>
      <p className="cc-sub">Thông tin lấy từ Cơ sở dữ liệu quốc gia về dân cư và hồ sơ địa chính. Bạn chỉ cần nộp giấy chứng tử để cơ quan đối chiếu.</p>
      <dl className="sb-review">
        <div>
          <dt className="lb">Họ và tên</dt>
          <dd className="vl">{decedent?.full_name ?? "—"}</dd>
        </div>
        <div>
          <dt className="lb">Số định danh cá nhân</dt>
          <dd className="vl mono">{decedent?.national_id_masked ?? "—"}</dd>
        </div>
        {me?.relation_to_subject ? (
          <div>
            <dt className="lb">Quan hệ với bạn</dt>
            <dd className="vl">{me.relation_to_subject}</dd>
          </div>
        ) : null}
      </dl>
      {/* CẦN CHỐT: CC-207 — tới khi có đầu nối dân cư, ngày mất và nơi thường trú cuối do công dân khai, cán bộ đối chiếu ở bước 3. */}
      <div className="st-grid2">
        <TextField
          id="st-died-on"
          type="date"
          label="Ngày mất"
          value={diedOn}
          onChange={(e) => onDiedOn(e.target.value)}
          hint="Theo giấy chứng tử."
        />
        <TextField
          id="st-residence"
          label="Nơi thường trú cuối cùng"
          maxLength={300}
          value={residence}
          onChange={(e) => onResidence(e.target.value)}
          hint="Ghi như trên giấy chứng tử."
        />
      </div>
    </fieldset>
  );
}

/** C-19 bước 2 — Người nhận thừa kế: người để lại di sản, căn cứ, danh sách người nhận, tổng đúng 100% (SubmitInheritance.dc.html). */
export function InheritanceForm({ detail, onDirty, onNext }: FormProps) {
  const idt = detail.inheritance_detail ?? null;
  const parcelUnits = fromApiNumber(detail.parcel?.area_m2, AREA_DECIMALS) ?? 0;
  const [mode, setMode] = useState<ShareMode>(idt?.share_mode ?? "percentage");
  const [rows, setRows] = useState<HeirRow[]>(() => heirRowsFromParties(detail.parties, idt?.share_mode ?? "percentage"));
  const [basis, setBasis] = useState<Basis>(idt?.basis ?? "law");
  const [willNo, setWillNo] = useState(idt?.will_document_no ?? "");
  const [willNotary, setWillNotary] = useState(idt?.will_notary_organization ?? "");
  const [declNo, setDeclNo] = useState(idt?.declaration_document_no ?? "");
  const [diedOn, setDiedOn] = useState(idt?.decedent_died_on ?? "");
  const [residence, setResidence] = useState(idt?.decedent_last_residence_text ?? "");
  const [partiesDirty, setPartiesDirty] = useState(false);
  const [dirty, setDirty] = useState(false);
  const [errors, setErrors] = useState<{ willNo?: string; heirs?: string }>({});
  const [rowErrors, setRowErrors] = useState<Record<string, { nationalId?: string; share?: string }>>({});
  const { save, precheck } = useDraftSave(detail);
  useEffect(() => onDirty(dirty), [dirty, onDirty]);
  // Hồ sơ đọc lại sau khi lưu: dựng lại danh sách nếu chưa sửa gì (lấy id của dòng vừa thêm).
  useEffect(() => {
    if (!partiesDirty) setRows(heirRowsFromParties(detail.parties, mode));
  }, [detail.parties, mode, partiesDirty]);

  const total = heirTotal(rows, mode, parcelUnits);
  const savedTotal = heirTotal(heirRowsFromParties(detail.parties, mode), mode, parcelUnits);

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
    if (basis === "will" && !willNo.trim()) found.willNo = "Nhập số, ký hiệu di chúc.";
    const heirs = partiesDirty ? validateHeirs(rows, mode) : { rowErrors: {}, parties: [] };
    if (partiesDirty && rows.length === 0) found.heirs = "Thêm ít nhất một người nhận thừa kế.";
    setErrors(found);
    setRowErrors(heirs.rowErrors);
    if (Object.keys(found).length > 0 || heirs.parties === null) return;
    save.mutate(
      {
        patch: partiesDirty ? { parties: inheritanceParties(detail.parties, heirs.parties) } : null,
        detail: {
          kind: "inheritance",
          build: (fresh) => ({
            decedent_party_id: partiesOf(fresh.parties, "decedent")[0]?.id ?? "",
            basis,
            will_document_no: basis === "will" ? willNo.trim() : null,
            will_notary_organization: basis === "will" ? willNotary.trim() || null : null,
            declaration_document_no: declNo.trim() || null,
            share_mode: mode,
            decedent_died_on: diedOn || null,
            decedent_last_residence_text: residence.trim() || null,
          }),
        },
      },
      {
        onSuccess: () => {
          setDirty(false);
          setPartiesDirty(false);
        },
      },
    );
  }

  const blockReason = savedTotal.ok ? null : "Tổng phần được nhận đã lưu chưa bằng đúng 100% diện tích thửa đất nên chưa tiếp tục được.";
  const resetShares = (m: ShareMode) => {
    setMode(m);
    editRows((rs) => rs.map((r) => ({ ...r, share: "" })));
  };

  return (
    <form className="cd sb-sec" onSubmit={onSubmit} noValidate aria-labelledby="st-inh">
      <h2 id="st-inh" className="cc-h3">
        Người nhận thừa kế
      </h2>
      <DecedentBlock detail={detail} diedOn={diedOn} residence={residence} onDiedOn={touch(setDiedOn)} onResidence={touch(setResidence)} />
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
        Bạn không phải nộp giấy tờ nhân thân. Họ tên, số định danh cá nhân, ngày sinh và nơi thường trú được hệ thống lấy trực tiếp từ
        VNeID mức 2.
      </p>
      <fieldset className="ac-fs">
        <legend className="cc-h4">Người nhận thừa kế</legend>
        <p className="cc-sub">Thêm từng người nhận di sản. Số định danh cá nhân được hệ thống đối chiếu với VNeID, nên không ai phải nộp giấy tờ nhân thân.</p>
        <div className="st-mode" role="group" aria-label="Cách chia phần">
          <span className="lb">Cách chia phần:</span>
          <label className="cc-radio">
            <input type="radio" name="st-mode" checked={mode === "percentage"} onChange={() => resetShares("percentage")} />
            Theo tỷ lệ phần trăm
          </label>
          <label className="cc-radio">
            <input type="radio" name="st-mode" checked={mode === "area"} onChange={() => resetShares("area")} />
            Theo diện tích
          </label>
        </div>
        <HeirTable
          rows={rows}
          mode={mode}
          parcelUnits={parcelUnits}
          errors={rowErrors}
          onChange={(key, patch) => editRows((rs) => rs.map((r) => (r.key === key ? { ...r, ...patch } : r)))}
          onRemove={(key) => editRows((rs) => rs.filter((r) => r.key !== key))}
        />
        {errors.heirs ? (
          <p className="field__error" role="alert">
            {errors.heirs}
          </p>
        ) : null}
        <div>
          <Button type="button" variant="secondary" size="sm" onClick={() => editRows((rs) => [...rs, newHeirRow()])}>
            <Plus size={14} aria-hidden="true" /> Thêm người nhận
          </Button>
        </div>
        <ShareTotalBlock total={total} parcelAreaUnits={parcelUnits} />
        <p className="cc-sub">
          Phần được nhận khai ở đây phải đúng với di chúc hoặc văn bản phân chia di sản đã công chứng. Cán bộ đối chiếu hai nguồn này ở
          bước thẩm định phần được nhận; lệch nhau thì hồ sơ bị trả để các bên thống nhất lại.
        </p>
      </fieldset>
      <SpecialReview flags={reviewFlags(rows)} />
      <SaveBar save={save} precheck={precheck} dirty={dirty} blockReason={blockReason} onNext={onNext} />
    </form>
  );
}

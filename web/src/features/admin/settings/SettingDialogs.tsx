"use client";

import { useQueryClient } from "@tanstack/react-query";
import { useId, useState } from "react";
import { ApiError } from "@/api/errors";
import { FormDialog, ReasonField, requireText } from "../common/FormDialog";
import { decideSetting, putSetting, SETTINGS_KEY } from "./queries";
import {
  CHANGE_NOTE_MIN,
  cutoverBlockers,
  MANDATORY_IMMEDIATE,
  NETWORK_TITLE,
  parseSettingInput,
  RECORD_TYPE_LABEL,
  type AnchorNetwork,
  type LedgerLayerLike,
  type LedgerRecordType,
  type SystemSetting,
} from "./settingsModel";

interface DoneProps {
  onClose: () => void;
  onDone: (message: string) => void;
}

function initialText(s: SystemSetting): string {
  if (Array.isArray(s.value)) return s.value.map(String).join("\n");
  if (s.value === null || s.value === undefined) return "";
  return String(s.value);
}

function doneText(s: SystemSetting): string {
  return s.requires_leader_approval
    ? `Đã gửi đề nghị đổi “${s.name}”. Giá trị mới chỉ áp dụng sau khi lãnh đạo đơn vị phê duyệt.`
    : `Đã lưu “${s.name}”. Thay đổi đã ghi vào nhật ký kiểm toán.`;
}

/** Sửa một khoá cấu hình: giá trị mới cộng lý do thay đổi bắt buộc (BR-023, QT-S1). */
export function SettingEditDialog({ setting, onClose, onDone }: DoneProps & { setting: SystemSetting }) {
  const qc = useQueryClient();
  const id = useId();
  const [raw, setRaw] = useState(() => initialText(setting));
  const [note, setNote] = useState("");
  const parsed = parseSettingInput(setting, raw);
  const range = [setting.min_value, setting.max_value].some((v) => v !== null && v !== undefined)
    ? `Khoảng cho phép: ${setting.min_value ?? "—"} đến ${setting.max_value ?? "—"}${setting.unit ? ` ${setting.unit}` : ""}.`
    : undefined;
  return (
    <FormDialog
      title={`Sửa “${setting.name}”`}
      lead={
        <>
          {setting.description ? <p>{setting.description}</p> : null}
          {setting.requires_leader_approval ? <p>Khoá này cần lãnh đạo đơn vị phê duyệt; sau khi gửi, giá trị hiện hành giữ nguyên đến khi được duyệt.</p> : null}
        </>
      }
      submitLabel={setting.requires_leader_approval ? "Gửi đề nghị thay đổi" : "Lưu thay đổi"}
      onClose={onClose}
      validate={() => ("error" in parsed ? parsed.error : requireText(note, "Lý do thay đổi", CHANGE_NOTE_MIN))}
      onSubmit={() => putSetting(setting, "value" in parsed ? parsed.value : null, note)}
      onDone={() => {
        void qc.invalidateQueries({ queryKey: SETTINGS_KEY });
        onDone(doneText(setting));
      }}
    >
      <div className="field">
        <label className="field__label" htmlFor={id}>
          Giá trị mới{setting.unit ? ` (${setting.unit})` : ""} <span className="field__req">(bắt buộc)</span>
        </label>
        {setting.value_type === "boolean" ? (
          <select id={id} className="field__control" value={raw} onChange={(e) => setRaw(e.target.value)}>
            <option value="true">Bật</option>
            <option value="false">Tắt</option>
          </select>
        ) : setting.value_type === "array" ? (
          <textarea id={id} className="field__control a-textarea" rows={4} value={raw} onChange={(e) => setRaw(e.target.value)} />
        ) : (
          <input
            id={id}
            className="field__control"
            inputMode={setting.value_type === "integer" || setting.value_type === "decimal" ? "decimal" : undefined}
            value={raw}
            onChange={(e) => setRaw(e.target.value)}
          />
        )}
        {setting.value_type === "array" ? <span className="field__hint">Mỗi dòng một giá trị.</span> : null}
        {range ? <span className="field__hint">{range}</span> : null}
      </div>
      <ReasonField label="Lý do thay đổi" value={note} onChange={setNote} hint={`Tối thiểu ${CHANGE_NOTE_MIN} ký tự; ghi vào nhật ký kiểm toán.`} />
    </FormDialog>
  );
}

/** Thêm loại ghi mốc tức thời. Bốn loại bắt buộc hiện ở dạng khoá, không bỏ chọn được (docs/07 A-12). */
export function AnchorImmediateDialog({ setting, onClose, onDone }: DoneProps & { setting: SystemSetting }) {
  const qc = useQueryClient();
  const current = new Set(Array.isArray(setting.value) ? setting.value.map(String) : []);
  const [picked, setPicked] = useState<Set<string>>(() => new Set([...current, ...MANDATORY_IMMEDIATE]));
  const [note, setNote] = useState("");
  const types = Object.keys(RECORD_TYPE_LABEL) as LedgerRecordType[];
  return (
    <FormDialog
      title="Loại bản ghi ghi mốc ngay, không chờ lô"
      lead={<p>Duyệt, từ chối, sửa dữ liệu pháp lý và quyết định về yêu cầu của chủ thể dữ liệu luôn ghi mốc ngay; chỉ thêm được loại khác.</p>}
      submitLabel={setting.requires_leader_approval ? "Gửi đề nghị thay đổi" : "Lưu thay đổi"}
      onClose={onClose}
      validate={() => requireText(note, "Lý do thay đổi", CHANGE_NOTE_MIN)}
      onSubmit={() => putSetting(setting, types.filter((t) => picked.has(t)), note)}
      onDone={() => {
        void qc.invalidateQueries({ queryKey: SETTINGS_KEY });
        onDone(doneText(setting));
      }}
    >
      <fieldset className="a-checks">
        <legend className="field__label">Loại bản ghi</legend>
        {types.map((t) => {
          const locked = MANDATORY_IMMEDIATE.includes(t);
          return (
            <label key={t} className="a-check">
              <input
                type="checkbox"
                checked={picked.has(t)}
                disabled={locked}
                onChange={(e) => setPicked((prev) => {
                  const next = new Set(prev);
                  if (e.target.checked) next.add(t);
                  else next.delete(t);
                  return next;
                })}
              />
              {RECORD_TYPE_LABEL[t]}
              {locked ? <span className="a-sub"> — bắt buộc</span> : null}
            </label>
          );
        })}
      </fieldset>
      <ReasonField label="Lý do thay đổi" value={note} onChange={setNote} />
    </FormDialog>
  );
}

const CUTOVER_ISSUE_TEXT: Readonly<Record<string, string>> = {
  target_not_healthy: "Lớp đích chưa ở trạng thái ổn định.",
  pending_records: "Còn bản ghi chờ ghi mốc.",
  target_not_connected: "Lớp đích chưa kết nối.",
  same_as_primary: "Lớp ghi kép không được trùng lớp primary.",
};

/** LEDGER_CUTOVER_NOT_READY (409): nêu đúng điều kiện chưa đạt, không hiện thông điệp chung (docs/07 A-12). */
export function cutoverErrorText(e: unknown): string | null {
  if (!(e instanceof ApiError) || e.code !== "LEDGER_CUTOVER_NOT_READY") return null;
  const issues = e.details.map((d) => (d.issue ? CUTOVER_ISSUE_TEXT[d.issue] ?? d.issue : null)).filter(Boolean);
  return `Lớp sổ cái đích chưa đủ điều kiện chuyển đổi.${issues.length ? ` ${issues.join(" ")}` : ""}`;
}

interface LedgerChangeProps extends DoneProps {
  setting: SystemSetting;
  target: AnchorNetwork | "none";
  kind: "primary" | "secondary";
  layers: readonly LedgerLayerLike[];
  currentPrimary: AnchorNetwork;
}

/** Đổi lớp sổ cái (UI-11): lý do bắt buộc, nêu ba điều kiện cutover và trạng thái từng điều kiện. */
export function LedgerChangeDialog({ setting, target, kind, layers, currentPrimary, onClose, onDone }: LedgerChangeProps) {
  const qc = useQueryClient();
  const [note, setNote] = useState("");
  const layer = target === "none" ? undefined : layers.find((l) => l.network === target);
  const targetName = target === "none" ? "Không ghi kép" : NETWORK_TITLE[target];
  return (
    <FormDialog
      title={kind === "primary" ? "Đề nghị đổi lớp sổ cái primary" : "Đề nghị đổi lớp ghi kép"}
      lead={
        <>
          <p>
            {kind === "primary"
              ? `Chuyển primary từ ${NETWORK_TITLE[currentPrimary]} sang ${targetName}. Lớp đang là primary chuyển sang vai trò lưu trữ (archive): giữ lịch sử và vẫn ghi, không ngừng ghi.`
              : `Đặt lớp ghi kép thành ${targetName}.`}
          </p>
          <p>Yêu cầu chờ lãnh đạo đơn vị phê duyệt; màn hình không coi là đã áp dụng cho đến khi được duyệt.</p>
        </>
      }
      submitLabel="Gửi đề nghị"
      onClose={onClose}
      validate={() => requireText(note, "Lý do đổi lớp", CHANGE_NOTE_MIN)}
      onSubmit={() => putSetting(setting, target, note)}
      describeError={cutoverErrorText}
      onDone={() => {
        void qc.invalidateQueries({ queryKey: SETTINGS_KEY });
        onDone(`Đã gửi đề nghị đổi ${kind === "primary" ? "lớp primary" : "lớp ghi kép"} sang ${targetName}, chờ lãnh đạo đơn vị phê duyệt.`);
      }}
    >
      {kind === "primary" ? <CutoverConditions layer={layer} /> : null}
      <ReasonField label="Lý do đổi lớp" value={note} onChange={setNote} />
    </FormDialog>
  );
}

function CutoverConditions({ layer }: { layer: LedgerLayerLike | undefined }) {
  const connected = layer ? layer.status !== "not_connected" : false;
  const healthy = layer?.status === "healthy";
  const noPending = (layer?.pending_count ?? 0) === 0;
  const rows: [string, boolean][] = [
    ["Lớp đích đã kết nối", connected],
    ["Lớp đích ở trạng thái ổn định", healthy],
    ["Lớp đích không còn bản ghi chờ ghi mốc", noPending],
  ];
  return (
    <ul className="a-list" aria-label="Điều kiện chuyển đổi">
      {rows.map(([label, ok]) => (
        <li key={label} className={ok ? "a-text-ok" : "a-text-e"}>
          {ok ? "Đạt" : "Chưa đạt"} — {label}
        </li>
      ))}
      {cutoverBlockers(layer).length === 0 ? null : <li className="a-sub">Máy chủ sẽ từ chối đề nghị khi còn điều kiện chưa đạt.</li>}
    </ul>
  );
}

/** Lãnh đạo đơn vị duyệt hoặc không duyệt đề nghị đổi cấu hình (T4.C2). Không duyệt thì bắt buộc lý do. */
export function SettingDecisionDialog({ setting, decision, onClose, onDone }: DoneProps & { setting: SystemSetting; decision: "approve" | "reject" }) {
  const qc = useQueryClient();
  const [note, setNote] = useState("");
  const p = setting.pending_change;
  return (
    <FormDialog
      title={decision === "approve" ? `Duyệt đề nghị đổi “${setting.name}”` : `Không duyệt đề nghị đổi “${setting.name}”`}
      lead={
        <p>
          Đề nghị của {p?.proposed_by_label ?? "—"}: {String(p?.new_value ?? "—")}. Lý do đề nghị: {p?.change_note ?? "—"}.
          {decision === "approve" ? " Giá trị mới áp dụng ngay khi duyệt và được ghi nhật ký kiểm toán." : ""}
        </p>
      }
      submitLabel={decision === "approve" ? "Duyệt và áp dụng" : "Không duyệt"}
      danger={decision === "reject"}
      onClose={onClose}
      validate={() => (decision === "reject" ? requireText(note, "Lý do không duyệt", CHANGE_NOTE_MIN) : null)}
      onSubmit={() => decideSetting(setting.key, decision, p?.proposal_id ?? "", note)}
      describeError={cutoverErrorText}
      onDone={() => {
        void qc.invalidateQueries({ queryKey: SETTINGS_KEY });
        onDone(decision === "approve" ? `Đã duyệt và áp dụng “${setting.name}”.` : `Đã không duyệt đề nghị đổi “${setting.name}”.`);
      }}
    >
      {decision === "reject" ? (
        <ReasonField label="Lý do không duyệt" value={note} onChange={setNote} />
      ) : (
        <div className="field">
          <label className="field__label" htmlFor="st-dec-note">Ghi chú phê duyệt</label>
          <textarea id="st-dec-note" className="field__control a-textarea" rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
        </div>
      )}
    </FormDialog>
  );
}

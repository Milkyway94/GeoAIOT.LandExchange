"use client";

import { useState } from "react";
import { Badge, Button } from "@/design";
import { formatDateTime } from "@/lib/format";
import { useCan } from "../common/useCan";
import { AnchorImmediateDialog, SettingDecisionDialog, SettingEditDialog } from "./SettingDialogs";
import { useOfficer } from "@/layout/useOfficer";
import {
  formatSettingValue,
  GROUP_PERMISSION,
  isInlineEditable,
  MANDATORY_IMMEDIATE,
  RECORD_TYPE_LABEL,
  type LedgerRecordType,
  type SystemSetting,
} from "./settingsModel";

interface RowsProps {
  settings: readonly SystemSetting[];
  onDone: (message: string) => void;
  /** Câu hiện khi nhóm chưa có khoá nào (không ẩn khối). */
  emptyText: string;
}

/** Đề nghị chờ duyệt kèm nút duyệt, không duyệt cho lãnh đạo đơn vị khác người đề nghị (T4.C2). */
export function PendingNote({ s, onDone }: { s: SystemSetting; onDone: (m: string) => void }) {
  const me = useOfficer().data;
  const [decision, setDecision] = useState<"approve" | "reject" | null>(null);
  const p = s.pending_change;
  if (!p) return null;
  const isLeader = (me?.roles ?? []).includes("unit_leader");
  const own = Boolean(me?.id && p.proposed_by_officer_id === me.id);
  return (
    <div className="a-pending">
      <p className="a-sub a-text-w">
        Chờ lãnh đạo đơn vị phê duyệt: {formatSettingValue({ ...s, value: p.new_value })}
        {p.proposed_by_label ? ` · đề nghị bởi ${p.proposed_by_label}` : ""}
        {p.proposed_at ? ` · ${formatDateTime(p.proposed_at)}` : ""}
      </p>
      {isLeader && !own ? (
        <span className="a-actions">
          <Button size="sm" onClick={() => setDecision("approve")}>Duyệt</Button>
          <Button size="sm" variant="secondary" className="btn--danger" onClick={() => setDecision("reject")}>Không duyệt</Button>
        </span>
      ) : null}
      {isLeader && own ? <p className="a-sub">Người đề nghị không tự duyệt đề nghị của mình.</p> : null}
      {decision ? (
        <SettingDecisionDialog
          setting={s}
          decision={decision}
          onClose={() => setDecision(null)}
          onDone={(m) => {
            setDecision(null);
            onDone(m);
          }}
        />
      ) : null}
    </div>
  );
}

/** Danh sách khoá của một nhóm: tên, mô tả, giá trị hiện hành, nút sửa theo mã quyền của nhóm. */
export function SettingRows({ settings, onDone, emptyText }: RowsProps) {
  const can = useCan();
  const [editing, setEditing] = useState<SystemSetting | null>(null);
  if (settings.length === 0) return <p className="a-hint a-pad">{emptyText}</p>;
  return (
    <>
      <ul className="a-setting-list">
        {settings.map((s) => {
          const allowed = can(GROUP_PERMISSION[s.group_code]);
          const editable = isInlineEditable(s) && allowed && !s.pending_change;
          return (
            <li key={s.key} className="a-setting">
              <div className="a-setting__text">
                <p className="a-setting__name">{s.name}</p>
                {s.description ? <p className="a-sub">{s.description}</p> : null}
                <PendingNote s={s} onDone={onDone} />
              </div>
              <div className="a-setting__value">
                <span className="tn">{formatSettingValue(s)}</span>
                {s.requires_leader_approval ? <Badge tone="i">Cần lãnh đạo duyệt</Badge> : null}
                {editable ? (
                  <Button variant="secondary" size="sm" onClick={() => setEditing(s)} aria-label={`Sửa ${s.name}`}>
                    Sửa
                  </Button>
                ) : null}
              </div>
            </li>
          );
        })}
      </ul>
      {editing ? (
        <SettingEditDialog
          setting={editing}
          onClose={() => setEditing(null)}
          onDone={(m) => {
            setEditing(null);
            onDone(m);
          }}
        />
      ) : null}
    </>
  );
}

/**
 * Quy tắc tự động (nhóm automation, trừ hai khoá lớp sổ cái): công tắc là khoá boolean sửa qua hộp thoại kèm lý do.
 * "Tự ghi mốc xử lý lên sổ cái" không phải khoá cấu hình: hiện là bắt buộc, không có công tắc (BR-024, ràng buộc 6).
 */
export function AutomationRules({ settings, onDone }: { settings: readonly SystemSetting[]; onDone: (m: string) => void }) {
  const can = useCan();
  const [anchorEdit, setAnchorEdit] = useState(false);
  const toggles = settings.filter((s) => s.value_type === "boolean");
  const immediate = settings.find((s) => s.key === "anchor_immediate");
  const others = settings.filter((s) => s.value_type !== "boolean" && !["anchor_immediate", "ledger_primary_network", "ledger_secondary_network"].includes(s.key));
  const current = Array.isArray(immediate?.value) ? immediate.value.map(String) : [];
  const extra = current.filter((t) => !MANDATORY_IMMEDIATE.includes(t as LedgerRecordType));
  return (
    <>
      <SettingRows settings={[...toggles, ...others]} onDone={onDone} emptyText="Chưa có quy tắc tự động nào được khai báo." />
      <div className="a-setting a-setting--fixed">
        <div className="a-setting__text">
          <p className="a-setting__name">Tự ghi mốc xử lý lên sổ cái điện tử</p>
          <p className="a-sub">Bắt buộc, không thể tắt với thao tác duyệt, từ chối và sửa dữ liệu pháp lý.</p>
          <p className="a-sub">
            Ghi mốc ngay: {MANDATORY_IMMEDIATE.map((t) => RECORD_TYPE_LABEL[t]).join(", ")} (bắt buộc)
            {extra.length ? `; thêm: ${extra.map((t) => RECORD_TYPE_LABEL[t as LedgerRecordType] ?? t).join(", ")}` : ""}.
          </p>
        </div>
        <div className="a-setting__value">
          <Badge tone="ok">Khoá theo quy chế</Badge>
          {immediate && immediate.is_editable && can("config.automation") && !immediate.pending_change ? (
            <Button variant="secondary" size="sm" onClick={() => setAnchorEdit(true)}>
              Thêm loại ghi mốc ngay
            </Button>
          ) : null}
        </div>
      </div>
      {anchorEdit && immediate ? (
        <AnchorImmediateDialog
          setting={immediate}
          onClose={() => setAnchorEdit(false)}
          onDone={(m) => {
            setAnchorEdit(false);
            onDone(m);
          }}
        />
      ) : null}
    </>
  );
}

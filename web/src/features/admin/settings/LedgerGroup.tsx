"use client";

import { useState } from "react";
import { Badge, Button } from "@/design";
import { LedgerStatusTable, useLedgerStatus } from "../audit/LedgerStatus";
import { NETWORK_LABEL } from "../common/labels";
import { useCan } from "../common/useCan";
import { Panel } from "../common/ui";
import { LedgerChangeDialog } from "./SettingDialogs";
import { PendingNote } from "./SettingRows";
import {
  cutoverBlockers,
  findSetting,
  NETWORK_DESC,
  NETWORK_TITLE,
  NETWORKS,
  type AnchorNetwork,
  type SystemSetting,
} from "./settingsModel";

function networkLabel(v: unknown): string {
  const k = String(v);
  return (NETWORKS as readonly string[]).includes(k) ? NETWORK_LABEL[k as AnchorNetwork] : k === "none" ? "không ghi kép" : k;
}

type Pick = { kind: "primary" | "secondary"; target: AnchorNetwork | "none" };

function roleBadge(net: AnchorNetwork, primary: AnchorNetwork, secondary: AnchorNetwork | null, notConnected: boolean) {
  if (net === primary) return <Badge tone="ok">Primary</Badge>;
  if (net === secondary) return <Badge tone="i">Ghi kép</Badge>;
  if (notConnected) return <Badge tone="m">Chưa khả dụng</Badge>;
  return <Badge tone="m">Bản lưu</Badge>;
}

/**
 * Nhóm "Lớp sổ cái" của A-12: chọn lớp primary (đúng ba lựa chọn), chọn lớp ghi kép (bốn lựa chọn). Không có công tắc
 * tắt ghi mốc (ràng buộc 6, BR-024). Lựa chọn chưa đủ điều kiện cutover vẫn hiện đủ nội dung kèm lý do, chỉ khoá nút.
 */
export function LedgerGroup({ settings, onDone }: { settings: readonly SystemSetting[]; onDone: (m: string) => void }) {
  const can = useCan();
  const ledger = useLedgerStatus();
  const [pick, setPick] = useState<Pick | null>(null);
  const primarySetting = findSetting(settings, "ledger_primary_network");
  const secondarySetting = findSetting(settings, "ledger_secondary_network");
  const status = ledger.data?.data;
  const layers = status?.layers ?? [];
  const primary = status?.primary_network ?? "local_hash_chain";
  const secondary = status?.secondary_network ?? null;
  const canEdit = can("config.automation");
  const pendingPrimary = primarySetting?.pending_change;
  const pendingSecondary = secondarySetting?.pending_change;
  return (
    <Panel title="Lớp ghi mốc sổ cái" id="st-ledger" aside={status?.phase_label ? <Badge tone="i">{status.phase_label}</Badge> : null}>
      <div className="a-pad a-stack">
        <p className="a-hint">
          Blockchain Service đặt sau một giao diện chung theo pattern Adapter: đổi nơi ghi mốc mà không sửa service khác. Chọn một lớp làm primary, lớp còn
          lại ghi song song hoặc giữ làm bản lưu.
        </p>
        <div role="radiogroup" aria-label="Lớp sổ cái primary" className="a-ledger-pick">
          {NETWORKS.map((net) => {
            const layer = layers.find((l) => l.network === net);
            const isPrimary = net === primary;
            const blockers = isPrimary ? [] : cutoverBlockers(layer);
            const disabled = isPrimary || blockers.length > 0 || !canEdit || !primarySetting || Boolean(pendingPrimary);
            return (
              <div key={net} className={isPrimary ? "a-ledger-opt a-ledger-opt--on" : "a-ledger-opt"}>
                <div className="a-ledger-opt__head">
                  <p className="a-ledger-opt__title">{NETWORK_TITLE[net]}</p>
                  {roleBadge(net, primary, secondary, layer?.status === "not_connected")}
                </div>
                <p className="a-hint">{NETWORK_DESC[net]}</p>
                {blockers.length > 0 ? (
                  <ul className="a-list a-sub" aria-label={`Lý do chưa chọn được ${NETWORK_LABEL[net]}`}>
                    {blockers.map((b) => (
                      <li key={b}>{b}</li>
                    ))}
                  </ul>
                ) : null}
                <Button
                  variant="secondary"
                  size="sm"
                  role="radio"
                  aria-checked={isPrimary}
                  disabled={disabled}
                  onClick={() => setPick({ kind: "primary", target: net })}
                >
                  {isPrimary ? "Đang là primary" : "Đề nghị làm primary"}
                </Button>
              </div>
            );
          })}
        </div>
        {pendingPrimary && primarySetting ? (
          <div className="a-warn" role="status">
            <p>Đang chờ lãnh đạo đơn vị phê duyệt đề nghị đổi primary sang {networkLabel(pendingPrimary.new_value)}. Lớp hiện hành vẫn là primary.</p>
            <PendingNote s={primarySetting} onDone={onDone} />
          </div>
        ) : null}
        {pendingSecondary && secondarySetting ? (
          <div className="a-warn" role="status">
            <p>Đang chờ lãnh đạo đơn vị phê duyệt đề nghị đổi lớp ghi kép sang {networkLabel(pendingSecondary.new_value)}.</p>
            <PendingNote s={secondarySetting} onDone={onDone} />
          </div>
        ) : null}
        <SecondaryPicker
          current={secondary}
          primary={primary}
          disabled={!canEdit || !secondarySetting || Boolean(pendingSecondary)}
          onPick={(t) => setPick({ kind: "secondary", target: t })}
        />
        <p className="a-hint">
          <strong>Không lớp nào được tắt ghi mốc</strong> với thao tác duyệt, từ chối và sửa dữ liệu pháp lý. Lớp vừa thôi làm primary chuyển sang lưu trữ:
          giữ lịch sử và vẫn ghi. Đổi lớp được ghi nhật ký kiểm toán.
        </p>
        {!canEdit ? <p className="a-sub">Bạn chỉ xem được nhóm này; sửa cần quyền cấu hình quy tắc tự động.</p> : null}
        <LedgerStatusTable />
      </div>
      {pick && (pick.kind === "primary" ? primarySetting : secondarySetting) ? (
        <LedgerChangeDialog
          setting={(pick.kind === "primary" ? primarySetting : secondarySetting) as SystemSetting}
          target={pick.target}
          kind={pick.kind}
          layers={layers}
          currentPrimary={primary}
          onClose={() => setPick(null)}
          onDone={(m) => {
            setPick(null);
            onDone(m);
          }}
        />
      ) : null}
    </Panel>
  );
}

interface SecondaryProps {
  current: AnchorNetwork | null;
  primary: AnchorNetwork;
  disabled: boolean;
  onPick: (t: AnchorNetwork | "none") => void;
}

/** Bốn lựa chọn ghi kép; lớp trùng primary bị khoá (QT-S2b). */
function SecondaryPicker({ current, primary, disabled, onPick }: SecondaryProps) {
  const options: (AnchorNetwork | "none")[] = ["none", ...NETWORKS];
  const cur = current ?? "none";
  return (
    <div role="radiogroup" aria-label="Lớp ghi kép" className="a-seg">
      <span className="field__label">Lớp ghi kép</span>
      {options.map((o) => {
        const same = o === primary;
        const label = o === "none" ? "Không ghi kép" : NETWORK_LABEL[o];
        return (
          <button
            key={o}
            type="button"
            role="radio"
            aria-checked={o === cur}
            className={o === cur ? "a-seg__btn on" : "a-seg__btn"}
            disabled={disabled || o === cur || same}
            title={same ? "Trùng lớp primary" : undefined}
            onClick={() => onPick(o)}
          >
            {label}
          </button>
        );
      })}
    </div>
  );
}

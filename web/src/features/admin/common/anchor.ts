// Quy tắc hiển thị mốc sổ cái ở cổng quản trị (UI-13, QT-L5, AC-054, CLAUDE.md ràng buộc 6).
// Chỉ hiện mã khi lớp đã xác nhận VÀ có mã thật; mọi trường hợp khác là "đang chờ ghi mốc".
// Không bao giờ sinh mã tạm, mã giả hay mã rút gọn từ dữ liệu khác.
import type { components as Tx } from "@/api/generated/transaction-service";
import type { components as Bc } from "@/api/generated/blockchain-service";
import { NETWORK_LABEL, type AnchorNetwork } from "./labels";

export type AnchorRef = Tx["schemas"]["AnchorRef"];
export type LedgerStatus = Bc["schemas"]["LedgerStatus"];
export type LedgerLayer = Bc["schemas"]["LedgerLayerStatus"];

export type AnchorDisplay =
  | { kind: "none"; text: string }
  | { kind: "pending"; text: string; networkLabel: string | null; retrying: boolean }
  /** Phản hồi sai hợp đồng QT-AP7: không có id lô mà status khác pending. Không hiện mã, không nói "đang chờ". */
  | { kind: "unknown"; text: string }
  | {
      kind: "confirmed";
      text: string;
      networkLabel: string;
      code: string;
      codeLabel: string;
      /** Chỉ có với lớp chuỗi khối; chuỗi băm nội bộ không có khối (QT-AP1). */
      blockNumber: number | null;
      eventCount: number | null;
      confirmedAt: string | null;
    };

export const ANCHOR_PENDING_TEXT = "Đang chờ ghi mốc";
export const ANCHOR_UNKNOWN_TEXT = "Chưa đọc được thông tin lô ghi mốc của quyết định này";
export const ANCHOR_NONE_TEXT = "Chưa phát sinh mốc nào: hồ sơ chưa có quyết định cần ghi mốc";

function isEvm(network: AnchorNetwork | undefined): boolean {
  return network === "besu" || network === "ndachain";
}

/** Mã hiển thị: tx_hash với lớp chuỗi khối, merkle_root với chuỗi băm nội bộ. Thiếu thì null. */
function anchorCode(a: AnchorRef): { code: string; label: string } | null {
  if (isEvm(a.network)) return a.tx_hash ? { code: a.tx_hash, label: "Mã giao dịch trên sổ cái" } : null;
  return a.merkle_root ? { code: a.merkle_root, label: "Mã băm của lô trên chuỗi băm nội bộ" } : null;
}

export function anchorDisplay(a: AnchorRef | null | undefined): AnchorDisplay {
  if (!a || (!a.id && !a.status)) return { kind: "none", text: ANCHOR_NONE_TEXT };
  // QT-AP7 (T3.C4): dạng chờ là dạng không có id và chỉ nhận status = pending. Không có id mà status khác pending là
  // phản hồi sai hợp đồng (V3 G-09): không gọi là "đang chờ", cũng không hiện mã.
  if (!a.id && a.status !== "pending") return { kind: "unknown", text: ANCHOR_UNKNOWN_TEXT };
  const networkLabel = a.network ? NETWORK_LABEL[a.network] : null;
  const code = a.status === "confirmed" ? anchorCode(a) : null;
  if (!code || !networkLabel) {
    return { kind: "pending", text: ANCHOR_PENDING_TEXT, networkLabel, retrying: a.status === "failed" };
  }
  return {
    kind: "confirmed",
    text: "Đã ghi mốc",
    networkLabel,
    code: code.code,
    codeLabel: code.label,
    blockNumber: isEvm(a.network) ? (a.block_number ?? null) : null,
    eventCount: a.event_count ?? null,
    confirmedAt: a.confirmed_at ?? null,
  };
}

const LAYER_ORDER: readonly AnchorNetwork[] = ["local_hash_chain", "besu", "ndachain"];

export type LedgerCheck =
  | { ok: true; layers: readonly LedgerLayer[] }
  | { ok: false; reason: string };

/**
 * Kiểm phản hồi /admin/ledger/status trước khi vẽ UI-28: đủ ba lớp, đúng một lớp primary.
 * Hai lớp cùng primary là lỗi dữ liệu (QT-AL1): báo lỗi khối, không tự chọn một lớp.
 */
export function checkLedger(status: LedgerStatus): LedgerCheck {
  const primaries = status.layers.filter((l) => l.role === "primary");
  if (primaries.length !== 1) {
    return {
      ok: false,
      reason:
        primaries.length === 0
          ? "Phản hồi không có lớp nào đang là chính."
          : "Phản hồi có nhiều hơn một lớp đang là chính — lỗi dữ liệu, cần kiểm tra cấu hình sổ cái.",
    };
  }
  const byNet = new Map(status.layers.map((l) => [l.network, l]));
  if (LAYER_ORDER.some((n) => !byNet.has(n))) return { ok: false, reason: "Phản hồi thiếu một trong ba lớp sổ cái." };
  return { ok: true, layers: LAYER_ORDER.map((n) => byNet.get(n) as LedgerLayer) };
}

export type ValidatorView =
  | { kind: "none" }
  | { kind: "unknown"; total: number }
  | { kind: "known"; online: number; total: number; quorum: number; belowQuorum: boolean };

/**
 * Số validator đang trả lời trên tổng số (LedgerLayerStatus.validators_online, validator_count). Ngưỡng
 * đồng thuận IBFT 2.0 là ceil(2n/3) validator (bốn validator thì cần ba). Không có validators_online thì
 * nói rõ "chưa đọc được", không suy từ validator_count.
 */
export function validatorView(l: Pick<LedgerLayer, "validator_count" | "validators_online">): ValidatorView {
  const total = l.validator_count ?? 0;
  if (total <= 0) return { kind: "none" };
  const online = l.validators_online;
  if (online === null || online === undefined) return { kind: "unknown", total };
  const quorum = Math.ceil((2 * total) / 3);
  return { kind: "known", online, total, quorum, belowQuorum: online < quorum };
}

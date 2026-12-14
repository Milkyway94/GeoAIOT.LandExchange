// Logic hiển thị "Thửa đất của tôi" (C-08). Hàm thuần, có kiểm thử đơn vị.
import type { components } from "@/api/generated/land-parcel-service";
import type { BadgeTone } from "@/design/status";
import { formatDate } from "@/lib/format";

type MyParcel = components["schemas"]["MyParcel"];
type ParcelTradeStatus = components["schemas"]["ParcelTradeStatus"];

export interface TradeStatusView {
  label: string;
  tone: BadgeTone;
  /** Màu viền trái của khối thửa (8.5 .cd biến thể cảnh báo); null là không viền. */
  accent: "warn" | "info" | "err" | null;
}

const TRADE_VIEW: Record<ParcelTradeStatus, TradeStatusView> = {
  tradable: { label: "Đủ điều kiện giao dịch", tone: "ok", accent: null },
  restricted: { label: "Chưa thể giao dịch", tone: "w", accent: "warn" },
  in_case: { label: "Đang có hồ sơ xử lý", tone: "i", accent: "info" },
  locked: { label: "Tạm khoá do lệch dữ liệu", tone: "e", accent: "err" },
  not_digitized: { label: "Chưa số hoá", tone: "m", accent: null },
};

export function tradeStatusView(s: ParcelTradeStatus): TradeStatusView {
  return TRADE_VIEW[s];
}

export interface SubmitGate {
  allowed: boolean;
  reason: string | null;
}

/**
 * Có được bấm "Nộp hồ sơ giao dịch" không. Hình thức nào mở được do allowed-case-types quyết định ở bước sau;
 * ở đây chỉ chặn các trường hợp chắc chắn không mở được: hạn chế quyền, tạm khoá, chưa số hoá, dữ liệu chưa khớp iLIS.
 */
export function submitGate(p: MyParcel): SubmitGate {
  if (p.sync_status !== "matched") {
    return { allowed: false, reason: "Dữ liệu thửa đất đang được đối chiếu với hệ thống đăng ký đất đai; tạm chưa nộp hồ sơ." };
  }
  if (p.trade_status === "locked") return { allowed: false, reason: "Thửa đất tạm khoá do lệch dữ liệu với hệ thống đăng ký đất đai." };
  if (p.trade_status === "not_digitized") return { allowed: false, reason: "Thửa đất chưa được số hoá." };
  if (p.trade_status === "restricted") {
    return { allowed: false, reason: p.trade_status_reason ?? "Thửa đất đang bị hạn chế quyền." };
  }
  return { allowed: true, reason: null };
}

export interface CheckLine {
  ok: boolean | "warn";
  text: string;
  detail?: string;
}

const RESTRICTION_TEXT: Record<string, string> = {
  mortgage: "Đang thế chấp",
  seizure: "Có văn bản kê biên",
  court_order: "Có quyết định của Toà án",
  planning_recovery: "Thuộc quy hoạch thu hồi đất",
  other: "Có hạn chế quyền khác",
};

/** Ba dòng kiểm trên mỗi thửa như artboard: thế chấp, văn bản ngăn chặn, quy hoạch. */
export function parcelChecks(p: MyParcel): CheckLine[] {
  const active = (p.restrictions ?? []).filter((r) => r.status === "active" || r.status === "expiring");
  const mortgage = active.find((r) => r.restriction_type === "mortgage");
  const blocking = active.filter((r) => r.restriction_type !== "mortgage" && r.restriction_type !== "planning_recovery");
  const lines: CheckLine[] = [
    mortgage
      ? { ok: false, text: RESTRICTION_TEXT.mortgage ?? "", detail: `${mortgage.issuing_authority}, từ ${formatDate(mortgage.effective_from)}. Cần giải chấp trước khi chuyển nhượng.` }
      : { ok: true, text: "Không có thế chấp" },
    blocking.length > 0
      ? { ok: false, text: RESTRICTION_TEXT[blocking[0]?.restriction_type ?? "other"] ?? "", detail: blocking[0]?.document_no }
      : { ok: true, text: "Không có văn bản ngăn chặn, kê biên" },
    p.planning_status
      ? { ok: "warn", text: p.planning_status, detail: p.planning_affected_area_m2 ? `Phần diện tích ảnh hưởng: ${p.planning_affected_area_m2} m²` : undefined }
      : { ok: true, text: "Không thuộc quy hoạch thu hồi đất" },
  ];
  return lines;
}

type MyParcelListMeta = { ilis_available?: boolean; ilis_synced_at?: string | null };

/** Dòng trạng thái đồng bộ iLIS ở đầu danh sách: cảnh báo bản sao, dòng "Đồng bộ lúc", hoặc không hiện gì. */
export type IlisSyncNotice = { kind: "stale"; syncedAt: string | null } | { kind: "synced"; syncedAt: string } | null;

/**
 * meta.ilis_synced_at vắng mặt và null cùng nghĩa "chưa có lần đồng bộ thành công hoặc không đọc được đầu nối"
 * (docs/04 QT-P6, task T2.C9): cả hai không hiện mốc giờ, không coi là lỗi.
 */
export function ilisSyncNotice(meta: MyParcelListMeta | null | undefined): IlisSyncNotice {
  if (!meta) return null;
  const syncedAt = typeof meta.ilis_synced_at === "string" && meta.ilis_synced_at !== "" ? meta.ilis_synced_at : null;
  if (meta.ilis_available === false) return { kind: "stale", syncedAt };
  return syncedAt ? { kind: "synced", syncedAt } : null;
}

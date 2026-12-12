// Logic thuần của màn A-11 Tích hợp hệ thống (Integrations.dc.html): nhãn enum, hành động xử lý theo mã
// lỗi, bảng đối chiếu hai cột (UI-06), kiểm thân quyết định theo lược đồ POST /admin/sync-errors/{id}/resolve.
// Enum lấy đúng từ contracts/openapi (khớp db/common, db/land_parcel); không thêm giá trị mới.
import type { components as Ig, paths as IgPaths } from "@/api/generated/integration-gateway";
import type { BadgeTone } from "@/design";
import { formatArea, formatVnd } from "@/lib/format";
import type { ToneLabel } from "../common/labels";

export type SyncError = Ig["schemas"]["SyncError"];
export type SyncErrorCode = Ig["schemas"]["SyncErrorCode"];
export type SyncErrorStatus = Ig["schemas"]["SyncErrorStatus"];
export type SyncJob = Ig["schemas"]["SyncJob"];
export type SyncJobType = Ig["schemas"]["SyncJobType"];
export type SyncJobStatus = NonNullable<SyncJob["status"]>;
export type IntegrationEndpoint = Ig["schemas"]["IntegrationEndpoint"];
export type IntegrationStatus = Ig["schemas"]["IntegrationStatus"];
export type ResolveBody =
  IgPaths["/admin/sync-errors/{id}/resolve"]["post"]["requestBody"]["content"]["application/json"];
export type ResolutionAction = ResolveBody["resolution_action"];

export const SYNC_ERROR_CODES: readonly SyncErrorCode[] = [
  "e_mismatch_owner",
  "e_area_diff",
  "e_addr_unresolved",
  "e_treasury_ref",
  "e_cert_not_found",
  "e_other",
];

/** Bốn mã có hàng riêng trên artboard và docs/07 A-11. */
export const QUEUE_GROUP_CODES: readonly SyncErrorCode[] = ["e_mismatch_owner", "e_area_diff", "e_addr_unresolved", "e_treasury_ref"];

/** Mô tả theo docs/03 mục sync_error_queue.error_code và artboard. */
export const SYNC_ERROR_TEXT: Readonly<Record<SyncErrorCode, string>> = {
  e_mismatch_owner: "Tên chủ sử dụng trên sàn khác với hồ sơ địa chính",
  e_area_diff: "Diện tích lệch quá 0,5% giữa trích lục bản đồ và Giấy chứng nhận",
  e_addr_unresolved: "Địa chỉ cũ tách vào nhiều đơn vị hành chính mới, không tự xác định được phường, xã",
  e_treasury_ref: "Giao dịch nộp tiền không khớp mã hồ sơ do người nộp ghi sai nội dung chuyển khoản",
  e_cert_not_found: "Không tìm thấy Giấy chứng nhận",
  e_other: "Lỗi khác",
};

/** Nút theo mã lỗi trên artboard: mỗi mã một hành động riêng, không dùng một nút chung (docs/07 A-11). */
export const SYNC_ERROR_ACTION_LABEL: Readonly<Record<SyncErrorCode, string>> = {
  e_mismatch_owner: "Đối chiếu",
  e_area_diff: "Đối chiếu",
  e_addr_unresolved: "Chọn đơn vị",
  e_treasury_ref: "Gán thủ công",
  e_cert_not_found: "Xem chi tiết",
  e_other: "Xem chi tiết",
};

/** Mã hiển thị kiểu artboard: E-MISMATCH-OWNER. */
export function displayErrorCode(code: SyncErrorCode | undefined): string {
  return code ? code.toUpperCase().replace(/_/g, "-") : "—";
}

export const SYNC_ERROR_STATUSES: readonly SyncErrorStatus[] = ["open", "investigating", "resolved", "ignored"];
export const PENDING_STATUSES: readonly SyncErrorStatus[] = ["open", "investigating"];

export const SYNC_ERROR_STATUS_VIEW: Readonly<Record<SyncErrorStatus, ToneLabel>> = {
  open: { label: "Chờ xử lý", tone: "e" },
  investigating: { label: "Đang xác minh", tone: "w" },
  resolved: { label: "Đã xử lý", tone: "ok" },
  ignored: { label: "Đã bỏ qua", tone: "m" },
};

export const RESOLUTION_ACTION_LABEL: Readonly<Record<ResolutionAction, string>> = {
  confirm_external: "Lấy theo hệ thống ngoài, cập nhật bản sao của sàn",
  confirm_platform: "Giữ dữ liệu sàn, sinh văn bản đề nghị sửa ở nguồn",
  select_admin_unit: "Chọn đơn vị hành chính hiện hành",
  manual_assign: "Gán thủ công",
  no_action: "Không xử lý",
};

export function resolutionActionLabel(action: string | null | undefined): string {
  if (!action) return "—";
  return (RESOLUTION_ACTION_LABEL as Readonly<Record<string, string>>)[action] ?? action;
}

export type ActionPlan =
  | { kind: "compare"; actions: readonly ResolutionAction[] }
  | { kind: "select_unit" }
  | { kind: "unavailable"; reason: string };

/**
 * Hành động xử lý được mở cho từng mã lỗi (QT-I2, QT-I3). Giao diện chỉ dựng ba quyết định
 * confirm_external, confirm_platform, select_admin_unit.
 */
export function actionPlan(code: SyncErrorCode | undefined): ActionPlan {
  switch (code) {
    case "e_mismatch_owner":
    case "e_area_diff":
      return { kind: "compare", actions: ["confirm_external", "confirm_platform"] };
    case "e_addr_unresolved":
      return { kind: "select_unit" };
    case "e_treasury_ref":
      // CẦN CHỐT: T2.11-MANUAL-ASSIGN — thân resolve không có trường khoản thu hoặc hồ sơ đích để gán;
      // đối soát Kho bạc gán thủ công qua POST /admin/reconciliations/{id}/resolve (A-07).
      return {
        kind: "unavailable",
        reason: "Gán thủ công khoản nộp tiền làm ở màn Tài chính và đặt cọc (đối soát Kho bạc); đặc tả hàng đợi chưa có trường khoản thu đích.",
      };
    default:
      // CẦN CHỐT: T2.11-ACTION-BY-CODE — chưa có quy tắc hành động cho e_cert_not_found và e_other.
      return { kind: "unavailable", reason: "Chưa có quy tắc xử lý cho mã lỗi này trong tài liệu nghiệp vụ; chuyển chi nhánh xem xét." };
  }
}

/** Độ dài tối thiểu của ghi chú quyết định (resolution_note minLength 10). */
export const RESOLUTION_NOTE_MIN = 10;

export interface ResolveDraft {
  action: ResolutionAction | "";
  adminUnitCode: string;
  note: string;
  unlockParcel: boolean;
}

/** Kiểm trước khi gửi; trả câu lỗi đầu tiên hoặc null. */
export function resolveError(draft: ResolveDraft, error: Pick<SyncError, "error_code" | "admin_unit_candidates">): string | null {
  const plan = actionPlan(error.error_code);
  if (plan.kind === "unavailable") return plan.reason;
  if (plan.kind === "compare" && !plan.actions.includes(draft.action as ResolutionAction)) return "Chọn cách xử lý lệch dữ liệu.";
  if (plan.kind === "select_unit") {
    if (draft.action !== "select_admin_unit") return "Chọn đơn vị hành chính hiện hành.";
    const codes = (error.admin_unit_candidates ?? []).map((c) => c.code);
    if (!codes.includes(draft.adminUnitCode)) return "Chỉ được chọn một đơn vị trong danh sách ứng viên.";
  }
  if (draft.note.trim().length < RESOLUTION_NOTE_MIN) return `Ghi chú căn cứ quyết định tối thiểu ${RESOLUTION_NOTE_MIN} ký tự.`;
  return null;
}

/** Thân yêu cầu đúng lược đồ; chỉ gửi admin_unit_code với select_admin_unit. */
export function buildResolveBody(draft: ResolveDraft): ResolveBody {
  const action = draft.action as ResolutionAction;
  return {
    resolution_action: action,
    resolution_note: draft.note.trim(),
    unlock_parcel: draft.unlockParcel,
    ...(action === "select_admin_unit" ? { admin_unit_code: draft.adminUnitCode } : {}),
  };
}

// ---- Bảng đối chiếu hai cột (UI-06) -------------------------------------------------------------

const FIELD_LABEL: Readonly<Record<string, string>> = {
  owner_name: "Tên chủ sử dụng",
  owner_full_name: "Tên chủ sử dụng",
  area_m2: "Diện tích",
  address_text: "Địa chỉ",
  legacy_address_text: "Địa chỉ ghi trên Giấy chứng nhận",
  admin_unit_code: "Mã phường, xã",
  certificate_no: "Số Giấy chứng nhận",
  map_sheet_no: "Số tờ bản đồ",
  parcel_no: "Số thửa",
  land_type_code: "Mã loại đất",
  amount_vnd: "Số tiền",
  transfer_content: "Nội dung chuyển khoản",
  case_code: "Mã hồ sơ",
};

export interface CompareRow {
  key: string;
  label: string;
  platform: string;
  external: string;
  differs: boolean;
}

function show(key: string, v: unknown): string {
  if (v === undefined || v === null || v === "") return "—";
  if (typeof v === "number") {
    if (key === "area_m2") return formatArea(v);
    if (key === "amount_vnd") return formatVnd(v);
    return String(v);
  }
  if (typeof v === "string" || typeof v === "boolean") return String(v);
  return JSON.stringify(v);
}

/** Hợp hai đối tượng theo khoá, giữ thứ tự xuất hiện; dòng lệch đánh dấu differs. */
export function compareRows(platform: Record<string, unknown> | null | undefined, external: Record<string, unknown> | null | undefined): CompareRow[] {
  const p = platform ?? {};
  const e = external ?? {};
  const keys = [...new Set([...Object.keys(p), ...Object.keys(e)])];
  return keys.map((key) => {
    const a = show(key, p[key]);
    const b = show(key, e[key]);
    return { key, label: FIELD_LABEL[key] ?? key, platform: a, external: b, differs: a !== b };
  });
}

// ---- Phiên đồng bộ ------------------------------------------------------------------------------

export const SYNC_JOB_TYPE_LABEL: Readonly<Record<SyncJobType, string>> = {
  ilis_full: "VNPT iLIS — toàn bộ",
  ilis_delta: "VNPT iLIS — thay đổi",
  treasury_reconcile: "Đối soát Kho bạc",
  planning_layer: "Lớp quy hoạch",
  tax_obligation: "Nghĩa vụ tài chính",
  notary_contract: "Hợp đồng công chứng",
  population_check: "Đối chiếu dân cư",
};

/** Hai loại chạy thủ công được (SyncJobCreate, CẦN CHỐT: T2.10-SYNC-JOB-BODY: chỉ đầu nối ilis). */
export const MANUAL_JOB_TYPES: readonly SyncJobType[] = ["ilis_delta", "ilis_full"];
export const MANUAL_JOB_ENDPOINT = "ilis";

export const SYNC_JOB_STATUS_VIEW: Readonly<Record<SyncJobStatus, ToneLabel>> = {
  queued: { label: "Đang chờ chạy", tone: "i" },
  running: { label: "Đang chạy", tone: "i" },
  succeeded: { label: "Hoàn tất", tone: "ok" },
  failed: { label: "Thất bại", tone: "e" },
  partial: { label: "Hoàn tất một phần", tone: "w" },
};

export const TRIGGER_KIND_LABEL: Readonly<Record<string, string>> = {
  schedule: "Theo lịch",
  manual: "Thủ công",
  event: "Theo sự kiện",
};

// ---- Đầu nối ------------------------------------------------------------------------------------

export const INTEGRATION_STATUS_VIEW: Readonly<Record<IntegrationStatus, ToneLabel>> = {
  healthy: { label: "Ổn định", tone: "ok" },
  degraded: { label: "Chậm", tone: "w" },
  down: { label: "Gián đoạn", tone: "e" },
  not_connected: { label: "Chưa kết nối", tone: "e" },
};

export function statusDotTone(status: IntegrationStatus | undefined): BadgeTone {
  return status ? INTEGRATION_STATUS_VIEW[status].tone : "m";
}

/** Độ trễ: đầu nối chưa kết nối hoặc chưa có số đo thì dấu gạch, không hiển thị 0 ms (docs/07 A-11). */
export function formatLatency(ep: Pick<IntegrationEndpoint, "status" | "avg_latency_ms">): string {
  if (ep.status === "not_connected" || ep.avg_latency_ms === null || ep.avg_latency_ms === undefined) return "—";
  return `${new Intl.NumberFormat("vi-VN").format(ep.avg_latency_ms)} ms`;
}

const pad = (n: string) => n.padStart(2, "0");

/**
 * Diễn đạt lịch cron năm trường cho các dạng thường gặp; dạng khác trả nguyên chuỗi cron
 * (không đoán nghĩa). null khi đầu nối không chạy theo lịch.
 */
export function describeCron(cron: string | null | undefined): string | null {
  if (!cron) return null;
  const f = cron.trim().split(/\s+/);
  if (f.length !== 5) return cron;
  const [m, h, dom, mon, dow] = f as [string, string, string, string, string];
  const fixedMinute = /^\d{1,2}$/.test(m);
  if (dom !== "*" || mon !== "*") return cron;
  const every = /^\*\/(\d+)$/.exec(h);
  if (every && fixedMinute && dow === "*") return `mỗi ${every[1]} giờ`;
  const hours = h.split(",");
  if (!fixedMinute || !hours.every((x) => /^\d{1,2}$/.test(x))) return cron;
  const times = hours.map((x) => `${pad(x)}:${pad(m)}`).join(" và ");
  if (dow === "*") return `${times} hằng ngày`;
  const DOW: Readonly<Record<string, string>> = { "0": "Chủ nhật", "1": "thứ Hai", "2": "thứ Ba", "3": "thứ Tư", "4": "thứ Năm", "5": "thứ Sáu", "6": "thứ Bảy", "7": "Chủ nhật" };
  return DOW[dow] ? `${times} ${DOW[dow]}` : cron;
}

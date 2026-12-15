// Mô hình dữ liệu màn A-12 Cài đặt hệ thống (Settings.dc.html), task T4.7.
// Nguồn: GET/PUT /admin/settings (transaction-service), GET /admin/ledger/status (blockchain-service).
import type { components as Bc } from "@/api/generated/blockchain-service";
import type { components as Tx } from "@/api/generated/transaction-service";
import { ARTICLE55_LABELS } from "@/design";
import { formatInt } from "@/lib/format";

export type AnchorNetwork = Bc["schemas"]["AnchorNetwork"];
export type LedgerRecordType = Bc["schemas"]["LedgerRecordType"];
export type SettingGroup = NonNullable<Tx["schemas"]["SystemSetting"]["group_code"]>;

export type PendingChange = Tx["schemas"]["SettingPendingChange"];

/** Khoá cấu hình (lược đồ T4.C2) với các trường luôn có mặt trong phản hồi được khai báo bắt buộc để dùng gọn. */
export type SystemSetting = Omit<Tx["schemas"]["SystemSetting"], "key" | "group_code" | "name" | "version"> & {
  key: string;
  group_code: SettingGroup;
  name: string;
  version: number;
};

export type SettingHistoryItem = Tx["schemas"]["SystemSettingHistoryEntry"];

function isSetting(v: unknown): v is SystemSetting {
  return typeof v === "object" && v !== null && "key" in v && "group_code" in v;
}

/**
 * Chuẩn hoá `data` của GET /admin/settings (T4.C2: đối tượng group_code → mảng SystemSetting) về một mảng khoá. Vẫn
 * nhận mảng hoặc một khoá để chịu được phản hồi cũ.
 */
export function normalizeSettings(data: unknown): SystemSetting[] {
  if (Array.isArray(data)) return data.filter(isSetting);
  if (isSetting(data)) return [data];
  if (typeof data === "object" && data !== null) {
    return Object.values(data as Record<string, unknown>).flatMap((g) => (Array.isArray(g) ? g.filter(isSetting) : []));
  }
  return [];
}

export function byGroup(all: readonly SystemSetting[], group: SettingGroup): SystemSetting[] {
  return all.filter((s) => s.group_code === group);
}

export function findSetting(all: readonly SystemSetting[], key: string): SystemSetting | undefined {
  return all.find((s) => s.key === key);
}

/** Mã quyền sửa theo nhóm (docs/06 mục 2.5; notification, security theo đề xuất T4.5, CẦN CHỐT: T4.5-SETTING-GROUP-PERMISSION). */
export const GROUP_PERMISSION: Readonly<Record<SettingGroup, string>> = {
  sla: "config.business_rule",
  control_threshold: "config.business_rule",
  automation: "config.automation",
  admin_catalog: "config.admin_unit",
  land_price: "config.land_price",
  template: "config.template",
  notification: "config.template",
  security: "config.business_rule",
};

/** Khoá có màn hình chỉnh riêng hoặc không được sửa ở đây (luôn áp dụng / thuộc màn khác). */
export const READ_ONLY_KEYS: ReadonlySet<string> = new Set([
  // Điều 55 đúng bốn khoản và luôn áp dụng (luật chung của task): không dựng công tắc bớt khoản.
  "article55_enabled_conditions",
  "ledger_primary_network",
  "ledger_secondary_network",
]);

/** Ba loại ghi mốc tức thời bắt buộc theo artboard và docs/07 A-12; privacy_request_decision bắt buộc từ T4.C1 (V011). */
export const MANDATORY_IMMEDIATE: readonly LedgerRecordType[] = ["case_approval", "case_rejection", "legal_data_change", "privacy_request_decision"];

export const RECORD_TYPE_LABEL: Readonly<Record<LedgerRecordType, string>> = {
  case_approval: "Duyệt hồ sơ",
  case_rejection: "Từ chối hồ sơ",
  case_step_change: "Chuyển bước hồ sơ",
  legal_data_change: "Sửa dữ liệu pháp lý",
  restriction_add: "Đặt ngăn chặn",
  restriction_remove: "Gỡ ngăn chặn",
  sync_error_resolution: "Xử lý lỗi đồng bộ",
  retention_destruction: "Tiêu huỷ tài liệu hết thời hạn lưu",
  periodic_report_finalize: "Chốt báo cáo định kỳ",
  privacy_request_decision: "Quyết định về yêu cầu của chủ thể dữ liệu",
  retention_legal_hold: "Đặt, gỡ cờ giữ lại pháp lý",
  setting_change: "Thay đổi cấu hình hệ thống",
  complaint_response: "Văn bản trả lời khiếu nại",
};

export const NETWORKS: readonly AnchorNetwork[] = ["local_hash_chain", "besu", "ndachain"];

export const NETWORK_TITLE: Readonly<Record<AnchorNetwork, string>> = {
  local_hash_chain: "Lớp 1 — Chuỗi băm nội bộ",
  besu: "Lớp 2 — Mạng Hyperledger Besu riêng cấp thành phố",
  ndachain: "Lớp 3 — NDAChain",
};

export const NETWORK_DESC: Readonly<Record<AnchorNetwork, string>> = {
  local_hash_chain:
    "Bảng transaction_hash_chain trong PostgreSQL, mỗi bản ghi chứa mã băm của bản ghi trước, kèm ký số PKI và dấu thời gian TSA.",
  besu: "Bốn validator cộng một boot node không tham gia đồng thuận. Đồng thuận IBFT 2.0, cần tối thiểu ba validator trực tuyến.",
  ndachain: "Nền tảng quốc gia, đích đến từ Phase 3. Chưa được cấp quyền ghi mốc — CẦN CHỐT: CC-10.",
};

export type LedgerLayerLike = Pick<Bc["schemas"]["LedgerLayerStatus"], "network" | "status" | "pending_count">;

/**
 * Lý do một lớp chưa đủ điều kiện làm primary (QT-S2a, QT-S2c): chưa kết nối, chưa ổn định, còn bản ghi chờ ghi mốc.
 * Mảng rỗng là đủ điều kiện. Lớp đang là primary không có lý do (không chọn lại).
 */
export function cutoverBlockers(layer: LedgerLayerLike | undefined): string[] {
  if (!layer) return ["Chưa đọc được trạng thái lớp này."];
  const out: string[] = [];
  if (layer.status === "not_connected") out.push("Lớp chưa kết nối.");
  else if (layer.status !== "healthy") out.push("Lớp chưa ở trạng thái ổn định.");
  if ((layer.pending_count ?? 0) > 0) out.push(`Còn ${formatInt(layer.pending_count)} bản ghi chờ ghi mốc trên lớp này.`);
  return out;
}

/** Hiển thị giá trị một khoá cấu hình kèm đơn vị; giá trị chưa có thì dấu gạch. */
export function formatSettingValue(s: Pick<SystemSetting, "value" | "value_type" | "unit">): string {
  const v = s.value;
  if (v === null || v === undefined || v === "") return "—";
  if (s.value_type === "boolean") return v === true ? "Bật" : "Tắt";
  if (s.value_type === "integer" || s.value_type === "decimal") {
    const n = typeof v === "number" ? v : Number(v);
    if (!Number.isFinite(n)) return "—";
    const text = new Intl.NumberFormat("vi-VN", { maximumFractionDigits: 2 }).format(n);
    return s.unit ? `${text} ${s.unit}` : text;
  }
  if (Array.isArray(v)) {
    if (v.length === 0) return "Chưa khai báo";
    // Mã điều kiện Điều 55 và loại ghi mốc hiển thị bằng nhãn tiếng Việt, không in mã kỹ thuật.
    return v.map((x) => ARTICLE55_LABELS[String(x) as keyof typeof ARTICLE55_LABELS] ?? RECORD_TYPE_LABEL[String(x) as LedgerRecordType] ?? String(x)).join(", ");
  }
  if (typeof v === "object") return "Cấu hình dạng bảng";
  return String(v);
}

/**
 * Chuyển chuỗi ô nhập về giá trị gửi PUT theo value_type. Trả `{ error }` khi không hợp lệ (ngoài khoảng min/max,
 * không phải số nguyên...).
 */
export function parseSettingInput(s: SystemSetting, raw: string): { value: unknown } | { error: string } {
  const text = raw.trim();
  if (s.value_type === "boolean") return { value: text === "true" };
  if (s.value_type === "integer" || s.value_type === "decimal") {
    if (text === "") return { error: "Nhập giá trị." };
    const n = Number(text.replace(",", "."));
    if (!Number.isFinite(n)) return { error: "Giá trị phải là số." };
    if (s.value_type === "integer" && !Number.isInteger(n)) return { error: "Giá trị phải là số nguyên." };
    if (s.min_value !== null && s.min_value !== undefined && n < s.min_value) return { error: `Giá trị tối thiểu là ${s.min_value}.` };
    if (s.max_value !== null && s.max_value !== undefined && n > s.max_value) return { error: `Giá trị tối đa là ${s.max_value}.` };
    return { value: n };
  }
  if (s.value_type === "array") {
    return { value: text.split(/\r?\n/).map((l) => l.trim()).filter(Boolean) };
  }
  if (text === "") return { error: "Nhập giá trị." };
  return { value: text };
}

/** Khoá được sửa bằng hộp thoại chung (kiểu số, bật tắt, chuỗi, danh sách dòng). Kiểu object sửa ở màn riêng. */
export function isInlineEditable(s: SystemSetting): boolean {
  if (!s.is_editable || READ_ONLY_KEYS.has(s.key) || s.key === "anchor_immediate") return false;
  return s.value_type !== "object" && s.value_type !== "enum";
}

/** Độ dài tối thiểu của lý do thay đổi (contracts/openapi transaction-service: change_note minLength 10). */
export const CHANGE_NOTE_MIN = 10;

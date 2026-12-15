// Mô hình màn A-18 Thời hạn lưu trữ dữ liệu (RetentionPolicy.dc.html), task T4.7.
import type { components as Dc } from "@/api/generated/document-service";
import type { BadgeTone } from "@/design";
import { formatInt } from "@/lib/format";

export type RetentionPolicy = Dc["schemas"]["RetentionPolicy"];
export type DueItem = Dc["schemas"]["RetentionDueItem"];
export type ExpiryAction = NonNullable<RetentionPolicy["action_on_expiry"]>;
export type StartEvent = NonNullable<RetentionPolicy["start_event"]>;
export type DueStatus = NonNullable<DueItem["status"]>;

export const EXPIRY_ACTION_LABEL: Readonly<Record<ExpiryAction, string>> = {
  archive: "Chuyển lưu trữ",
  review: "Rà soát trước khi quyết định",
  destroy: "Huỷ có biên bản",
};

export const START_EVENT_LABEL: Readonly<Record<StartEvent, string>> = {
  case_completed: "Từ khi hồ sơ hoàn tất",
  decision_issued: "Từ khi ban hành quyết định",
  fiscal_year_end: "Từ cuối năm tài chính",
  record_created: "Từ khi tạo bản ghi",
};

export const DUE_STATUS_VIEW: Readonly<Record<DueStatus, { label: string; tone: BadgeTone }>> = {
  due: { label: "Đến hạn, chờ duyệt", tone: "w" },
  confirmed: { label: "Đã duyệt tiêu huỷ", tone: "i" },
  destroyed: { label: "Đã tiêu huỷ", tone: "m" },
  on_hold: { label: "Đang giữ lại pháp lý", tone: "e" },
};

/**
 * Thời hạn lưu hiển thị: vĩnh viễn, số tháng, hoặc dấu gạch kèm "Chờ Sở xác định". Hệ thống không tự đặt con số thay Sở
 * (docs/07 A-18), nên không có giá trị mặc định nào.
 */
export function retentionText(p: Pick<RetentionPolicy, "retention_months" | "is_permanent">): { value: string; pending: boolean } {
  if (p.is_permanent) return { value: "Vĩnh viễn", pending: false };
  if (typeof p.retention_months === "number") return { value: `${formatInt(p.retention_months)} tháng`, pending: false };
  return { value: "—", pending: true };
}

export function hasRetention(p: Pick<RetentionPolicy, "retention_months" | "is_permanent">): boolean {
  return !retentionText(p).pending;
}

/** Mục đến hạn được xác nhận tiêu huỷ: đúng trạng thái `due` và không bị cờ giữ lại pháp lý. */
export function canConfirmDestruction(i: Pick<DueItem, "status" | "legal_hold">): boolean {
  return i.status === "due" && !i.legal_hold;
}

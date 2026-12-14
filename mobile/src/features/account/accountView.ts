// Logic hiển thị màn Tài khoản (C-15). Hàm thuần, có kiểm thử đơn vị.
import type { components } from "@/api/generated/identity-service";
import type { BadgeTone } from "@/design/status";

type PrivacyRequest = components["schemas"]["PrivacyRequest"];
type PrivacyRequestType = components["schemas"]["PrivacyRequestType"];
type PrivacyRequestStatus = components["schemas"]["PrivacyRequestStatus"];
type ConsentPurpose = components["schemas"]["ConsentPurpose"];

export const ACCOUNT_SECTIONS = [
  { key: "thong-tin", label: "Thông tin tài khoản" },
  { key: "du-lieu", label: "Dữ liệu của tôi" },
  { key: "thong-bao", label: "Thông báo" },
  { key: "tin-da-luu", label: "Tin đã lưu" },
  { key: "uy-quyen", label: "Uỷ quyền" },
  { key: "bao-mat", label: "Bảo mật" },
] as const;

export type AccountSection = (typeof ACCOUNT_SECTIONS)[number]["key"];

export function accountSection(value: string | null): AccountSection {
  return ACCOUNT_SECTIONS.find((s) => s.key === value)?.key ?? "thong-tin";
}

export const PRIVACY_TYPE_LABEL: Readonly<Record<PrivacyRequestType, string>> = {
  access: "Xem dữ liệu",
  export: "Tải bản sao dữ liệu",
  correction: "Sửa dữ liệu",
  deletion: "Xoá dữ liệu",
  restriction: "Hạn chế xử lý",
  objection: "Phản đối xử lý",
  consent_withdrawal: "Rút lại đồng ý",
};

export const PRIVACY_STATUS_VIEW: Readonly<Record<PrivacyRequestStatus, { label: string; tone: BadgeTone }>> = {
  submitted: { label: "Đã tiếp nhận", tone: "i" },
  assigned: { label: "Đã phân công", tone: "i" },
  processing: { label: "Đang xử lý", tone: "w" },
  answered: { label: "Đã trả lời", tone: "ok" },
  refused: { label: "Từ chối", tone: "e" },
  overdue: { label: "Quá hạn", tone: "e" },
};

/** Mục đích bắt buộc: không rút được (docs/07 C-15, hợp đồng DELETE /me/consents/{purpose}). */
export const MANDATORY_PURPOSES: ReadonlySet<ConsentPurpose> = new Set<ConsentPurpose>(["case_processing"]);

export function canWithdrawConsent(purpose: ConsentPurpose, isMandatory: boolean | undefined): boolean {
  return !isMandatory && !MANDATORY_PURPOSES.has(purpose);
}

export interface DueView {
  text: string;
  overdue: boolean;
}

const HOUR_MS = 3_600_000;

/**
 * Hạn trả lời yêu cầu của chủ thể dữ liệu. Hạn do máy chủ tính (due_at, 72 giờ theo giờ lịch); giao diện chỉ đếm
 * ngược, không tự cộng giờ và không nới hạn.
 */
export function privacyDueView(r: PrivacyRequest, now: Date): DueView | null {
  if (r.status === "answered" || r.status === "refused") return null;
  if (!r.due_at) return null;
  const left = new Date(r.due_at).getTime() - now.getTime();
  if (r.is_overdue || r.status === "overdue" || left <= 0) return { text: "Đã quá hạn trả lời", overdue: true };
  const hours = Math.floor(left / HOUR_MS);
  return { text: hours >= 1 ? `Còn ${hours} giờ` : "Còn dưới 1 giờ", overdue: false };
}

type NotificationChannel = components["schemas"]["NotificationChannel"];
export type NotificationTopic = "case_state" | "supplement" | "financial" | "area_news";

export const CHANNEL_LABEL: Readonly<Record<NotificationChannel, string>> = {
  in_app: "Trong ứng dụng",
  zalo: "Zalo",
  sms: "Tin nhắn SMS",
  email: "Thư điện tử",
};

export const TOPIC_LABEL: Readonly<Record<NotificationTopic, string>> = {
  case_state: "Thay đổi trạng thái hồ sơ",
  supplement: "Yêu cầu bổ sung giấy tờ (luôn bật)",
  financial: "Nghĩa vụ tài chính, phí và thuế",
  area_news: "Tin về khu vực có thửa đất của tôi",
};

/** Chủ đề "yêu cầu bổ sung" luôn bật: bỏ lỡ có thể khiến hồ sơ bị trả lại. */
export function withRequiredTopics(topics: readonly NotificationTopic[]): NotificationTopic[] {
  return topics.includes("supplement") ? [...topics] : [...topics, "supplement"];
}

/** Số điện thoại theo hợp đồng OnboardingRequest.phone. */
export const PHONE_PATTERN = /^0[0-9]{9}$/;

// Kiểm dữ liệu màn Hoàn thiện hồ sơ lần đầu (C-06). Hàm thuần, có kiểm thử đơn vị.
import type { components } from "@/api/generated/identity-service";
import { PHONE_PATTERN, withRequiredTopics, type NotificationTopic } from "../account/accountView";

type OnboardingRequest = components["schemas"]["OnboardingRequest"];
type Channel = components["schemas"]["NotificationChannel"];

// CẦN CHỐT: T2.8-POLICY-VERSION — hợp đồng chưa có endpoint trả phiên bản điều khoản, chính sách hiện hành.
// Dùng giá trị trong ví dụ docs/04 mục POST /me/onboarding cho tới khi có.
export const POLICY_VERSION = "2026.1";

export interface OnboardingForm {
  phone: string;
  email: string;
  channels: Channel[];
  topics: NotificationTopic[];
  actingAs: "individual" | "organization_representative";
  organizationId: string | null;
  acceptTerms: boolean;
  consentCaseProcessing: boolean;
  consentNotification: boolean;
  consentNewsletter: boolean;
}

export type OnboardingErrors = Partial<Record<"phone" | "email" | "channels" | "terms" | "caseProcessing", string>>;

const EMAIL_PATTERN = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

export function validateOnboarding(f: OnboardingForm): OnboardingErrors {
  const e: OnboardingErrors = {};
  if (f.phone === "") e.phone = "Nhập số điện thoại để nhận thông báo về hồ sơ.";
  else if (!PHONE_PATTERN.test(f.phone)) e.phone = "Số điện thoại gồm 10 chữ số, bắt đầu bằng 0.";
  if (f.email !== "" && !EMAIL_PATTERN.test(f.email)) e.email = "Thư điện tử chưa đúng định dạng.";
  if (f.channels.length === 0) e.channels = "Chọn ít nhất một kênh nhận thông báo.";
  if (!f.acceptTerms) e.terms = "Cần đồng ý điều khoản sử dụng để tiếp tục.";
  if (!f.consentCaseProcessing) {
    e.caseProcessing = "Cần đồng ý xử lý dữ liệu cá nhân để giải quyết hồ sơ; không có đồng ý này sàn không thể tiếp nhận hồ sơ của bạn.";
  }
  return e;
}

export function toOnboardingRequest(f: OnboardingForm): OnboardingRequest {
  return {
    phone: f.phone,
    email: f.email === "" ? null : f.email,
    notification_channels: f.channels,
    notification_topics: withRequiredTopics(f.topics),
    acting_as: f.actingAs,
    organization_id: f.actingAs === "organization_representative" ? f.organizationId : null,
    consents: [
      { purpose: "case_processing", granted: f.consentCaseProcessing, policy_version: POLICY_VERSION },
      { purpose: "case_notification", granted: f.consentNotification, policy_version: POLICY_VERSION },
      { purpose: "policy_newsletter", granted: f.consentNewsletter, policy_version: POLICY_VERSION },
    ],
    accepted_terms_version: POLICY_VERSION,
  };
}

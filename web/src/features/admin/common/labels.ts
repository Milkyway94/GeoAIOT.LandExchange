// Bảng ánh xạ enum → nhãn tiếng Việt và sắc thái cho cổng quản trị (UI-02). Enum lấy đúng từ
// contracts/openapi (khớp db/<schema>/migrations); không thêm giá trị mới.
import type { components as Bc } from "@/api/generated/blockchain-service";
import type { components as Lp } from "@/api/generated/land-parcel-service";
import type { components as Tx } from "@/api/generated/transaction-service";
import type { BadgeTone, CaseType } from "@/design";

export type RestrictionType = Lp["schemas"]["RestrictionType"];
export type RestrictionStatus = Lp["schemas"]["RestrictionStatus"];
export type RestrictionSource = Lp["schemas"]["RestrictionSource"];
export type RestrictionImpact = Lp["schemas"]["RestrictionImpact"];
export type ParcelSyncStatus = Lp["schemas"]["ParcelSyncStatus"];
export type CertificateStatus = Lp["schemas"]["CertificateStatus"];
export type DataSource = Tx["schemas"]["VerificationDataSource"];
export type RiskFlagCode = Tx["schemas"]["RiskFlagCode"];
export type AnchorNetwork = Bc["schemas"]["AnchorNetwork"];
export type AnchorRole = Bc["schemas"]["AnchorRole"];
export type AuditCategory = Bc["schemas"]["AuditCategory"];
export type AuditResult = Bc["schemas"]["AuditResult"];
export type DocSignatureStatus = Tx["schemas"]["DocumentSignatureStatus"];
export type DocReviewStatus = Tx["schemas"]["DocumentReviewStatus"];

export interface ToneLabel {
  label: string;
  tone: BadgeTone;
}

export const CASE_TYPE_LABEL: Readonly<Record<CaseType, string>> = {
  transfer: "Chuyển nhượng",
  gift: "Tặng cho",
  mortgage: "Thế chấp",
  inheritance: "Thừa kế",
  lease: "Cho thuê",
};

export const CASE_TYPES: readonly CaseType[] = ["transfer", "gift", "mortgage", "inheritance", "lease"];

export const RESTRICTION_TYPE_LABEL: Readonly<Record<RestrictionType, string>> = {
  seizure: "Kê biên thi hành án",
  mortgage: "Thế chấp",
  planning_recovery: "Quy hoạch thu hồi",
  court_order: "Toà án",
  other: "Khác",
};

export const RESTRICTION_TYPES: readonly RestrictionType[] = ["seizure", "mortgage", "planning_recovery", "court_order", "other"];

export const RESTRICTION_STATUS_VIEW: Readonly<Record<RestrictionStatus, ToneLabel>> = {
  active: { label: "Đang chặn", tone: "e" },
  expiring: { label: "Sắp hết hiệu lực", tone: "w" },
  // Hết hiệu lực không tự gỡ chặn (BR-033): nhãn nói rõ còn chờ cán bộ xác nhận.
  expired: { label: "Hết hiệu lực, chờ xác nhận gỡ", tone: "w" },
  released: { label: "Đã gỡ chặn", tone: "m" },
  pending_review: { label: "Chờ rà soát", tone: "i" },
};

export const RESTRICTION_IMPACT_LABEL: Readonly<Record<RestrictionImpact, string>> = {
  block_all: "Chặn toàn bộ",
  partial_limit: "Hạn chế một phần",
  informational: "Chỉ để biết",
};

export const RESTRICTION_SOURCE_LABEL: Readonly<Record<RestrictionSource, string>> = {
  ilis_sync: "Đăng ký thế chấp, đồng bộ từ VNPT iLIS",
  enforcement_agency: "Cơ quan Thi hành án dân sự",
  planning_db: "Cơ sở dữ liệu quy hoạch",
  court_manual: "Toà án nhân dân, nhập tay từ văn bản giấy",
  bank_manual: "Ngân hàng, nhập tay",
  officer_manual: "Cán bộ nhập tay",
};

export const RESTRICTION_SOURCES: readonly RestrictionSource[] = [
  "enforcement_agency",
  "ilis_sync",
  "planning_db",
  "court_manual",
  "bank_manual",
  "officer_manual",
];

/** Nguồn nhập tay bắt buộc kèm bản scan văn bản giấy (QT-R2, BR-036). */
export const MANUAL_SOURCES: readonly RestrictionSource[] = ["court_manual", "bank_manual", "officer_manual"];

export const SYNC_STATUS_VIEW: Readonly<Record<ParcelSyncStatus, ToneLabel>> = {
  matched: { label: "Khớp", tone: "ok" },
  syncing: { label: "Đang đồng bộ", tone: "i" },
  mismatched_owner: { label: "Lệch chủ SD", tone: "e" },
  mismatched_area: { label: "Lệch diện tích", tone: "e" },
  mismatched_address: { label: "Lệch địa chỉ", tone: "e" },
  not_found: { label: "Không có trên iLIS", tone: "w" },
};

export const CERT_STATUS_VIEW: Readonly<Record<CertificateStatus, ToneLabel>> = {
  issued: { label: "Đã cấp", tone: "ok" },
  processing: { label: "Đang xử lý", tone: "w" },
  not_issued: { label: "Chưa cấp", tone: "m" },
  revoked: { label: "Đã thu hồi", tone: "e" },
  replaced: { label: "Đã cấp đổi", tone: "m" },
};

export const DATA_SOURCE_LABEL: Readonly<Record<DataSource, string>> = {
  ilis: "VNPT iLIS",
  national_population_db: "CSDL quốc gia về dân cư",
  ward_committee: "UBND phường, xã",
  enforcement_agency: "Cơ quan Thi hành án dân sự",
  court: "Toà án nhân dân",
  planning_db: "CSDL quy hoạch",
  officer_manual: "Cán bộ kiểm thủ công",
};

export const RISK_FLAG_LABEL: Readonly<Record<RiskFlagCode, string>> = {
  low_price: "Giá khai thấp hơn bảng giá",
  quick_resale: "Bán lại nhanh",
  land_accumulation: "Tích tụ đất",
  high_value: "Giá trị lớn",
  owner_mismatch: "Lệch chủ sử dụng",
  area_mismatch: "Lệch diện tích",
};

/** Nhãn lớp sổ cái (UI-02 dùng chung cho UI-13, UI-28). Chỉ ở cổng quản trị. */
export const NETWORK_LABEL: Readonly<Record<AnchorNetwork, string>> = {
  local_hash_chain: "Chuỗi băm nội bộ",
  besu: "Mạng Besu riêng của thành phố",
  ndachain: "NDAChain",
};

export const ANCHOR_ROLE_LABEL: Readonly<Record<AnchorRole, string>> = {
  primary: "Đang là chính",
  secondary: "Đang ghi song song",
  archive: "Giữ lịch sử, vẫn ghi",
};

export const AUDIT_CATEGORY_LABEL: Readonly<Record<AuditCategory, string>> = {
  auth: "Đăng nhập",
  case_decision: "Quyết định hồ sơ",
  data_edit: "Chỉnh sửa dữ liệu",
  export: "Xuất dữ liệu",
  config_change: "Thay đổi cấu hình",
  permission_change: "Thay đổi phân quyền",
  integration: "Tích hợp",
  data_access: "Truy cập dữ liệu",
};

export const AUDIT_RESULT_VIEW: Readonly<Record<AuditResult, ToneLabel>> = {
  success: { label: "Thành công", tone: "ok" },
  failure: { label: "Thất bại", tone: "e" },
  needs_review: { label: "Cần xem xét", tone: "w" },
};

export const DOC_SIGNATURE_VIEW: Readonly<Record<DocSignatureStatus, ToneLabel>> = {
  valid: { label: "Hợp lệ", tone: "ok" },
  invalid: { label: "Không hợp lệ", tone: "e" },
  expired: { label: "Hết hạn CKS", tone: "e" },
  not_applicable: { label: "Không áp dụng", tone: "m" },
};

export const DOC_REVIEW_VIEW: Readonly<Record<DocReviewStatus, ToneLabel>> = {
  pending: { label: "Chờ rà soát", tone: "i" },
  accepted: { label: "Đã chấp nhận", tone: "ok" },
  rejected: { label: "Không chấp nhận", tone: "e" },
  resubmit_required: { label: "Yêu cầu nộp lại", tone: "w" },
};

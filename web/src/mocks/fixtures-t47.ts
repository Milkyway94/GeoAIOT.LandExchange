// DỮ LIỆU GIẢ LẬP cho các màn quản trị T4.7 — không phải số liệu thật của TP Cần Thơ. Mã mang tiền tố GL-, tên người là
// "giả lập". Khoá cấu hình chép đúng khoá nạp sẵn của db/transaction (V001); thời hạn lưu trữ để trống vì Sở chưa cung cấp.
import type { components as Dc } from "@/api/generated/document-service";
import type { components as Id } from "@/api/generated/identity-service";
import type { components as Lp } from "@/api/generated/land-parcel-service";
import type { components as Nt } from "@/api/generated/notification-service";
import type { components as Rp } from "@/api/generated/reporting-service";
import type { components as Tx } from "@/api/generated/transaction-service";
import { NINH_KIEU, TAN_AN, VI_THANH, HUNG_PHU, NHON_AI } from "./fixtures-public";

const id = (n: number) => `7d470000-0000-4000-8000-${String(n).padStart(12, "0")}`;
const ME = { id: "2d8b6e3a-0000-4000-8000-000000000001", full_name: "Cán bộ giả lập", unit_name: "Chi nhánh Văn phòng Đăng ký đất đai khu vực I" };
const OTHER = { id: "2d8b6e3a-0000-4000-8000-000000000002", full_name: "Cán bộ giả lập số 2", unit_name: ME.unit_name };
const ADMIN = { id: "7c1a0000-0000-4000-8000-000000001004", full_name: "Quản trị giả lập", unit_name: "Văn phòng Đăng ký đất đai (giả lập)" };

type Setting = Tx["schemas"]["SystemSetting"];
const s = (key: string, group: NonNullable<Setting["group_code"]>, name: string, value: unknown, type: NonNullable<Setting["value_type"]>, extra: Partial<Setting> = {}): Setting => ({
  key, group_code: group, name, value, value_type: type, description: null, unit: null, min_value: null, max_value: null,
  requires_leader_approval: false, is_editable: true, effective_from: "2026-10-01T00:00:00+07:00", version: 1, pending_change: null, ...extra,
});

export function mockSettings(): Setting[] {
  return [
    s("sla_step2_receive_days", "sla", "Thời hạn tiếp nhận hồ sơ", 1, "integer", { description: "Từ lúc công dân gửi đến khi cơ quan tiếp nhận", unit: "ngày làm việc", min_value: 1, max_value: 10 }),
    s("sla_step3_verify_days", "sla", "Thời hạn xác thực pháp lý", 3, "integer", { description: "Kiểm 4 điều kiện Điều 55 và giấy tờ kèm theo", unit: "ngày làm việc", min_value: 1, max_value: 30 }),
    s("sla_step4_publish_days", "sla", "Thời hạn công bố trên sàn", 1, "integer", { description: "Đăng tin sau khi đã xác thực", unit: "ngày làm việc", min_value: 1, max_value: 10 }),
    s("sla_step7_register_days", "sla", "Thời hạn đăng bộ, sang tên", 10, "integer", { description: "Cập nhật biến động và cấp Giấy chứng nhận mới", unit: "ngày làm việc", min_value: 1, max_value: 60 }),
    s("supplement_response_days", "sla", "Thời hạn công dân bổ sung hồ sơ", 15, "integer", { description: "Quá hạn không phản hồi thì hồ sơ bị trả lại", unit: "ngày", min_value: 1, max_value: 60 }),
    s("escrow_hold_days", "sla", "Thời hạn giữ tiền đặt cọc", 30, "integer", { description: "Quá hạn chưa ký hợp đồng thì hệ thống cảnh báo", unit: "ngày", min_value: 1, max_value: 180 }),
    s("two_level_approval_vnd", "control_threshold", "Giá trị cần duyệt hai cấp", 10_000_000_000, "integer", {
      description: "Giao dịch vượt ngưỡng phải có lãnh đạo đơn vị duyệt thêm", unit: "đồng", min_value: 0, requires_leader_approval: true,
      pending_change: { proposal_id: id(9001), new_value: 12_000_000_000, change_note: "Đề nghị giả lập nâng ngưỡng duyệt hai cấp", proposed_by_officer_id: ADMIN.id, proposed_by_label: ADMIN.full_name, proposed_at: "2026-12-12T09:14:00+07:00" },
    }),
    s("price_underreport_pct", "control_threshold", "Cảnh báo khai giá thấp", 10, "decimal", { description: "Giá khai thấp hơn bảng giá quá tỷ lệ này thì gắn cờ rủi ro", unit: "%", min_value: 0, max_value: 100, requires_leader_approval: true }),
    s("quick_resale_months", "control_threshold", "Cảnh báo sang tay nhanh", 6, "integer", { unit: "tháng", min_value: 1, max_value: 60, requires_leader_approval: true }),
    s("export_approval_records", "control_threshold", "Duyệt trước khi kết xuất", 500, "integer", { description: "Kết xuất vượt số bản ghi này cần lãnh đạo phê duyệt", unit: "bản ghi", min_value: 1, requires_leader_approval: true }),
    s("article55_enabled_conditions", "automation", "Điều kiện Điều 55 đang áp dụng", ["has_certificate", "no_dispute", "no_seizure", "within_term"], "array", { requires_leader_approval: true }),
    s("block_submit_when_article55_failed", "automation", "Chặn hồ sơ không đủ điều kiện ngay từ bước nộp", true, "boolean", { description: "Giảm số hồ sơ bị trả về sau", requires_leader_approval: true }),
    s("auto_suspend_on_restriction", "automation", "Tự tạm dừng hồ sơ khi thửa đất bị ngăn chặn", true, "boolean", { description: "Khi có văn bản kê biên, thế chấp hoặc quy hoạch mới ảnh hưởng tới thửa đất", requires_leader_approval: true }),
    s("auto_assign_by_area", "automation", "Tự phân công cán bộ theo địa bàn", true, "boolean", { description: "Hồ sơ được giao cho chi nhánh phụ trách phường, xã nơi có đất" }),
    s("anchor_immediate", "automation", "Loại bản ghi ghi mốc ngay, không chờ lô", ["case_approval", "case_rejection", "legal_data_change", "privacy_request_decision"], "array", { requires_leader_approval: true }),
    s("ledger_primary_network", "automation", "Lớp sổ cái primary của pha hiện tại", "besu", "enum", { requires_leader_approval: true }),
    s("ledger_secondary_network", "automation", "Lớp sổ cái secondary khi ghi kép", "local_hash_chain", "enum", { requires_leader_approval: true }),
    s("admin_catalog_version", "admin_catalog", "Phiên bản danh mục hành chính", "NQ-1668-2025-07-01", "string", { description: "Nghị quyết 1668/NQ-UBTVQH15, hiệu lực 01/7/2025, 103 phường và xã", requires_leader_approval: true }),
    s("officer_ip_allowlist", "security", "Dải IP được đăng nhập cổng quản trị", ["10.0.0.0/8 (giả lập)"], "array", { description: "Chỉ cho đăng nhập từ mạng cơ quan", requires_leader_approval: true }),
    s("officer_session_idle_minutes", "security", "Thời gian hết phiên khi không hoạt động", 30, "integer", { unit: "phút", min_value: 5, max_value: 480 }),
  ];
}

export const MOCK_SETTING_HISTORY: Tx["schemas"]["SystemSettingHistoryEntry"][] = [
  { id: id(9001), setting_key: "two_level_approval_vnd", change_kind: "proposed", proposal_id: id(9001), old_value: 10_000_000_000, new_value: 12_000_000_000, change_note: "Đề nghị giả lập nâng ngưỡng duyệt hai cấp", changed_by_label: ADMIN.full_name, pending: true, created_at: "2026-12-12T09:14:00+07:00" },
  { id: id(9002), setting_key: "sla_step3_verify_days", change_kind: "applied", old_value: 5, new_value: 3, change_note: "Rút ngắn thời hạn xác thực (giả lập)", changed_by_label: ADMIN.full_name, effective_from: "2026-11-28T15:40:00+07:00", pending: false, created_at: "2026-11-28T15:40:00+07:00" },
];

export const MOCK_PRICE_PERIODS = [
  { period_id: id(9101), period_name: "Bảng giá đất giả lập 2026", valid_from: "2026-01-01", valid_to: null, legal_basis: "Quyết định giả lập GL-01/2026", price_row_count: 1200 },
];
export const MOCK_K_COEFFICIENTS = [
  { id: id(9111), land_type_code: "ODT", admin_unit_code: null, coefficient: 1.15, valid_from: "2026-01-01", valid_to: null, legal_basis: "Quyết định giả lập", version: 1 },
  { id: id(9112), land_type_code: "NNP", admin_unit_code: null, coefficient: 1, valid_from: "2026-01-01", valid_to: null, legal_basis: "Quyết định giả lập", version: 1 },
];

// ---- Báo cáo (A-09): số giả lập ----
export const MOCK_CASE_VOLUME: Rp["schemas"]["CaseVolumeReport"] = {
  case_count: 48,
  total_value_vnd: 96_400_000_000,
  monthly: ["2026-01", "2026-02", "2026-03", "2026-04", "2026-05", "2026-06", "2026-07", "2026-08", "2026-09", "2026-10", "2026-11", "2026-12"].map((month, i) => ({
    month, case_count: [12, 15, 14, 18, 21, 19, 23, 26, 24, 29, 31, 18][i] ?? 0, total_value_vnd: null,
  })),
};
export const MOCK_BY_CASE_TYPE: Rp["schemas"]["CaseTypeReport"]["items"] = [
  { case_type: "transfer", case_count: 30, total_value_vnd: 72_000_000_000, completed_count: 12, rejected_count: 2, returned_count: 1 },
  { case_type: "mortgage", case_count: 9, total_value_vnd: 18_000_000_000, completed_count: 4, rejected_count: 0, returned_count: 0 },
  { case_type: "gift", case_count: 5, total_value_vnd: 4_400_000_000, completed_count: 2, rejected_count: 1, returned_count: 0 },
  { case_type: "inheritance", case_count: 4, total_value_vnd: 2_000_000_000, completed_count: 1, rejected_count: 0, returned_count: 1 },
];
export const MOCK_ARTICLE55: Rp["schemas"]["Article55PassRateReport"]["conditions"] = [
  { condition_code: "has_certificate", pass_count: 46, fail_count: 1, pending_count: 1, manual_check_count: 0, pass_rate_pct: 97.87, rejected_case_count: 1 },
  { condition_code: "no_dispute", pass_count: 45, fail_count: 2, pending_count: 1, manual_check_count: 0, pass_rate_pct: 95.74, rejected_case_count: 2 },
  { condition_code: "no_seizure", pass_count: 47, fail_count: 0, pending_count: 1, manual_check_count: 0, pass_rate_pct: 100, rejected_case_count: 0 },
  { condition_code: "within_term", pass_count: 46, fail_count: 1, pending_count: 1, manual_check_count: 0, pass_rate_pct: 97.87, rejected_case_count: 1 },
];

export const MOCK_REVENUE: Rp["schemas"]["RevenueReport"] = {
  total_amount_vnd: 1_240_000_000,
  items: [
    { fee_type: "registration_fee", month: "2026-11", amount_vnd: 640_000_000, item_count: 18 },
    { fee_type: "personal_income_tax", month: "2026-11", amount_vnd: 600_000_000, item_count: 12 },
  ],
};

// ---- Báo cáo định kỳ (A-20) ----
export const MOCK_SCHEDULES: Rp["schemas"]["PeriodicReportSchedule"][] = [
  { code: "gl_monthly_trading", name: "Tình hình giao dịch bất động sản qua sàn (giả lập)", frequency: "monthly", due_offset_days: 5, recipient_label: "Sở Nông nghiệp và Môi trường", template_code: null, is_active: true, version: 1 },
  { code: "gl_monthly_revenue", name: "Tình hình thu ngân sách từ giao dịch đất đai qua sàn (giả lập)", frequency: "monthly", due_offset_days: 8, recipient_label: "Sở Tài chính", template_code: null, is_active: true, version: 1 },
  { code: "gl_quarterly_complaints", name: "Tình hình khiếu nại liên quan hồ sơ trên sàn (giả lập)", frequency: "quarterly", due_offset_days: 10, recipient_label: "Thanh tra thành phố", template_code: null, is_active: true, version: 1 },
];
const BRANCH = { id: "b1000000-0000-4000-8000-000000000001", branch_code: "KV-GL-I", name: "Chi nhánh Văn phòng Đăng ký đất đai khu vực I (giả lập)" };
export function mockPeriodicReports(): Rp["schemas"]["PeriodicReport"][] {
  return [
    { id: id(9201), schedule_code: "gl_monthly_revenue", period_label: "Tháng 11/2026", period_from: "2026-11-01", period_to: "2026-11-30", due_at: "2026-12-08T17:00:00+07:00", status: "overdue", registry_branch: BRANCH, prepared_by: undefined, prepared_at: null, finalized_at: null, figures: {}, version: 1 },
    { id: id(9202), schedule_code: "gl_monthly_trading", period_label: "Tháng 11/2026", period_from: "2026-11-01", period_to: "2026-11-30", due_at: "2026-12-05T17:00:00+07:00", status: "finalized", registry_branch: BRANCH, prepared_by: OTHER, prepared_at: "2026-12-03T10:00:00+07:00", finalized_by: ME, finalized_at: "2026-12-04T15:00:00+07:00", figures: { case_count: 31, total_value_vnd: 62_000_000_000, revenue_total_vnd: 1_240_000_000 }, version: 3 },
    { id: id(9203), schedule_code: "gl_quarterly_complaints", period_label: "Quý IV/2026", period_from: "2026-10-01", period_to: "2026-12-31", due_at: "2027-01-10T17:00:00+07:00", status: "preparing", registry_branch: BRANCH, prepared_by: ME, prepared_at: "2026-12-08T09:00:00+07:00", finalized_at: null, figures: { case_count: 48, total_value_vnd: 96_400_000_000, revenue_total_vnd: 1_900_000_000, by_case_type: MOCK_BY_CASE_TYPE, notes: "Số liệu tháng 12 còn đang diễn ra (giả lập)." }, version: 2 },
    { id: id(9204), schedule_code: "gl_monthly_trading", period_label: "Tháng 12/2026", period_from: "2026-12-01", period_to: "2026-12-31", due_at: "2027-01-05T17:00:00+07:00", status: "not_started", registry_branch: BRANCH, prepared_at: null, finalized_at: null, figures: {}, version: 1 },
  ];
}

// ---- Chất lượng dữ liệu (A-19) ----
export const MOCK_DQ_ISSUES: Rp["schemas"]["DataQualityIssue"][] = [
  { id: id(9301), sync_error_id: null, issue_code: "e_mismatch_owner", severity: "high", parcel_code: "148-GL-2026", admin_unit: TAN_AN, platform_value: "Công dân giả lập A", external_value: "Công dân giả lập A1", detected_at: "2026-12-09T03:00:00+07:00", occurrence_count: 1, status: "open", blocks_transaction: true },
  { id: id(9302), sync_error_id: null, issue_code: "e_area_diff", severity: "medium", parcel_code: "091-GL-2026", admin_unit: NINH_KIEU, platform_value: "845,00 m²", external_value: "851,20 m²", detected_at: "2026-12-05T22:00:00+07:00", occurrence_count: 2, status: "open", blocks_transaction: false },
  { id: id(9303), sync_error_id: null, issue_code: "e_addr_unresolved", severity: "low", parcel_code: "203-GL-2026", admin_unit: HUNG_PHU, platform_value: null, external_value: "Xã giả lập cũ", detected_at: "2026-12-09T04:00:00+07:00", occurrence_count: 1, status: "investigating", blocks_transaction: false },
];
export const MOCK_DQ_THRESHOLDS: Rp["schemas"]["DataQualityThreshold"][] = [
  { code: "area_diff_pct", name: "Lệch diện tích bản đồ và Giấy chứng nhận", value_type: "percent", value: 0.5, min_value: 0, max_value: 10, effective_from: "2026-10-01T00:00:00+07:00", version: 1 },
];

// ---- Bản đồ chuyển đổi địa chỉ (A-13) ----
type Mapping = Lp["schemas"]["AdminUnitMapping"];
const m = (n: number, oldCode: string, label: string, prov: string, cur: Lp["schemas"]["AdminUnitRef"], confidence: NonNullable<Mapping["confidence"]>, extra: Partial<Mapping> = {}): Mapping => ({
  id: id(n), old_unit_code: oldCode, new_unit_code: cur.code, is_ambiguous: false, resolution_hint: null, effective_date: "2025-07-01",
  legal_basis: "Nghị quyết 1668/NQ-UBTVQH15", legacy_address_text: label, legacy_unit_code: oldCode, legacy_province_code: prov,
  current_unit: cur, confidence, mapping_version: "NQ-1668-2025-07-01", effective_from: "2025-07-01", note: null, version: 1, ...extra,
});
export const MOCK_MAPPINGS: Mapping[] = [
  m(9401, "GL-OLD-01", "Phường giả lập cũ 1", "92", NINH_KIEU, "exact"),
  m(9402, "GL-OLD-02", "Phường giả lập cũ 2", "92", NINH_KIEU, "probable"),
  m(9403, "GL-OLD-03", "Xã giả lập cũ 3", "92", NHON_AI, "needs_officer_confirmation", { is_ambiguous: true, resolution_hint: "Tờ bản đồ 01–09 (giả lập)" }),
  m(9404, "GL-OLD-03", "Xã giả lập cũ 3", "92", TAN_AN, "needs_officer_confirmation", { is_ambiguous: true, resolution_hint: "Tờ bản đồ 10–14 (giả lập)" }),
  m(9405, "GL-OLD-04", "Phường giả lập cũ 4", "93", VI_THANH, "exact"),
  m(9406, "GL-OLD-05", "Phường giả lập cũ 5", "94", HUNG_PHU, "exact"),
];

// ---- Tin tức (A-21) ----
type News = Nt["schemas"]["NewsItem"];
export function mockAdminNews(): News[] {
  return [
    { id: id(9501), slug: "gl-thong-bao-1", title: "Thông báo giả lập về lịch tiếp nhận hồ sơ", summary: "Nội dung giả lập.", body: "Toàn văn giả lập.", category: "announcement", status: "published", drafted_by: OTHER, published_by: ME, published_at: "2026-12-05T08:00:00+07:00", is_pinned: true, version_is_pinned: true, version_history: [{ version_no: 1, published_at: "2026-12-05T08:00:00+07:00", withdrawn_at: null }], version: 2 },
    { id: id(9502), slug: "gl-huong-dan-1", title: "Hướng dẫn giả lập tra cứu mã xác minh", summary: "Nội dung giả lập.", body: "Toàn văn giả lập.", category: "guide", status: "draft", drafted_by: OTHER, is_pinned: false, version_is_pinned: true, version: 1 },
    { id: id(9503), slug: "gl-huong-dan-2", title: "Dự thảo giả lập hướng dẫn nộp hồ sơ thừa kế", summary: "Nội dung giả lập.", body: "Toàn văn giả lập.", category: "guide", status: "draft", drafted_by: ME, is_pinned: false, version_is_pinned: false, version: 1 },
    { id: id(9504), slug: "gl-gia-dat-1", title: "Thông báo giả lập về bảng giá đất (đã thu hồi)", summary: "Nội dung giả lập.", body: "Toàn văn giả lập.", category: "price_notice", status: "withdrawn", drafted_by: OTHER, published_by: ME, published_at: "2026-10-14T08:00:00+07:00", withdrawn_at: "2026-10-20T10:00:00+07:00", withdraw_reason: "Sai sót nội dung — số liệu sai so với văn bản gốc (giả lập)", withdrawn_by: ME, is_pinned: false, version_is_pinned: false, version: 3 },
  ];
}

// ---- Biểu mẫu và mẫu thông báo (A-15) ----
type DocTemplate = Dc["schemas"]["DocumentTemplate"];
export function mockDocTemplates(): DocTemplate[] {
  return [
    {
      code: "form_change_registration", name: "Đơn đăng ký biến động quyền sử dụng đất (giả lập)", description: null, status: "published", published_version_no: 2, published_at: "2026-10-01T00:00:00+07:00", open_draft_id: id(9612), version: 3,
      versions: [
        { id: id(9611), template_code: "form_change_registration", version_no: 2, body: "Kính gửi {{don_vi_xu_ly}}\nNgười đề nghị: {{ho_ten}}\nThửa đất: {{ma_thua_dat}}", placeholders: ["don_vi_xu_ly", "ho_ten", "ma_thua_dat"], status: "published", drafted_by: OTHER, drafted_at: "2026-09-20T09:00:00+07:00", published_by: ME, published_at: "2026-10-01T00:00:00+07:00", effective_from: "2026-10-01T00:00:00+07:00", version: 2 },
        { id: id(9612), template_code: "form_change_registration", version_no: 3, body: "Kính gửi {{don_vi_xu_ly}}\nNgười đề nghị: {{ho_ten}}\nThửa đất: {{ma_thua_dat}} tại {{phuong_xa}}", placeholders: ["don_vi_xu_ly", "ho_ten", "ma_thua_dat", "phuong_xa"], status: "draft", change_note: "Thêm phường, xã (giả lập)", drafted_by: ADMIN, drafted_at: "2026-12-10T09:00:00+07:00", version: 1 },
      ],
    },
    { code: "form_data_destruction_record", name: "Biên bản huỷ dữ liệu hết thời hạn lưu (giả lập)", description: null, status: "draft", published_version_no: null, published_at: null, open_draft_id: id(9621), version: 1,
      versions: [{ id: id(9621), template_code: "form_data_destruction_record", version_no: 1, body: "Biên bản huỷ {{nhom_du_lieu}}, số bản ghi {{so_ban_ghi}}", placeholders: ["nhom_du_lieu", "so_ban_ghi"], status: "draft", drafted_by: ME, drafted_at: "2026-12-01T09:00:00+07:00", version: 1 }] },
  ];
}
type NotifyTemplate = Nt["schemas"]["ContentTemplate"];
export function mockNotifyTemplates(): NotifyTemplate[] {
  return [
    {
      code: "case_rejected", name: "Thông báo từ chối hồ sơ kèm căn cứ pháp lý (giả lập)", kind: "notification_template", channels: ["in_app", "sms", "email"], published_version_no: 3, published_at: "2026-12-01T00:00:00+07:00", status: "published",
      open_draft_id: "6f3e0000-0000-4000-8000-000000000001", version: 4,
      versions: [
        { id: id(9701), version_no: 3, version: 1, title: "Hồ sơ {{case_code}} không được chấp thuận", body: "Hồ sơ {{case_code}} bị từ chối. Lý do: {{reject_reason}}. Căn cứ: {{legal_basis}}.", placeholders: ["case_code", "reject_reason", "legal_basis"], status: "published", drafted_by: OTHER, drafted_at: "2026-11-20T09:00:00+07:00", published_by: ME, published_at: "2026-12-01T00:00:00+07:00", effective_from: "2026-12-01T00:00:00+07:00", change_note: "Bỏ ô nhập tự do (giả lập)" },
        { id: "6f3e0000-0000-4000-8000-000000000001", version_no: 4, version: 1, title: "Hồ sơ {{case_code}} không được chấp thuận", body: "Hồ sơ {{case_code}} bị từ chối. Lý do: {{reject_reason}}. Căn cứ: {{legal_basis}}.", placeholders: ["case_code", "reject_reason", "legal_basis"], status: "draft", drafted_by: ADMIN, drafted_at: "2026-12-11T09:00:00+07:00", change_note: "Sửa câu chữ (giả lập)" },
      ],
    },
    {
      code: "case_returned", name: "Thông báo trả lại hồ sơ do quá hạn bổ sung (giả lập)", kind: "notification_template", channels: ["in_app", "sms"], published_version_no: 1, published_at: "2026-12-01T00:00:00+07:00", status: "published", open_draft_id: null, version: 1,
      versions: [{ id: id(9711), version_no: 1, version: 1, title: "Hồ sơ {{case_code}} bị trả lại", body: "Hồ sơ {{case_code}} bị trả lại vì quá hạn bổ sung. Bạn nộp hồ sơ mới khi đủ giấy tờ.", placeholders: ["case_code"], status: "published", drafted_by: OTHER, drafted_at: "2026-11-25T09:00:00+07:00", published_at: "2026-12-01T00:00:00+07:00" }],
    },
  ];
}

// ---- Thời hạn lưu trữ (A-18): thời hạn để trống vì Sở chưa cung cấp danh mục ----
type Policy = Dc["schemas"]["RetentionPolicy"];
const p = (code: string, name: string, group: string, action: Policy["action_on_expiry"], basis: string): Policy => ({
  code, name, document_group: group, retention_months: null, is_permanent: false, start_event: "case_completed", action_on_expiry: action, legal_basis: basis, effective_from: "2026-10-01", effective_to: null, updated_by: null, version: 1,
});
export function mockRetentionPolicies(): Policy[] {
  return [
    p("case_file", "Hồ sơ giao dịch", "case_file", "archive", "Pháp luật về lưu trữ · danh mục hồ sơ lưu trữ của Sở"),
    p("case_document", "Giấy tờ đính kèm", "case_document", "archive", "Pháp luật về lưu trữ · gắn với thời hạn của hồ sơ gốc"),
    p("integration_log", "Nhật ký gọi kết nối", "integration_log", "destroy", "TCVN 11930:2017 — yêu cầu ghi nhật ký truy cập"),
    p("search_history", "Dữ liệu tra cứu", "search_history", "review", "NĐ 13/2023/NĐ-CP — không lưu lâu hơn thời gian cần thiết"),
  ];
}
export function mockLegalHolds(): Dc["schemas"]["RetentionLegalHold"][] {
  return [
    { id: id(9801), case_id: "7c1a0000-0000-4000-8000-000000000001", case_code: "GL-HS-2026-0001", admin_unit: TAN_AN, reason: "Đang có khiếu nại (giả lập)", basis_document_no: null, set_by: ME, set_at: "2026-12-02T08:00:00+07:00", released_by: null, released_at: null, release_reason: null, held_item_count: 6, version: 1 },
  ];
}

// ---- Yêu cầu của chủ thể dữ liệu (A-17) ----
type Privacy = Id["schemas"]["PrivacyRequest"];
const pr = (n: number, code: string, type: NonNullable<Privacy["request_type"]>, status: NonNullable<Privacy["status"]>, received: string, due: string, overdue: boolean, officer?: typeof ME): Privacy => ({
  id: id(n), request_code: code, request_type: type, status, subject_scope: "all", request_text: "Nội dung yêu cầu giả lập của công dân.", related_case_id: null, related_case_code: null,
  subject_full_name: "Công dân giả lập", subject_national_id_masked: "0920******12", received_at: received, due_at: due, due_basis: "khoan_5_dieu_16_nd_13_2023",
  deadline_hours: 72, deadline_counts_calendar_hours: true, reminder_before_hours: 12, assigned_officer: officer, answered_at: null, response_text: null, refusal_legal_basis: null, is_overdue: overdue, version: 1,
});
export function mockPrivacyRequests(): Privacy[] {
  return [
    pr(9901, "YC-GL-0004", "deletion", "processing", "2026-12-12T09:14:00+07:00", "2026-12-15T09:14:00+07:00", false, ME),
    pr(9902, "YC-GL-0003", "access", "assigned", "2026-12-13T15:02:00+07:00", "2026-12-16T15:02:00+07:00", false, OTHER),
    pr(9903, "YC-GL-0002", "deletion", "submitted", "2026-12-08T14:20:00+07:00", "2026-12-11T14:20:00+07:00", true),
    { ...pr(9904, "YC-GL-0001", "consent_withdrawal", "answered", "2026-12-05T08:30:00+07:00", "2026-12-08T08:30:00+07:00", false, OTHER), answered_at: "2026-12-06T10:00:00+07:00", response_text: "Đã dừng xử lý dữ liệu dựa trên sự đồng ý từ thời điểm rút lại (giả lập)." },
  ];
}

// ---- Phiên của tài khoản khác (A-16) ----
export const MOCK_USER_SESSIONS: Id["schemas"]["OfficerSession"][] = [
  { sid: "gia-lap-sid-2a", is_current: false, device_label: "Máy tính · trình duyệt (giả lập)", client_ip_masked: "10.72.3.•••", second_factor_method: "totp", started_at: "2026-12-14T07:58:00+07:00", last_seen_at: "2026-12-14T15:29:00+07:00", expires_at: "2026-12-14T15:58:00+07:00", needs_review: false },
  { sid: "gia-lap-sid-2b", is_current: false, device_label: "Máy tính · trình duyệt khác (giả lập)", client_ip_masked: "10.72.19.•••", second_factor_method: "totp", started_at: "2026-12-14T13:14:00+07:00", last_seen_at: "2026-12-14T15:12:00+07:00", expires_at: "2026-12-14T21:14:00+07:00", needs_review: true },
];

// ---- Phản ánh, khiếu nại, tố cáo (cán bộ) ----
type Complaint = Tx["schemas"]["Complaint"];
export function mockAdminComplaints(): Complaint[] {
  return [
    { id: id(9951), complaint_code: "PA-GL-0001", complaint_type: "feedback", case_code: "GL-HS-2026-0001", title: "Phản ánh giả lập: hồ sơ quá hạn xác thực", status: "processing", receipt_no: "BN-GL-0001", submitted_at: "2026-12-08T09:00:00+07:00", due_at: "2026-12-23T17:00:00+07:00", assigned_unit: "Chi nhánh khu vực I (giả lập)", appeal_round: 1, responses: [], content: "Nội dung phản ánh giả lập.", is_identity_protected: false, identity_hidden: false, overdue: false, version: 2 },
    { id: id(9952), complaint_code: "KN-GL-0002", complaint_type: "appeal", case_code: "GL-HS-2026-0003", title: "Khiếu nại giả lập quyết định từ chối hồ sơ", status: "submitted", receipt_no: "BN-GL-0002", submitted_at: "2026-11-10T09:00:00+07:00", due_at: "2026-12-10T17:00:00+07:00", appeal_round: 1, responses: [], content: "Nội dung khiếu nại giả lập.", filed_after_deadline: false, is_identity_protected: false, identity_hidden: false, overdue: true, version: 1 },
    { id: id(9953), complaint_code: "TC-GL-0003", complaint_type: "denunciation", case_code: null, title: "Tố cáo giả lập hành vi của cán bộ", status: "submitted", receipt_no: "BN-GL-0003", submitted_at: "2026-12-12T09:00:00+07:00", due_at: "2027-01-11T17:00:00+07:00", appeal_round: 1, responses: [], content: "Nội dung tố cáo giả lập.", is_identity_protected: true, identity_hidden: true, reporter_citizen_id: null, overdue: false, version: 1 },
  ];
}

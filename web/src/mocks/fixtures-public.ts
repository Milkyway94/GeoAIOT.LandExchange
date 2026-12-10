// DỮ LIỆU GIẢ LẬP cho tám màn công khai (T1.10) — không phải số liệu thật của TP Cần Thơ.
// Mọi khối hiển thị dữ liệu này đều kèm nhãn "Dữ liệu giả lập" (MockNote). Kiểu lấy từ client sinh.
import type { components as Notification } from "@/api/generated/notification-service";
import type { components as Reporting } from "@/api/generated/reporting-service";
import type { components as Transaction } from "@/api/generated/transaction-service";
import type { components as LandParcel } from "@/api/generated/land-parcel-service";

type ListingSummary = Transaction["schemas"]["ListingSummary"];
type ListingDetail = Transaction["schemas"]["ListingDetail"];
type CitizenCaseSummary = Transaction["schemas"]["CitizenCaseSummary"];
type NewsItem = Notification["schemas"]["NewsItem"];
type DigitizationCoverage = Reporting["schemas"]["DigitizationCoverage"];
type MarketPriceSummary = Reporting["schemas"]["MarketPriceSummary"];
type AdminDashboard = Reporting["schemas"]["AdminDashboard"];
type AdminUnitReportRow = Reporting["schemas"]["AdminUnitReportRow"];
type MapCluster = LandParcel["schemas"]["MapCluster"];

const PUBLISHER = { full_name: "Cán bộ giả lập", unit_name: "Sở Nông nghiệp và Môi trường" };

// Mã đơn vị và mã địa bàn cũ là mã giả lập (tiền tố GL-); mã chính thức CẦN CHỐT ở docs/03.
const NINH_KIEU = { code: "GL-NK", name: "Phường Ninh Kiều", level: "ward" as const, legacy_province_code: "GL-CT" };
const TAN_AN = { code: "GL-TA", name: "Phường Tân An", level: "ward" as const, legacy_province_code: "GL-CT" };
const HUNG_PHU = { code: "GL-HP", name: "Phường Hưng Phú", level: "ward" as const, legacy_province_code: "GL-CT" };
const NHON_AI = { code: "GL-NA", name: "Xã Nhơn Ái", level: "commune" as const, legacy_province_code: "GL-CT" };
const VI_THANH = { code: "GL-VT", name: "Phường Vị Thanh", level: "ward" as const, legacy_province_code: "GL-HG" };

const ODT = { code: "ODT", name: "Đất ở tại đô thị" };
const NNP = { code: "NNP", name: "Đất nông nghiệp" };
const TMD = { code: "TMD", name: "Đất thương mại, dịch vụ" };

export const MOCK_LISTINGS: readonly ListingSummary[] = [
  {
    id: "0b6f4c1e-0000-4000-8000-000000000001",
    case_code: "GL-HP-0001",
    title: "Đất ở, KDC Hưng Phú, phường Hưng Phú",
    address_display: "Khu dân cư Hưng Phú, phường Hưng Phú (địa chỉ giả lập)",
    admin_unit: HUNG_PHU,
    land_type: ODT,
    area_m2: 120,
    price_vnd: 2_800_000_000,
    price_per_m2: 23_333_333,
    status: "published",
    article55_passed_count: 4,
    verified_by_agency: "Chi nhánh Văn phòng Đăng ký đất đai (giả lập)",
    verified_at: "2026-12-04T09:00:00+07:00",
    map_sheet_no: "25",
    parcel_no: "148",
    certificate_no: "GL 000001",
    term_type: "indefinite",
    published_at: "2026-12-05T08:00:00+07:00",
    centroid: { lon: 105.776, lat: 10.012 },
  },
  {
    id: "0b6f4c1e-0000-4000-8000-000000000002",
    case_code: "GL-NA-0002",
    title: "Đất nông nghiệp, xã Nhơn Ái",
    address_display: "Ấp giả lập, xã Nhơn Ái",
    admin_unit: NHON_AI,
    land_type: NNP,
    area_m2: 500,
    price_vnd: 1_200_000_000,
    price_per_m2: 2_400_000,
    status: "published",
    article55_passed_count: 4,
    verified_by_agency: "Chi nhánh Văn phòng Đăng ký đất đai (giả lập)",
    verified_at: "2026-12-02T09:00:00+07:00",
    map_sheet_no: "08",
    parcel_no: "312",
    certificate_no: "GL 000002",
    term_type: "fixed_term",
    published_at: "2026-12-03T08:00:00+07:00",
    centroid: { lon: 105.68, lat: 9.99 },
  },
  {
    id: "0b6f4c1e-0000-4000-8000-000000000003",
    case_code: "GL-NK-0003",
    title: "Đất thương mại, mặt tiền đường 30/4, phường Ninh Kiều",
    address_display: "Đường 30/4, phường Ninh Kiều (địa chỉ giả lập)",
    admin_unit: NINH_KIEU,
    land_type: TMD,
    area_m2: 200,
    price_vnd: 8_500_000_000,
    price_per_m2: 42_500_000,
    status: "pending_verification",
    article55_passed_count: 3,
    verified_by_agency: null,
    verified_at: null,
    map_sheet_no: "12",
    parcel_no: "067",
    certificate_no: "GL 000003",
    term_type: "indefinite",
    published_at: null,
    centroid: { lon: 105.78, lat: 10.03 },
  },
  {
    id: "0b6f4c1e-0000-4000-8000-000000000004",
    case_code: "GL-TA-0004",
    title: "Đất ở, đường Nguyễn Văn Cừ, phường Tân An",
    address_display: "Đường Nguyễn Văn Cừ, phường Tân An (địa chỉ giả lập)",
    admin_unit: TAN_AN,
    land_type: ODT,
    area_m2: 85.5,
    price_vnd: 1_950_000_000,
    price_per_m2: 22_807_017,
    status: "deposited",
    article55_passed_count: 4,
    verified_by_agency: "Chi nhánh Văn phòng Đăng ký đất đai (giả lập)",
    verified_at: "2026-11-27T09:00:00+07:00",
    map_sheet_no: "19",
    parcel_no: "225",
    certificate_no: "GL 000004",
    term_type: "indefinite",
    published_at: "2026-11-28T08:00:00+07:00",
    centroid: { lon: 105.765, lat: 10.04 },
  },
  {
    id: "0b6f4c1e-0000-4000-8000-000000000005",
    case_code: "GL-VT-0005",
    title: "Đất ở, phường Vị Thanh",
    address_display: "Phường Vị Thanh (địa chỉ giả lập)",
    admin_unit: VI_THANH,
    land_type: ODT,
    area_m2: 150,
    price_vnd: 980_000_000,
    price_per_m2: 6_533_333,
    status: "expired",
    article55_passed_count: 4,
    verified_by_agency: "Chi nhánh Văn phòng Đăng ký đất đai (giả lập)",
    verified_at: "2026-10-20T09:00:00+07:00",
    map_sheet_no: "03",
    parcel_no: "089",
    certificate_no: "GL 000005",
    term_type: "indefinite",
    published_at: "2026-10-25T08:00:00+07:00",
    centroid: { lon: 105.47, lat: 9.78 },
  },
];

const ARTICLE55_PASS: NonNullable<ListingDetail["article55"]> = [
  { condition_code: "has_certificate", legal_clause: "Khoản 1", result: "pass", source_reference: "VNPT iLIS (giả lập)" },
  { condition_code: "no_dispute", legal_clause: "Khoản 2", result: "pass", source_reference: "Không có đơn tranh chấp đang thụ lý (giả lập)" },
  { condition_code: "no_seizure", legal_clause: "Khoản 3", result: "pass", source_reference: "Không có văn bản ngăn chặn (giả lập)" },
  { condition_code: "within_term", legal_clause: "Khoản 4", result: "pass", source_reference: "VNPT iLIS (giả lập)" },
];

/** Chi tiết tin: tin 1 đã ghi mốc; tin 3 có điều kiện kiểm thủ công và mốc đang chờ; tin 5 đã hết hạn. */
export function mockListingDetail(id: string): ListingDetail | undefined {
  const base = MOCK_LISTINGS.find((l) => l.id === id);
  if (!base) return undefined;
  const pendingCheck = base.status === "pending_verification";
  return {
    ...base,
    description: "Mô tả giả lập do người đăng tin khai.",
    parcel: {
      parcel_code: `${base.parcel_no ?? "000"}-GL-2026`,
      map_sheet_no: base.map_sheet_no ?? "",
      parcel_no: base.parcel_no ?? "",
      address_text: base.address_display ?? null,
      admin_unit: base.admin_unit,
      land_type: base.land_type,
      area_m2: base.area_m2,
      term_type: base.term_type,
      term_end_date: base.term_type === "fixed_term" ? "2046-12-31" : null,
      certificate_no: base.certificate_no ?? null,
      certificate_issued_date: "2020-03-15",
      ownership_form: "sole",
      use_origin: "Nhà nước giao đất có thu tiền sử dụng đất (giả lập)",
      planning_status: "Phù hợp quy hoạch sử dụng đất (giả lập)",
      centroid: base.centroid,
    },
    media: [],
    contact_phone_masked: null,
    article55: pendingCheck
      ? ARTICLE55_PASS.map((c) =>
          c.condition_code === "no_dispute" ? { ...c, result: "manual_check", source_reference: "Toà án chưa kết nối, cán bộ kiểm thủ công (giả lập)" } : c,
        )
      : ARTICLE55_PASS,
    case_progress: pendingCheck
      ? { state: "verifying", step_no: 3, step_label: "Xác thực PL" }
      : base.status === "deposited"
        ? { state: "deposit_held", step_no: 5, step_label: "Đặt cọc" }
        : { state: "published", step_no: 4, step_label: "Đăng sàn" },
    blockchain_anchor: pendingCheck
      ? { status: "pending", anchor_mode: "batch", network: "local_hash_chain", anchor_role: "primary" }
      : {
          status: "confirmed",
          anchor_mode: "batch",
          network: "local_hash_chain",
          anchor_role: "primary",
          cross_checked_at: base.verified_at ?? null,
        },
  };
}

export const MOCK_NEWS: readonly NewsItem[] = [
  {
    id: "1c7a5d2f-0000-4000-8000-000000000001",
    slug: "gia-lap-trien-khai-san",
    title: "Triển khai Sàn giao dịch đất đai điện tử (tin giả lập)",
    summary: "Tin giả lập dùng để kiểm tra giao diện, không phải thông báo thật của cơ quan.",
    body: "Đoạn thứ nhất của tin giả lập.\n\nĐoạn thứ hai của tin giả lập.",
    category: "announcement",
    status: "published",
    published_by: PUBLISHER,
    published_at: "2026-12-01T08:00:00+07:00",
    version: 1,
  },
  {
    id: "1c7a5d2f-0000-4000-8000-000000000002",
    slug: "gia-lap-huong-dan-vneid",
    title: "Hướng dẫn đăng nhập bằng tài khoản định danh điện tử VNeID (tin giả lập)",
    summary: "Tin giả lập dùng để kiểm tra giao diện.",
    body: "## Bước 1\nNội dung giả lập.\n\n## Bước 2\nNội dung giả lập.",
    category: "guide",
    status: "published",
    published_by: PUBLISHER,
    published_at: "2026-11-25T08:00:00+07:00",
    version: 1,
  },
  {
    id: "1c7a5d2f-0000-4000-8000-000000000003",
    slug: "gia-lap-van-ban-moi",
    title: "Văn bản mới về điều kiện giao dịch qua sàn (tin giả lập)",
    summary: "Tin giả lập dùng để kiểm tra giao diện.",
    body: "Nội dung giả lập.",
    category: "policy",
    status: "published",
    published_by: PUBLISHER,
    published_at: "2026-11-18T08:00:00+07:00",
    version: 1,
  },
  {
    id: "1c7a5d2f-0000-4000-8000-000000000004",
    slug: "gia-lap-bang-gia",
    title: "Thông báo về bảng giá đất (tin giả lập)",
    summary: "Tin giả lập dùng để kiểm tra giao diện.",
    body: "Nội dung giả lập.",
    category: "price_notice",
    status: "published",
    published_by: PUBLISHER,
    published_at: "2026-11-03T08:00:00+07:00",
    version: 1,
  },
  {
    id: "1c7a5d2f-0000-4000-8000-000000000005",
    slug: "dieu-khoan-su-dung",
    title: "Điều khoản sử dụng",
    summary: "Bản giả lập để kiểm tra giao diện.",
    body: "## 1. Phạm vi áp dụng\nNội dung giả lập của điều 1.\n\n## 2. Tài khoản và xác thực\nNội dung giả lập của điều 2.\n\n## 3. Trách nhiệm về thông tin đăng tải\nNội dung giả lập của điều 3.\n\n## 4. Giới hạn trách nhiệm của đơn vị vận hành\nNội dung giả lập của điều 4.\n\n## 5. Hành vi bị nghiêm cấm\nNội dung giả lập của điều 5.\n\n## 6. Thay đổi điều khoản\nNội dung giả lập của điều 6.",
    category: "policy",
    status: "published",
    published_by: PUBLISHER,
    published_at: "2026-01-01T00:00:00+07:00",
    version: 1,
  },
  {
    id: "1c7a5d2f-0000-4000-8000-000000000006",
    slug: "gia-lap-tin-da-thu-hoi",
    title: "Tin đã thu hồi (tin giả lập)",
    summary: "Tin giả lập dùng để kiểm tra dải thông báo đã thu hồi.",
    body: "Nội dung giả lập của tin đã thu hồi.",
    category: "announcement",
    status: "withdrawn",
    published_by: PUBLISHER,
    published_at: "2026-10-01T08:00:00+07:00",
    withdrawn_at: "2026-10-15T08:00:00+07:00",
    withdraw_reason: "Lý do thu hồi giả lập.",
    version: 2,
  },
];

export const MOCK_CASES: readonly CitizenCaseSummary[] = [
  {
    id: "3e9c7f4b-0000-4000-8000-000000000001",
    case_code: "GL-HS-0001",
    case_type: "transfer",
    state: "verifying",
    step_no: 3,
    parcel_code: "148-GL-2026",
    address_display: "Phường Hưng Phú (địa chỉ giả lập)",
    declared_price_vnd: 2_800_000_000,
    citizen_action_required: false,
    submitted_at: "2026-12-01T09:00:00+07:00",
    version: 1,
  },
  {
    id: "3e9c7f4b-0000-4000-8000-000000000002",
    case_code: "GL-HS-0002",
    case_type: "mortgage",
    state: "awaiting_supplement",
    step_no: 3,
    parcel_code: "312-GL-2026",
    address_display: "Xã Nhơn Ái (địa chỉ giả lập)",
    declared_price_vnd: null,
    citizen_action_required: true,
    citizen_action_label: "Bổ sung giấy tờ",
    action_due_at: "2026-12-20T17:00:00+07:00",
    submitted_at: "2026-11-20T09:00:00+07:00",
    version: 1,
  },
  {
    id: "3e9c7f4b-0000-4000-8000-000000000003",
    case_code: "GL-HS-0003",
    case_type: "transfer",
    state: "rejected",
    step_no: 3,
    parcel_code: "067-GL-2026",
    address_display: "Phường Ninh Kiều (địa chỉ giả lập)",
    declared_price_vnd: 8_500_000_000,
    citizen_action_required: false,
    submitted_at: "2026-11-02T09:00:00+07:00",
    version: 1,
  },
];

// Mẫu số của tỷ lệ số hoá CẦN CHỐT (D-07, CC-39): hợp đồng buộc trả null cho tới khi chốt.
const NO_RATE = { total_parcel_count: null, digitized_rate_pct: null };

export const MOCK_COVERAGE: DigitizationCoverage = {
  totals: { digitized_parcel_count: 1000, ...NO_RATE, admin_unit_count: 103, ward_count: 31, commune_count: 72 },
  by_legacy_province: [
    { legacy_province_code: "GL-CT", legacy_province_name: "Cần Thơ (cũ)", ward_count: 1, commune_count: 1, digitized_parcel_count: 500, ...NO_RATE },
    { legacy_province_code: "GL-ST", legacy_province_name: "Sóc Trăng (cũ)", ward_count: 1, commune_count: 1, digitized_parcel_count: 300, ...NO_RATE },
    { legacy_province_code: "GL-HG", legacy_province_name: "Hậu Giang (cũ)", ward_count: 1, commune_count: 1, digitized_parcel_count: 200, ...NO_RATE },
  ],
  by_admin_unit: [
    { admin_unit: NINH_KIEU, registry_branch: { branch_code: "GL-KV", name: "Chi nhánh giả lập" }, digitized_parcel_count: 120, ...NO_RATE },
    { admin_unit: TAN_AN, registry_branch: { branch_code: "GL-KV", name: "Chi nhánh giả lập" }, digitized_parcel_count: 90, ...NO_RATE },
  ],
};

export const MOCK_MARKET: MarketPriceSummary = {
  admin_unit: TAN_AN,
  transaction_count: 4,
  min_price_per_m2_vnd: 7_800_000,
  median_price_per_m2_vnd: 9_150_000,
  max_price_per_m2_vnd: 11_200_000,
  monthly_medians: [
    { month: "2026-10", median_price_per_m2_vnd: 8_600_000 },
    { month: "2026-11", median_price_per_m2_vnd: 9_000_000 },
    { month: "2026-12", median_price_per_m2_vnd: 9_400_000 },
  ],
  recent_transactions: [
    { completed_month: "2026-12", land_type: ODT, area_m2: 312, price_per_m2_vnd: 9_400_000 },
    { completed_month: "2026-11", land_type: ODT, area_m2: 186, price_per_m2_vnd: 11_200_000 },
    { completed_month: "2026-10", land_type: TMD, area_m2: 240, price_per_m2_vnd: 7_800_000 },
  ],
};

export const MOCK_LAND_PRICE = {
  zone: { name: "Đường giả lập — Phường Tân An" },
  land_type: ODT,
  period: { name: "Bảng giá giả lập", effective_from: "2026-01-01" },
  k_coefficient: 1.15,
  positions: [
    { position_code: "position_1" as const, position_desc: "Mặt tiền đường", price_per_m2: 8_400_000, price_after_k_per_m2: 9_660_000 },
    { position_code: "position_2" as const, position_desc: "Hẻm rộng từ 5 m", price_per_m2: 5_040_000, price_after_k_per_m2: 5_796_000 },
    { position_code: "position_3" as const, position_desc: "Hẻm rộng 3 m đến dưới 5 m", price_per_m2: 3_360_000, price_after_k_per_m2: 3_864_000 },
    { position_code: "position_4" as const, position_desc: "Hẻm rộng dưới 3 m", price_per_m2: 2_520_000, price_after_k_per_m2: 2_898_000 },
  ],
  notice: "Giá bảng là căn cứ tính thuế, lệ phí và tiền sử dụng đất, không phải giá thị trường.",
};

export const MOCK_CLUSTERS: readonly MapCluster[] = MOCK_LISTINGS.filter((l) => l.centroid).map((l) => ({
  lon: l.centroid?.lon,
  lat: l.centroid?.lat,
  parcel_count: 1,
  price_min_vnd: l.price_vnd,
  price_max_vnd: l.price_vnd,
  radius_m: 50,
}));

export const MOCK_DASHBOARD: AdminDashboard = {
  case_count: 40,
  previous_case_count: 32,
  awaiting_verification_count: 6,
  avg_processing_days: 2.5,
  user_count: null,
  new_user_count: null,
  total_value_vnd: 96_000_000_000,
  previous_total_value_vnd: 80_000_000_000,
  overdue_case_count: 1,
  digitization: { digitized_parcel_count: 1000, total_parcel_count: null, digitized_rate_pct: null },
};

export const MOCK_BY_LEGACY: readonly AdminUnitReportRow[] = [
  { legacy_province_code: "GL-CT", legacy_province_name: "Cần Thơ (cũ)", ward_count: 1, commune_count: 1, case_count: 20, total_value_vnd: 50_000_000_000 },
  { legacy_province_code: "GL-ST", legacy_province_name: "Sóc Trăng (cũ)", ward_count: 1, commune_count: 1, case_count: 12, total_value_vnd: 26_000_000_000 },
  { legacy_province_code: "GL-HG", legacy_province_name: "Hậu Giang (cũ)", ward_count: 1, commune_count: 1, case_count: 8, total_value_vnd: 20_000_000_000 },
];

export const MOCK_BY_UNIT: readonly AdminUnitReportRow[] = [
  { admin_unit: NINH_KIEU, case_count: 9, total_value_vnd: 30_000_000_000 },
  { admin_unit: TAN_AN, case_count: 6, total_value_vnd: 12_000_000_000 },
  { admin_unit: VI_THANH, case_count: 4, total_value_vnd: 7_000_000_000 },
];

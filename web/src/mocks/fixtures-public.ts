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

const PUBLISHER = { full_name: "Nguyễn Thanh Tùng", unit_name: "Sở Nông nghiệp và Môi trường TP. Cần Thơ" };

// Mã đơn vị và mã địa bàn cũ là mã giả lập (tiền tố GL-); mã chính thức CẦN CHỐT ở docs/03.
export const NINH_KIEU = { code: "GL-NK", name: "Phường Ninh Kiều", level: "ward" as const, legacy_province_code: "GL-CT" };
export const TAN_AN = { code: "GL-TA", name: "Phường Tân An", level: "ward" as const, legacy_province_code: "GL-CT" };
export const HUNG_PHU = { code: "GL-HP", name: "Phường Hưng Phú", level: "ward" as const, legacy_province_code: "GL-CT" };
export const NHON_AI = { code: "GL-NA", name: "Xã Nhơn Ái", level: "commune" as const, legacy_province_code: "GL-CT" };
export const VI_THANH = { code: "GL-VT", name: "Phường Vị Thanh", level: "ward" as const, legacy_province_code: "GL-HG" };

const ODT = { code: "ODT", name: "Đất ở tại đô thị" };
const NNP = { code: "NNP", name: "Đất nông nghiệp khác" };
const TMD = { code: "TMD", name: "Đất thương mại, dịch vụ" };

export const MOCK_LISTINGS: readonly ListingSummary[] = [
  {
    id: "0b6f4c1e-0000-4000-8000-000000000001",
    case_code: "GL-HP-0001",
    title: "Nhà ở riêng lẻ tại KDC Hưng Phú, phường Hưng Phú",
    address_display: "Khu dân cư Hưng Phú, phường Hưng Phú, TP. Cần Thơ",
    admin_unit: HUNG_PHU,
    land_type: ODT,
    area_m2: 120,
    price_vnd: 2_800_000_000,
    price_per_m2: 23_333_333,
    status: "published",
    article55_passed_count: 4,
    verified_by_agency: "Chi nhánh Văn phòng Đăng ký đất đai khu vực I",
    verified_at: "2026-12-04T09:00:00+07:00",
    map_sheet_no: "25",
    parcel_no: "148",
    certificate_no: "CT-021045",
    term_type: "indefinite",
    published_at: "2026-12-05T08:00:00+07:00",
    centroid: { lon: 105.776, lat: 10.012 },
  },
  {
    id: "0b6f4c1e-0000-4000-8000-000000000002",
    case_code: "GL-NA-0002",
    title: "Đất trồng cây lâu năm, xã Nhơn Ái",
    address_display: "Ấp Nhơn Lộc, xã Nhơn Ái, TP. Cần Thơ",
    admin_unit: NHON_AI,
    land_type: NNP,
    area_m2: 500,
    price_vnd: 1_200_000_000,
    price_per_m2: 2_400_000,
    status: "published",
    article55_passed_count: 4,
    verified_by_agency: "Chi nhánh Văn phòng Đăng ký đất đai khu vực I",
    verified_at: "2026-12-02T09:00:00+07:00",
    map_sheet_no: "08",
    parcel_no: "312",
    certificate_no: "CT-021046",
    term_type: "fixed_term",
    published_at: "2026-12-03T08:00:00+07:00",
    centroid: { lon: 105.68, lat: 9.99 },
  },
  {
    id: "0b6f4c1e-0000-4000-8000-000000000003",
    case_code: "GL-NK-0003",
    title: "Đất thương mại, mặt tiền đường 30/4, phường Ninh Kiều",
    address_display: "Số 120 đường 30/4, phường Ninh Kiều, TP. Cần Thơ",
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
    certificate_no: "CT-021047",
    term_type: "indefinite",
    published_at: null,
    centroid: { lon: 105.78, lat: 10.03 },
  },
  {
    id: "0b6f4c1e-0000-4000-8000-000000000004",
    case_code: "GL-TA-0004",
    title: "Đất ở, đường Nguyễn Văn Cừ, phường Tân An",
    address_display: "Số 88 đường Nguyễn Văn Cừ, phường Tân An, TP. Cần Thơ",
    admin_unit: TAN_AN,
    land_type: ODT,
    area_m2: 85.5,
    price_vnd: 1_950_000_000,
    price_per_m2: 22_807_017,
    status: "deposited",
    article55_passed_count: 4,
    verified_by_agency: "Chi nhánh Văn phòng Đăng ký đất đai khu vực I",
    verified_at: "2026-11-27T09:00:00+07:00",
    map_sheet_no: "19",
    parcel_no: "225",
    certificate_no: "CT-021048",
    term_type: "indefinite",
    published_at: "2026-11-28T08:00:00+07:00",
    centroid: { lon: 105.765, lat: 10.04 },
  },
  {
    id: "0b6f4c1e-0000-4000-8000-000000000005",
    case_code: "GL-VT-0005",
    title: "Đất ở, phường Vị Thanh",
    address_display: "Đường Võ Văn Kiệt, phường Vị Thanh, TP. Cần Thơ",
    admin_unit: VI_THANH,
    land_type: ODT,
    area_m2: 150,
    price_vnd: 980_000_000,
    price_per_m2: 6_533_333,
    status: "expired",
    article55_passed_count: 4,
    verified_by_agency: "Chi nhánh Văn phòng Đăng ký đất đai khu vực I",
    verified_at: "2026-10-20T09:00:00+07:00",
    map_sheet_no: "03",
    parcel_no: "089",
    certificate_no: "CT-021049",
    term_type: "indefinite",
    published_at: "2026-10-25T08:00:00+07:00",
    centroid: { lon: 105.47, lat: 9.78 },
  },
];

const ARTICLE55_PASS: NonNullable<ListingDetail["article55"]> = [
  { condition_code: "has_certificate", legal_clause: "Khoản 1", result: "pass", source_reference: "VNPT iLIS" },
  { condition_code: "no_dispute", legal_clause: "Khoản 2", result: "pass", source_reference: "Không có đơn tranh chấp đang thụ lý" },
  { condition_code: "no_seizure", legal_clause: "Khoản 3", result: "pass", source_reference: "Không có văn bản ngăn chặn" },
  { condition_code: "within_term", legal_clause: "Khoản 4", result: "pass", source_reference: "VNPT iLIS" },
];

/** Chi tiết tin: tin 1 đã ghi mốc; tin 3 có điều kiện kiểm thủ công và mốc đang chờ; tin 5 đã hết hạn. */
export function mockListingDetail(id: string): ListingDetail | undefined {
  const base = MOCK_LISTINGS.find((l) => l.id === id);
  if (!base) return undefined;
  const pendingCheck = base.status === "pending_verification";
  return {
    ...base,
    description: "Diện tích đất ở tại đô thị, thổ cư 100%, hiện trạng đất trống, bàn giao mặt bằng ngay. Giấy chứng nhận hợp pháp, không tranh chấp.",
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
      use_origin: "Nhận chuyển nhượng quyền sử dụng đất",
      planning_status: "Phù hợp quy hoạch sử dụng đất",
      centroid: base.centroid ?? undefined,
    },
    media: [],
    contact_phone_masked: null,
    article55: pendingCheck
      ? ARTICLE55_PASS.map((c) =>
          c.condition_code === "no_dispute" ? { ...c, result: "manual_check", source_reference: "Toà án chưa kết nối, cán bộ kiểm thủ công" } : c,
        )
      : ARTICLE55_PASS,
    case_progress: pendingCheck
      ? { state: "verifying", step_no: 3, step_label: "Xác thực PL" }
      : base.status === "deposited"
        ? { state: "deposit_held", step_no: 5, step_label: "Đặt cọc" }
        : { state: "published", step_no: 4, step_label: "Đăng sàn" },
    // Kiểm bổ sung thứ năm, mảng riêng ngoài Điều 55 (QT-L6). Tin đang chờ: mảng rỗng là chưa kiểm, không phải đạt.
    supplementary_checks: pendingCheck
      ? []
      : [
          {
            check_code: "no_right_restriction",
            legal_clause: "Luật Đất đai 2024",
            result: "pass",
            source_reference: "Không đang thế chấp, không thuộc quy hoạch thu hồi, không có quyết định hạn chế quyền",
            checked_at: base.verified_at ?? null,
          },
        ],
    // PublicAnchorRef (QT-L5). CẦN CHỐT: CC-103 — nguồn mã xác minh chưa có, service trả null tới khi chốt,
    // nên dữ liệu giả lập cũng để null: không bao giờ sinh mã giả, kể cả ở môi trường giả lập.
    blockchain_anchor: pendingCheck
      ? { status: "pending", verification_code: null, anchored_at: null }
      : { status: "confirmed", verification_code: null, anchored_at: base.verified_at ?? null },
  };
}

const NEWS_SOURCE: readonly NewsItem[] = [
  {
    id: "1c7a5d2f-0000-4000-8000-000000000001",
    slug: "trien-khai-san-giao-dich-dat-dai-dien-tu",
    title: "Triển khai Sàn giao dịch đất đai điện tử TP. Cần Thơ",
    summary: "Sàn giao dịch quyền sử dụng đất chính thức đi vào hoạt động, ghi nhận đầy đủ mốc xử lý hồ sơ trên sổ cái điện tử.",
    body: "Sàn giao dịch đất đai TP. Cần Thơ do Sở Nông nghiệp và Môi trường vận hành, phục vụ công dân, tổ chức tra cứu thông tin và thực hiện các giao dịch quyền sử dụng đất theo quy định pháp luật.\n\nMọi quyết định hành chính trong quá trình xử lý hồ sơ được ghi nhận trên sổ cái điện tử và có thể tra cứu công khai bằng mã xác minh.",
    category: "announcement",
    status: "published",
    published_by: PUBLISHER,
    published_at: "2026-12-01T08:00:00+07:00",
    version: 1,
  },
  {
    id: "1c7a5d2f-0000-4000-8000-000000000002",
    slug: "huong-dan-dang-nhap-bang-vneid",
    title: "Hướng dẫn đăng nhập bằng tài khoản định danh điện tử VNeID",
    summary: "Công dân đăng nhập Sàn bằng tài khoản VNeID, không cần tạo tài khoản riêng hay nộp giấy tờ nhân thân.",
    body: "## Bước 1: Mở trang đăng nhập\nTruy cập trang chủ Sàn giao dịch đất đai TP. Cần Thơ và chọn Đăng nhập bằng VNeID.\n\n## Bước 2: Xác nhận chia sẻ thông tin\nTrên ứng dụng VNeID, chọn đồng ý chia sẻ các thông tin định danh cơ bản để xác thực phiên đăng nhập.",
    category: "guide",
    status: "published",
    published_by: PUBLISHER,
    published_at: "2026-11-25T08:00:00+07:00",
    version: 1,
  },
  {
    id: "1c7a5d2f-0000-4000-8000-000000000003",
    slug: "quy-dinh-dieu-kien-giao-dich-qua-san",
    title: "Quy định về điều kiện giao dịch qua sàn",
    summary: "Tổng hợp bốn điều kiện tại Điều 55 Luật Kinh doanh bất động sản 2023 và điều kiện bổ sung về quyền sử dụng đất.",
    body: "Quy định nêu rõ các điều kiện về giấy chứng nhận, tranh chấp, ngăn chặn quyền và thời hạn sử dụng đất cần đáp ứng trước khi tin rao bán được công bố trên sàn.",
    category: "policy",
    status: "published",
    published_by: PUBLISHER,
    published_at: "2026-11-18T08:00:00+07:00",
    version: 1,
  },
  {
    id: "1c7a5d2f-0000-4000-8000-000000000004",
    slug: "thong-bao-bang-gia-dat",
    title: "Thông báo về bảng giá đất và hệ số điều chỉnh",
    summary: "Hướng dẫn tra cứu giá đất tham chiếu theo vị trí, đoạn đường và hệ số điều chỉnh K.",
    body: "Giá đất tham chiếu được xác định theo bảng giá đất của thành phố và hệ số điều chỉnh K tại thời điểm giao dịch.",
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
    summary: "Quy định về phạm vi áp dụng, tài khoản, trách nhiệm thông tin đăng tải và các hành vi bị nghiêm cấm khi sử dụng sàn.",
    body: "## 1. Phạm vi áp dụng\nĐiều khoản này điều chỉnh việc truy cập, tra cứu và thực hiện giao dịch quyền sử dụng đất trên Sàn.\n\n## 2. Tài khoản và xác thực\nCông dân đăng nhập bằng tài khoản định danh điện tử VNeID; cán bộ sử dụng tài khoản nội bộ có xác thực hai yếu tố.\n\n## 3. Trách nhiệm về thông tin đăng tải\nNgười đăng tin chịu trách nhiệm về tính chính xác của thông tin và giấy tờ kèm theo.\n\n## 4. Giới hạn trách nhiệm của đơn vị vận hành\nSàn không phải là một bên trong hợp đồng giao dịch và không giải quyết tranh chấp giữa các bên.\n\n## 5. Hành vi bị nghiêm cấm\nNghiêm cấm cung cấp thông tin sai lệch, làm giả giấy tờ hoặc cản trở hoạt động của hệ thống.\n\n## 6. Thay đổi điều khoản\nĐiều khoản được cập nhật theo quy định và công bố công khai trên Sàn.",
    category: "policy",
    status: "published",
    published_by: PUBLISHER,
    published_at: "2026-06-01T00:00:00+07:00",
    version_no: 2,
    version_history: [
      { version_no: 2, published_at: "2026-06-01T00:00:00+07:00", withdrawn_at: null },
      { version_no: 1, published_at: "2026-01-01T00:00:00+07:00", withdrawn_at: "2026-06-01T00:00:00+07:00" },
    ],
    version: 2,
  },
  {
    id: "1c7a5d2f-0000-4000-8000-000000000006",
    slug: "tin-da-thu-hoi",
    title: "Thông báo thu hồi tin về bảng giá đất",
    summary: "Tin đã được thu hồi do điều chỉnh nội dung và thay thế bằng thông báo mới.",
    body: "Thông báo này đã được thu hồi. Vui lòng xem thông báo về bảng giá đất và hệ số điều chỉnh mới nhất.",
    category: "announcement",
    status: "withdrawn",
    published_by: PUBLISHER,
    published_at: "2026-10-01T08:00:00+07:00",
    withdrawn_at: "2026-10-15T08:00:00+07:00",
    withdraw_reason: "Thay thế bằng thông báo cập nhật bảng giá đất mới.",
    withdrawn_by: { full_name: "Trần Quốc Dũng", unit_name: "Sở Nông nghiệp và Môi trường TP. Cần Thơ" },
    version: 2,
  },
];

/**
 * CẦN CHỐT: CC-134 — effective_from, issuing_unit_name, pdf_url chưa có cột nguồn; hợp đồng trả null tới khi chốt.
 * Tin chưa khai version_no thì lấy theo version; version_history chỉ có ở chi tiết (giả lập một phiên bản).
 */
export const MOCK_NEWS: readonly NewsItem[] = NEWS_SOURCE.map((n) => ({
  effective_from: null,
  issuing_unit_name: null,
  pdf_url: null,
  withdrawn_by: null,
  ...n,
  version_no: n.version_no ?? n.version ?? 1,
  version_history: n.version_history ?? [{ version_no: n.version_no ?? n.version ?? 1, published_at: n.published_at ?? "", withdrawn_at: n.withdrawn_at ?? null }],
}));

/**
 * Một phiên bản cũ đã phát hành của tin (GET /news/{slug}?version_no=). Chỉ phiên bản có trong
 * version_history; nội dung là giả lập.
 */
export function mockNewsVersion(item: NewsItem, versionNo: number): NewsItem | null {
  const entry = (item.version_history ?? []).find((v) => v.version_no === versionNo);
  if (!entry) return null;
  if (versionNo === item.version_no) return item;
  return {
    ...item,
    version_no: versionNo,
    published_at: entry.published_at ?? item.published_at,
    body: `## 1. Phạm vi áp dụng\nPhiên bản ${versionNo}: quy định phạm vi áp dụng đối với việc sử dụng Sàn giao dịch đất đai TP. Cần Thơ.\n\n## 2. Tài khoản và xác thực\nPhiên bản ${versionNo}: quy định về tài khoản công dân và tài khoản cán bộ trên Sàn.`,
  };
}

export const MOCK_CASES: readonly CitizenCaseSummary[] = [
  {
    id: "3e9c7f4b-0000-4000-8000-000000000001",
    case_code: "GL-HS-0001",
    case_type: "transfer",
    state: "verifying",
    step_no: 3,
    parcel_code: "148-GL-2026",
    address_display: "Khu dân cư Hưng Phú, phường Hưng Phú, TP. Cần Thơ",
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
    address_display: "Ấp Nhơn Lộc, xã Nhơn Ái, TP. Cần Thơ",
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
    address_display: "Số 120 đường 30/4, phường Ninh Kiều, TP. Cần Thơ",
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
    { admin_unit: NINH_KIEU, registry_branch: { branch_code: "KV-I", name: "Chi nhánh Văn phòng Đăng ký đất đai khu vực I" }, digitized_parcel_count: 120, ...NO_RATE },
    { admin_unit: TAN_AN, registry_branch: { branch_code: "KV-I", name: "Chi nhánh Văn phòng Đăng ký đất đai khu vực I" }, digitized_parcel_count: 90, ...NO_RATE },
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

type ListingStatusCounts = NonNullable<MapCluster["status_counts"]>;

/** Ghim một thửa: status lấy theo tin (QT-M5); status_counts có đúng một khoá. */
const SINGLE_CLUSTERS: readonly (MapCluster & { land_type_codes: readonly string[] })[] = MOCK_LISTINGS.filter((l) => l.centroid).map((l) => ({
  lon: l.centroid?.lon,
  lat: l.centroid?.lat,
  parcel_count: 1,
  price_min_vnd: l.price_vnd,
  price_max_vnd: l.price_vnd,
  radius_m: 50,
  status: l.status,
  status_counts: { [l.status]: 1 } as ListingStatusCounts,
  land_type_codes: l.land_type ? [l.land_type.code] : [],
}));

/** Một cụm nhiều thửa giả lập (status null, dùng status_counts), có thửa bị hạn chế quyền để kiểm chú giải. */
const MULTI_CLUSTER: MapCluster & { land_type_codes: readonly string[] } = {
  lon: 105.75,
  lat: 10.0,
  parcel_count: 12,
  price_min_vnd: 950_000_000,
  price_max_vnd: 4_200_000_000,
  radius_m: 480,
  status: null,
  status_counts: { published: 10, pending_verification: 1, restricted: 1 },
  land_type_codes: ["ODT", "TMD"],
};

const CLUSTERS_WITH_TYPES = [...SINGLE_CLUSTERS, MULTI_CLUSTER];

/** Phần tử trả về theo đúng lược đồ MapCluster (bỏ trường nội bộ dùng để lọc). */
export const MOCK_CLUSTERS: readonly MapCluster[] = CLUSTERS_WITH_TYPES.map((c) => ({
  lon: c.lon,
  lat: c.lat,
  parcel_count: c.parcel_count,
  price_min_vnd: c.price_min_vnd,
  price_max_vnd: c.price_max_vnd,
  radius_m: c.radius_m,
  status: c.status,
  status_counts: c.status_counts,
}));

export function clusterMatchesLandType(c: MapCluster, codes: readonly string[]): boolean {
  if (codes.length === 0) return true;
  const src = CLUSTERS_WITH_TYPES.find((x) => x.lon === c.lon && x.lat === c.lat);
  return (src?.land_type_codes ?? []).some((t) => codes.includes(t));
}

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

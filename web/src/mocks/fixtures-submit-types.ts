// DỮ LIỆU GIẢ LẬP cho C-17..C-20 (T3.5) — không phải số liệu thật. Kiểu lấy từ client sinh theo contracts/openapi.
import type { components as LandParcel } from "@/api/generated/land-parcel-service";
import type { components as Transaction } from "@/api/generated/transaction-service";
import { MOCK_PARCELS, mockAllowedCaseTypes } from "./fixtures-citizen";
import { NINH_KIEU } from "./fixtures-public";

type MyParcel = LandParcel["schemas"]["MyParcel"];
type CaseType = Transaction["schemas"]["CaseType"];
type AllowedCaseTypes = Transaction["schemas"]["AllowedCaseTypes"];
type Compatibility = Transaction["schemas"]["TransactionTypeCompatibility"];
type CaseProcedure = Transaction["schemas"]["CaseProcedure"];

const TYPES: readonly CaseType[] = ["transfer", "gift", "mortgage", "inheritance", "lease"];

/**
 * Ma trận tương thích chép nguyên dữ liệu khởi tạo ở db/shared/migrations/V001__init.sql (25 cặp, đối xứng).
 * approved_at, approved_by_label rỗng như dữ liệu khởi tạo: ma trận còn chờ Văn phòng Đăng ký đất đai duyệt.
 */
const SEED: readonly [CaseType, CaseType, boolean, boolean, string][] = [
  ["transfer", "transfer", false, false, "Hai hồ sơ chuyển nhượng cùng thửa thì không xác định được bên chuyển nhượng hợp pháp ở thời điểm đăng bộ"],
  ["transfer", "gift", false, false, "Tặng cho loại trừ mọi hình thức khác"],
  ["transfer", "inheritance", false, false, "Thừa kế loại trừ mọi hình thức khác"],
  ["transfer", "mortgage", false, false, "Phải giải chấp trước khi chuyển nhượng"],
  ["transfer", "lease", false, false, "Hai hồ sơ cùng làm biến động trên một thửa, thứ tự đăng bộ không xác định"],
  ["gift", "transfer", false, false, "Tặng cho loại trừ mọi hình thức khác"],
  ["gift", "gift", false, false, "Một thửa chỉ tặng cho một lần tại một thời điểm"],
  ["gift", "inheritance", false, false, "Thừa kế loại trừ mọi hình thức khác"],
  ["gift", "mortgage", false, false, "Phải giải chấp trước khi tặng cho"],
  ["gift", "lease", false, false, "Tặng cho loại trừ mọi hình thức khác"],
  ["inheritance", "transfer", false, false, "Thừa kế loại trừ mọi hình thức khác"],
  ["inheritance", "gift", false, false, "Thừa kế loại trừ mọi hình thức khác"],
  ["inheritance", "inheritance", false, false, "Di sản của một người để lại chỉ phân chia một lần"],
  ["inheritance", "mortgage", false, false, "Thừa kế loại trừ mọi hình thức khác"],
  ["inheritance", "lease", false, false, "Thừa kế loại trừ mọi hình thức khác"],
  ["mortgage", "transfer", false, false, "Phải giải chấp trước khi chuyển nhượng"],
  ["mortgage", "gift", false, false, "Phải giải chấp trước khi tặng cho"],
  ["mortgage", "inheritance", false, false, "Thừa kế loại trừ mọi hình thức khác"],
  ["mortgage", "mortgage", false, false, "Giai đoạn 1 chưa mô hình hoá thứ tự ưu tiên giữa nhiều bên nhận thế chấp"],
  ["mortgage", "lease", true, true, "Thế chấp một phần và cho thuê một phần, hai phần diện tích không chồng lấn"],
  ["lease", "transfer", false, false, "Hai hồ sơ cùng làm biến động trên một thửa, thứ tự đăng bộ không xác định"],
  ["lease", "gift", false, false, "Tặng cho loại trừ mọi hình thức khác"],
  ["lease", "inheritance", false, false, "Thừa kế loại trừ mọi hình thức khác"],
  ["lease", "mortgage", true, true, "Thế chấp một phần và cho thuê một phần, hai phần diện tích không chồng lấn"],
  ["lease", "lease", true, true, "Nhiều hợp đồng thuê trên các phần diện tích khác nhau, các phần không chồng lấn"],
];

export const MOCK_COMPATIBILITY: readonly Compatibility[] = SEED.map(([a, b, ok, disjoint, reason]) => ({
  type_a: a,
  type_b: b,
  is_compatible: ok,
  requires_disjoint_area: disjoint,
  reason,
  legal_basis: null,
  approved_by_label: null,
  approved_at: null,
  version: 1,
}));

export function reasonFor(openType: CaseType, wanted: CaseType): string {
  return MOCK_COMPATIBILITY.find((c) => c.type_a === openType && c.type_b === wanted)?.reason ?? "";
}

/** Thời hạn từng bước giả lập (system_setting sla_step*_days); bước không có khoá thời hạn trả null. */
const SLA: Readonly<Record<number, number | null>> = { 1: null, 2: 1, 3: 3, 4: 1, 5: null, 6: null, 7: 10, 8: null };
const LABEL: Readonly<Record<number, string>> = {
  1: "Khai hồ sơ",
  2: "Tiếp nhận hồ sơ",
  3: "Xác thực pháp lý",
  4: "Công bố trên sàn",
  5: "Đặt cọc",
  6: "Công chứng hợp đồng",
  7: "Đăng bộ, sang tên",
  8: "Hoàn tất",
};
const HANDLED_BY: Readonly<Record<number, string | null>> = {
  1: "Công dân, người đại diện tổ chức hoặc người được uỷ quyền",
  2: "Cán bộ tiếp nhận của Uỷ ban nhân dân cấp xã",
  3: "Cán bộ xác thực của chi nhánh Văn phòng Đăng ký đất đai",
  4: "Hệ thống công bố sau khi hồ sơ được duyệt",
  5: "Bên nhận chuyển nhượng nộp cọc; Kho bạc Nhà nước giữ tiền",
  6: "Tổ chức công chứng; các bên giao dịch",
  7: "Cán bộ chi nhánh Văn phòng Đăng ký đất đai; cơ quan thuế xác định nghĩa vụ tài chính",
  8: null,
};

/** Bước theo hình thức như transaction-service (Transaction.Domain/CaseProcedure.cs): chỉ chuyển nhượng có bước 4, 5. */
export function mockProcedure(t: CaseType): CaseProcedure {
  const listing = t === "transfer";
  return {
    case_type: t,
    steps: [1, 2, 3, 4, 5, 6, 7, 8].map((n) => {
      const applies = (n !== 4 && n !== 5) || listing;
      return { step_no: n, step_label: LABEL[n] ?? "", applies, sla_working_days: applies ? (SLA[n] ?? null) : null, handled_by: applies ? (HANDLED_BY[n] ?? null) : null };
    }),
  };
}

/** Thửa di sản giả lập: đứng tên người đã mất, không thuộc /me/parcels của người khai. */
export const INHERITANCE_PARCEL: MyParcel = {
  id: "5a0d1c2e-0000-4000-8000-000000000119",
  parcel_code: "119-GL-2018",
  map_sheet_no: "11",
  parcel_no: "119",
  address_text: "Số 7 đường Nguyễn Trãi, phường Ninh Kiều",
  admin_unit: NINH_KIEU,
  land_type: { code: "ODT", name: "Đất ở tại đô thị" },
  area_m2: 186,
  term_type: "indefinite",
  term_end_date: null,
  certificate: { certificate_no: "GL 009142", status: "issued", issued_date: "2008-04-11" },
  trade_status: "tradable",
  trade_status_reason: null,
  restrictions: [],
  planning_status: null,
  reference_price: { price_per_m2: 9_000_000, k_coefficient: 1.1, total_vnd: 1_841_400_000, price_period_name: "Bảng giá đất TP. Cần Thơ 2026" },
  open_case: null,
  sync_status: "matched",
  synced_at: "2026-12-08T14:00:00+07:00",
  version: 1,
};

const NOT_HEIR = "Bạn không phải người sử dụng đất của thửa này (lý do giả lập).";
const OWNER_NOT_HEIR =
  "Không áp dụng: bạn đang là người sử dụng đất của thửa này. Hình thức thừa kế do người nhận di sản khai (lý do giả lập).";

/** Thửa đang thế chấp một phần và cho thuê một phần (giả lập cho C-20, khối phần đất UI-25). */
const PARTIAL_OPEN = [
  { case_code: "GL-HS-0101", case_type: "mortgage" as const, state: "completed" as const, is_partial: true, partial_area_m2: 3000, partial_description: "Phần phía Đông (giả lập)", lease_to: null },
  { case_code: "GL-HS-0102", case_type: "lease" as const, state: "completed" as const, is_partial: true, partial_area_m2: 1200, partial_description: "Phần phía Nam (giả lập)", lease_to: "2028-12-31" },
];

/**
 * allowed-case-types cho C-17..C-20. Khác bản T2.8 ở ba chỗ theo docs/07: thừa kế không áp dụng với thửa đang đứng
 * tên người khai; thửa 205-GL-2019 mở được cho thuê một phần trên phần còn trống; thửa di sản 119-GL-2018.
 */
export function typedAllowed(code: string): AllowedCaseTypes | null {
  if (code === INHERITANCE_PARCEL.parcel_code) {
    return {
      parcel_code: code,
      area_m2: INHERITANCE_PARCEL.area_m2,
      trade_status: "tradable",
      committed_partial_area_m2: 0,
      remaining_partial_area_m2: INHERITANCE_PARCEL.area_m2,
      open_cases: [],
      allowed: TYPES.map((t) => (t === "inheritance" ? { case_type: t, allowed: true, reason: null } : { case_type: t, allowed: false, reason: NOT_HEIR })),
    };
  }
  const parcel = MOCK_PARCELS.find((p) => p.parcel_code === code);
  if (!parcel) return null;
  if (code === "205-GL-2019") {
    const committed = PARTIAL_OPEN.reduce((a, c) => a + c.partial_area_m2, 0);
    const remaining = parcel.area_m2 - committed;
    return {
      parcel_code: code,
      area_m2: parcel.area_m2,
      trade_status: parcel.trade_status,
      committed_partial_area_m2: committed,
      remaining_partial_area_m2: remaining,
      open_cases: PARTIAL_OPEN,
      allowed: TYPES.map((t) => {
        if (t === "lease") return { case_type: t, allowed: true, requires_partial: true, max_partial_area_m2: remaining, reason: null };
        if (t === "inheritance") return { case_type: t, allowed: false, reason: OWNER_NOT_HEIR };
        return { case_type: t, allowed: false, reason: reasonFor("mortgage", t), blocking_case_code: "GL-HS-0101" };
      }),
    };
  }
  const base = mockAllowedCaseTypes(parcel);
  return {
    ...base,
    allowed: (base.allowed ?? []).map((a) => (a.case_type === "inheritance" && a.allowed ? { case_type: a.case_type, allowed: false, reason: OWNER_NOT_HEIR } : a)),
  };
}

export function parcelForCode(code: string): MyParcel | undefined {
  return code === INHERITANCE_PARCEL.parcel_code ? INHERITANCE_PARCEL : MOCK_PARCELS.find((p) => p.parcel_code === code);
}

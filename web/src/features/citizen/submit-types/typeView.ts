// Logic thuần của C-17 (chọn hình thức) và C-18, C-19, C-20 (nộp hồ sơ thế chấp, thừa kế, cho thuê). Có kiểm thử đơn vị.
// Số học phần nhận dùng số nguyên (đơn vị nhỏ nhất theo multipleOf của OpenAPI), không cộng số thực.
import type { components } from "@/api/generated/transaction-service";

type CaseType = components["schemas"]["CaseType"];
type CaseParty = components["schemas"]["CaseParty"];
type CasePartyRole = components["schemas"]["CasePartyRole"];
type Compatibility = components["schemas"]["TransactionTypeCompatibility"];
type CaseProcedure = components["schemas"]["CaseProcedure"];
type RentCycle = components["schemas"]["LeaseRentCycle"];
type LoanPurpose = NonNullable<components["schemas"]["CaseMortgageDetail"]["loan_purpose"]>;

/** Ba hình thức có màn nộp riêng (C-18, C-19, C-20). Chuyển nhượng và tặng cho dùng chung C-09. */
export const TYPED_CASE_TYPES = ["mortgage", "inheritance", "lease"] as const;
export type TypedCaseType = (typeof TYPED_CASE_TYPES)[number];

export function isTypedCaseType(t: CaseType | null | undefined): t is TypedCaseType {
  return t === "mortgage" || t === "inheritance" || t === "lease";
}

/** Thứ tự năm thẻ trên artboard TransactionTypeSelect.dc.html. */
export const TYPE_ORDER: readonly CaseType[] = ["transfer", "mortgage", "gift", "inheritance", "lease"];

/** Route theo docs/07 mục 1: chuyển nhượng và tặng cho sang C-09, ba hình thức còn lại có route riêng. */
export const SUBMIT_ROUTE: Readonly<Record<CaseType, string>> = {
  transfer: "/ho-so/tao",
  gift: "/ho-so/tao",
  mortgage: "/ho-so/tao/the-chap",
  inheritance: "/ho-so/tao/thua-ke",
  lease: "/ho-so/tao/cho-thue",
};

/** Đường vào màn nộp từ C-17 với thửa đã chọn. C-09 nhận thêm hình thức để chọn sẵn. */
export function submitHref(t: CaseType, parcelCode: string): string {
  const thua = `thua=${encodeURIComponent(parcelCode)}`;
  return t === "transfer" || t === "gift" ? `${SUBMIT_ROUTE[t]}?${thua}&hinh_thuc=${t}` : `${SUBMIT_ROUTE[t]}?${thua}`;
}

/** Tiếp tục khai một hồ sơ nháp: đúng màn theo hình thức. */
export function draftHref(t: CaseType | undefined, caseId: string): string {
  return `${SUBMIT_ROUTE[t ?? "transfer"]}?ho_so=${encodeURIComponent(caseId)}`;
}

/** Mô tả từng hình thức, chép từ artboard TransactionTypeSelect.dc.html. */
export const TYPE_DESCRIPTION: Readonly<Record<CaseType, string>> = {
  transfer: "Bán quyền sử dụng đất cho người khác và sang tên trên Giấy chứng nhận.",
  mortgage: "Dùng quyền sử dụng đất làm tài sản bảo đảm để vay vốn tại tổ chức tín dụng. Quyền sử dụng đất vẫn thuộc về bạn.",
  gift: "Chuyển quyền sử dụng đất cho người khác mà không nhận tiền.",
  inheritance:
    "Đăng ký quyền sử dụng đất cho người nhận di sản sau khi người sử dụng đất qua đời. Có thể có nhiều người nhận trên cùng một thửa.",
  lease: "Cho tổ chức hoặc cá nhân khác thuê quyền sử dụng đất trong một thời hạn, có thể cho thuê toàn bộ hoặc từng phần thửa.",
};

/** Ghi chú cố định theo hình thức (artboard), không phụ thuộc thửa đang chọn. */
export const TYPE_NOTE: Readonly<Partial<Record<CaseType, string>>> = {
  mortgage: "Hình thức này không có bước đặt cọc và không có bước công bố tin rao bán vì không chuyển quyền sử dụng đất cho ai.",
  gift: "Khi hồ sơ tặng cho đã mở thì không mở thêm hình thức nào khác trên cùng thửa cho tới khi hồ sơ kết thúc.",
  inheritance:
    "Hình thức này do người nhận di sản khai. Hồ sơ thừa kế không mở cùng lúc với bất kỳ hình thức nào khác trên cùng thửa.",
  lease: "Trên một thửa có thể mở nhiều hợp đồng thuê, miễn là các phần đất không chồng lấn nhau về diện tích và thời gian.",
};

export const TYPE_ACTION: Readonly<Record<CaseType, string>> = {
  transfer: "Khai hồ sơ chuyển nhượng",
  mortgage: "Khai hồ sơ thế chấp",
  gift: "Khai hồ sơ tặng cho",
  inheritance: "Khai hồ sơ thừa kế",
  lease: "Khai hồ sơ cho thuê",
};

// ---------- Thủ tục theo hình thức (GET /case-procedures) ----------

export interface ShownStep {
  /** Số thứ tự hiển thị sau khi bỏ bước không áp dụng (bốn hình thức không phải chuyển nhượng còn 6 bước). */
  n: number;
  stepNo: number;
  label: string;
  slaWorkingDays: number | null;
  handledBy: string | null;
}

export function appliedSteps(p: CaseProcedure | undefined): ShownStep[] {
  return (p?.steps ?? [])
    .filter((s) => s.applies)
    .sort((a, b) => a.step_no - b.step_no)
    .map((s, i) => ({ n: i + 1, stepNo: s.step_no, label: s.step_label, slaWorkingDays: s.sla_working_days ?? null, handledBy: s.handled_by ?? null }));
}

/** Cơ quan giải quyết: bên thực hiện bước tiếp nhận, xác thực và đăng ký (bước 2, 3, 7). */
export function handlingAgencies(p: CaseProcedure | undefined): string[] {
  const out: string[] = [];
  for (const s of appliedSteps(p)) {
    if ((s.stepNo === 2 || s.stepNo === 3 || s.stepNo === 7) && s.handledBy && !out.includes(s.handledBy)) out.push(s.handledBy);
  }
  return out;
}

export function slaText(days: number | null): string {
  return days === null ? "Không có thời hạn quy định" : `${days} ngày làm việc`;
}

// ---------- Ma trận tương thích (UI-24) ----------

export type CompatCell = "allowed" | "blocked" | "pending";

/**
 * Hai cặp do tài liệu suy ra, đang chờ Văn phòng Đăng ký đất đai duyệt (docs/01 mục 3.4 "Ba trạng thái hiển thị của một ô",
 * T3.C4, đề xuất; CẦN CHỐT: CC-24 — bảng chưa có cột phân biệt nên danh sách này cố định ở giao diện).
 */
const PENDING_PAIRS: readonly (readonly [CaseType, CaseType])[] = [
  ["transfer", "lease"],
  ["lease", "transfer"],
  ["mortgage", "mortgage"],
];

function isPendingPair(a: CaseType | undefined, b: CaseType | undefined): boolean {
  return PENDING_PAIRS.some(([x, y]) => x === a && y === b);
}

/**
 * Ba trạng thái ô (docs/01 mục 3.4, docs/07 UI-24): "Được" khi is_compatible = true (kể cả approved_at rỗng); "Chờ duyệt"
 * chỉ ở hai cặp tài liệu suy ra khi approved_at rỗng (đang tạm chặn); còn lại "Không". Ô chờ duyệt không giống ô được.
 */
export function compatCell(c: Compatibility | undefined): CompatCell {
  if (!c) return "blocked";
  if (c.is_compatible) return "allowed";
  return !c.approved_at && isPendingPair(c.type_a, c.type_b) ? "pending" : "blocked";
}

export const COMPAT_LABEL: Readonly<Record<CompatCell, string>> = {
  allowed: "Được",
  blocked: "Không",
  pending: "Chờ duyệt",
};

export function findCompat(rows: readonly Compatibility[], openType: CaseType, wanted: CaseType): Compatibility | undefined {
  return rows.find((r) => r.type_a === openType && r.type_b === wanted);
}

// ---------- Phí tạm tính khi máy chủ chưa có số (CẦN CHỐT: T3.2-FEE-OTHER-TYPES) ----------

export const NO_ESTIMATE = "Chưa có số tạm tính";

export interface FeeLine {
  name: string;
  value: string;
}

export interface FeePlaceholder {
  lines: readonly FeeLine[];
  note: string;
}

/**
 * Bốn hình thức không phải chuyển nhượng chưa có biểu tạm tính (fee-estimate trả danh sách rỗng). Hiển thị từng khoản
 * bằng chữ, không bao giờ hiện số 0. "Không phát sinh" theo docs/07 C-18, C-20; "Cơ quan thuế xác định" theo C-19.
 */
export const FEE_PLACEHOLDER: Readonly<Record<Exclude<CaseType, "transfer">, FeePlaceholder>> = {
  mortgage: {
    lines: [
      { name: "Phí thẩm định hồ sơ", value: NO_ESTIMATE },
      { name: "Phí đăng ký biện pháp bảo đảm", value: "Cán bộ xác định khi tiếp nhận" },
      { name: "Thuế thu nhập cá nhân", value: "Không phát sinh" },
      { name: "Lệ phí trước bạ", value: "Không phát sinh" },
    ],
    note: "Thế chấp không làm chuyển quyền sử dụng đất nên không phát sinh thuế thu nhập cá nhân và lệ phí trước bạ. Mức phí đăng ký biện pháp bảo đảm do cán bộ xác định tại bước tiếp nhận theo mức thu đang áp dụng trên địa bàn thành phố.",
  },
  lease: {
    lines: [
      { name: "Phí thẩm định hồ sơ", value: NO_ESTIMATE },
      { name: "Phí đăng ký cho thuê", value: "Cán bộ xác định khi tiếp nhận" },
      { name: "Lệ phí trước bạ", value: "Không phát sinh" },
    ],
    note: "Cho thuê không làm chuyển quyền sử dụng đất nên không phát sinh lệ phí trước bạ. Thu nhập từ cho thuê thuộc diện bạn tự khai với cơ quan thuế — sàn không tính và không nộp thay.",
  },
  inheritance: {
    lines: [
      { name: "Phí thẩm định hồ sơ", value: NO_ESTIMATE },
      { name: "Phí đăng ký biến động", value: NO_ESTIMATE },
      { name: "Thuế thu nhập cá nhân", value: "Cơ quan thuế xác định" },
      { name: "Lệ phí trước bạ", value: "Cơ quan thuế xác định" },
    ],
    note: "Sàn không tự kết luận diện miễn thuế; cơ quan thuế xác định thuế thu nhập cá nhân và lệ phí trước bạ theo quan hệ của từng người nhận.",
  },
  gift: {
    lines: [
      { name: "Phí thẩm định hồ sơ", value: NO_ESTIMATE },
      { name: "Phí đăng ký biến động", value: NO_ESTIMATE },
      { name: "Thuế thu nhập cá nhân", value: "Cơ quan thuế xác định" },
      { name: "Lệ phí trước bạ", value: "Cơ quan thuế xác định" },
    ],
    note: "Sàn không tự kết luận diện miễn thuế; cơ quan thuế xác định nghĩa vụ tài chính theo quan hệ giữa bên tặng cho và bên được tặng cho.",
  },
};

// ---------- Số thập phân chính xác ----------

/** share_pct multipleOf 0.0001 → đơn vị nguyên 1/10.000 phần trăm. */
export const PCT_DECIMALS = 4;
export const PCT_SCALE = 10_000;
export const PCT_TOTAL = 100 * PCT_SCALE;
/** Diện tích multipleOf 0.01 → đơn vị nguyên 0,01 m². */
export const AREA_DECIMALS = 2;
export const AREA_SCALE = 100;

/** Đọc "40", "33,3333", "180.5" thành số nguyên theo số chữ số thập phân cho phép; sai dạng hoặc thừa chữ số thì null. */
export function parseScaled(raw: string, decimals: number): number | null {
  const s = raw.trim().replace(/\s/g, "").replace(",", ".");
  const m = /^(\d+)(?:\.(\d*))?$/.exec(s);
  if (!m) return null;
  const whole = m[1] ?? "0";
  const frac = m[2] ?? "";
  if (frac.length > decimals) return null;
  const n = Number(whole + frac.padEnd(decimals, "0"));
  return Number.isSafeInteger(n) ? n : null;
}

/** Số gửi lên API từ số nguyên đã nhân hệ số (dựng bằng chuỗi để không sinh sai số nhị phân). */
export function toApiNumber(units: number, decimals: number): number {
  const sign = units < 0 ? "-" : "";
  const s = String(Math.abs(units)).padStart(decimals + 1, "0");
  return Number(`${sign}${s.slice(0, s.length - decimals)}.${s.slice(s.length - decimals)}`);
}

/** Số API (đã là bội của 10^-decimals) về số nguyên. */
export function fromApiNumber(n: number | null | undefined, decimals: number): number | null {
  if (n === null || n === undefined || !Number.isFinite(n)) return null;
  return Math.round(n * 10 ** decimals);
}

/** Hiển thị kiểu Việt Nam: ít nhất `minFrac` chữ số thập phân, bỏ số 0 thừa ở cuối. */
export function formatScaled(units: number, decimals: number, minFrac = 1): string {
  const neg = units < 0;
  const s = String(Math.abs(units)).padStart(decimals + 1, "0");
  const whole = Number(s.slice(0, s.length - decimals)).toLocaleString("vi-VN");
  let frac = s.slice(s.length - decimals).replace(/0+$/, "");
  if (frac.length < minFrac) frac = frac.padEnd(minFrac, "0");
  return `${neg ? "-" : ""}${whole}${frac ? `,${frac}` : ""}`;
}

export const formatPctUnits = (u: number) => `${formatScaled(u, PCT_DECIMALS)}%`;
export const formatAreaUnits = (u: number) => `${formatScaled(u, AREA_DECIMALS)} m²`;

export type ShareMode = "percentage" | "area";

export interface ShareTotal {
  count: number;
  /** Tổng theo đơn vị của chế độ chia (1/10.000 % hoặc 0,01 m²). */
  total: number;
  target: number;
  /** Âm là thiếu, dương là thừa. */
  diff: number;
  ok: boolean;
  /** Tổng quy ra phần trăm và diện tích để hiện song song (UI-20). */
  pctUnits: number;
  areaUnits: number;
  diffPctUnits: number;
  diffAreaUnits: number;
}

/** Diện tích tương ứng với một tỷ lệ (làm tròn tới 0,01 m², chỉ để hiển thị). */
export function areaOfPct(pctUnits: number, parcelAreaUnits: number): number {
  return Math.round((parcelAreaUnits * pctUnits) / PCT_TOTAL);
}

export function pctOfArea(areaUnits: number, parcelAreaUnits: number): number {
  return parcelAreaUnits > 0 ? Math.round((areaUnits * PCT_TOTAL) / parcelAreaUnits) : 0;
}

/** Kiểm tổng phần nhận phải đúng 100% (theo tỷ lệ) hoặc đúng diện tích thửa (theo diện tích). */
export function shareTotal(mode: ShareMode, shares: readonly number[], parcelAreaUnits: number): ShareTotal {
  const total = shares.reduce((a, b) => a + b, 0);
  const target = mode === "percentage" ? PCT_TOTAL : parcelAreaUnits;
  const diff = total - target;
  const pctUnits = mode === "percentage" ? total : pctOfArea(total, parcelAreaUnits);
  const areaUnits = mode === "percentage" ? areaOfPct(total, parcelAreaUnits) : total;
  const diffPctUnits = mode === "percentage" ? diff : pctOfArea(diff, parcelAreaUnits);
  const diffAreaUnits = mode === "percentage" ? areaOfPct(diff, parcelAreaUnits) : diff;
  return { count: shares.length, total, target, diff, ok: shares.length > 0 && diff === 0, pctUnits, areaUnits, diffPctUnits, diffAreaUnits };
}

export function shareMessage(t: ShareTotal): string {
  if (t.count === 0) return "Chưa có người nhận nào. Tổng phần được nhận phải bằng đúng 100% diện tích thửa đất mới gửi được hồ sơ.";
  if (t.ok) return "Tổng phần được nhận đang bằng 100% diện tích thửa đất, hồ sơ đủ điều kiện gửi.";
  const pct = formatPctUnits(Math.abs(t.diffPctUnits));
  const area = formatAreaUnits(Math.abs(t.diffAreaUnits));
  return t.diff < 0 ? `Còn thiếu ${pct} (${area}) so với diện tích thửa đất.` : `Đang thừa ${pct} (${area}) so với diện tích thửa đất.`;
}

// ---------- Bên tham gia ----------

export function partiesOf(parties: readonly CaseParty[] | undefined, role: CasePartyRole): CaseParty[] {
  return (parties ?? []).filter((p) => p.role === role);
}

/** Dòng gắn với công dân đang đăng nhập (CaseParty.is_me, QT-ID6b, task T3.C2). Chỉ để hiển thị, không dùng kiểm quyền. */
export function isMyRow(p: CaseParty): boolean {
  return p.is_me === true;
}

export const NATIONAL_ID_PATTERN = /^[0-9]{12}$/;
/** Mã số doanh nghiệp: 10 chữ số, hoặc 10 chữ số kèm mã chi nhánh 3 chữ số. */
export const TAX_CODE_PATTERN = /^[0-9]{10}(-?[0-9]{3})?$/;

// ---------- Ngày và thời hạn ----------

/** So hai ngày dạng YYYY-MM-DD (so chuỗi là đúng thứ tự). */
export function isAfter(a: string, b: string): boolean {
  return a > b;
}

export function leaseTermProblem(from: string, to: string, termType: string | undefined, termEnd: string | null | undefined): string | null {
  if (!from || !to) return "Nhập đủ ngày bắt đầu và ngày kết thúc thuê.";
  if (!isAfter(to, from)) return "Ngày kết thúc thuê phải sau ngày bắt đầu.";
  if (termType === "fixed_term" && termEnd && isAfter(to, termEnd)) {
    return `Thời hạn cho thuê vượt thời hạn sử dụng đất còn lại của thửa (đến ${termEnd.split("-").reverse().join("/")}).`;
  }
  return null;
}

export function mortgageTermProblem(from: string, to: string, byObligation: boolean, note: string): string | null {
  if (!from) return "Nhập ngày bắt đầu thời hạn thế chấp.";
  if (byObligation) return note.trim() ? null : "Ghi rõ thời hạn theo nghĩa vụ được bảo đảm trong hợp đồng.";
  if (!to) return "Nhập ngày kết thúc thời hạn thế chấp, hoặc chọn thời hạn theo nghĩa vụ được bảo đảm.";
  return isAfter(to, from) ? null : "Ngày kết thúc phải sau ngày bắt đầu.";
}

/** Số tháng giữa hai ngày (để hiển thị kèm), làm tròn xuống; ngày không hợp lệ thì null. */
export function monthsBetween(from: string, to: string): number | null {
  const a = /^(\d{4})-(\d{2})-(\d{2})$/.exec(from);
  const b = /^(\d{4})-(\d{2})-(\d{2})$/.exec(to);
  if (!a || !b) return null;
  let m = (Number(b[1]) - Number(a[1])) * 12 + (Number(b[2]) - Number(a[2]));
  if (Number(b[3]) < Number(a[3])) m -= 1;
  return m >= 0 ? m : null;
}

/** Phần diện tích một phần thửa: dương và không vượt phần còn trống. */
export function partialAreaProblem(units: number | null, maxUnits: number | null): string | null {
  if (units === null || units <= 0) return "Nhập diện tích phần đất, đơn vị mét vuông, tối đa hai chữ số thập phân.";
  if (maxUnits !== null && units > maxUnits) {
    return `Diện tích vượt phần còn trống của thửa (${formatAreaUnits(maxUnits)}).`;
  }
  return null;
}

// ---------- Phạm vi một phần thửa (is_partial, partial_area_m2, partial_description) ----------

export interface ScopeValue {
  isPartial: boolean;
  area: string;
  description: string;
}

export interface ScopeResult {
  errors: { area?: string; description?: string };
  fields: { is_partial: boolean; partial_area_m2: number | null; partial_description: string | null };
}

export function scopeFromDetail(d: { is_partial?: boolean; partial_area_m2?: number | null; partial_description?: string | null }): ScopeValue {
  const units = fromApiNumber(d.partial_area_m2, AREA_DECIMALS);
  return {
    isPartial: Boolean(d.is_partial),
    area: units ? formatScaled(units, AREA_DECIMALS, 0).replace(/\./g, "") : "",
    description: d.partial_description ?? "",
  };
}

/** Kiểm phạm vi ở giao diện (máy chủ và CSDL kiểm lại) và dựng ba trường gửi lên. */
export function validateScope(v: ScopeValue, maxUnits: number | null): ScopeResult {
  if (!v.isPartial) return { errors: {}, fields: { is_partial: false, partial_area_m2: null, partial_description: null } };
  const units = parseScaled(v.area, AREA_DECIMALS);
  const areaErr = partialAreaProblem(units, maxUnits);
  const errors: ScopeResult["errors"] = {};
  if (areaErr) errors.area = areaErr;
  if (!v.description.trim()) errors.description = "Mô tả vị trí, ranh giới phần đất.";
  return {
    errors,
    fields: { is_partial: true, partial_area_m2: units !== null ? toApiNumber(units, AREA_DECIMALS) : null, partial_description: v.description.trim() || null },
  };
}

export function sameScope(a: ScopeValue, b: ScopeValue): boolean {
  if (a.isPartial !== b.isPartial) return false;
  if (!a.isPartial) return true;
  return parseScaled(a.area, AREA_DECIMALS) === parseScaled(b.area, AREA_DECIMALS) && a.description.trim() === b.description.trim();
}

// ---------- Nhãn enum của bảng chi tiết ----------

/**
 * Kỳ trả tiền thuê theo LeaseRentCycle của OpenAPI (docs/04 QT-LD1, semiannual thêm ở T3.C3), thứ tự theo artboard
 * SubmitLease. "Một tháng một lần" không có trên artboard nhưng là giá trị hợp lệ của enum, đặt trước "Trả một lần".
 */
export const RENT_CYCLE_LABEL: Readonly<Record<RentCycle, string>> = {
  yearly: "Một năm một lần",
  semiannual: "Sáu tháng một lần",
  quarterly: "Ba tháng một lần",
  monthly: "Một tháng một lần",
  lump_sum: "Trả một lần cho cả thời hạn",
};

/** Mục đích vay (case_mortgage_detail.loan_purpose, QT-MD7), nhãn theo artboard SubmitMortgage. */
export const LOAN_PURPOSE_LABEL: Readonly<Record<LoanPurpose, string>> = {
  business: "Sản xuất, kinh doanh",
  housing: "Xây dựng, sửa chữa nhà ở",
  consumption: "Tiêu dùng",
  other: "Mục đích khác",
};

/** Tên hiển thị của trường chỉ đọc mà máy chủ bỏ qua (meta.ignored_fields, QT-MD5). Trường lạ hiện nguyên tên. */
const IGNORED_FIELD_LABEL: Readonly<Record<string, string>> = {
  registration_no: "số đăng ký thế chấp",
  registered_at: "ngày đăng ký thế chấp",
  release_document_no: "số văn bản xoá đăng ký thế chấp",
  released_at: "ngày xoá đăng ký thế chấp",
  land_term_end_date: "thời hạn sử dụng đất của thửa",
  heir_share_total: "tổng phần được nhận",
  id: "mã bản ghi",
  case_id: "mã hồ sơ",
  version: "phiên bản",
};

export function ignoredFieldsText(fields: readonly string[]): string {
  const names = fields.map((f) => IGNORED_FIELD_LABEL[f] ?? f).join(", ");
  return `Đã lưu. Hệ thống không ghi các thông tin do cán bộ hoặc hệ thống điền: ${names}.`;
}

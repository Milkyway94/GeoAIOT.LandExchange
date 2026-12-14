// Logic thuần của nút bước 7 trên A-03 (docs/01 bước 7 và bảng chuyển trạng thái; docs/04 QT-F14, QT-F15).
import { ApiError, errorMessage } from "@/api/errors";
import type { components as LandParcel } from "@/api/generated/land-parcel-service";
import type { components } from "@/api/generated/transaction-service";

type CaseType = components["schemas"]["CaseType"];
type CaseState = components["schemas"]["CaseState"];
type FeeItem = components["schemas"]["FeeItem"];
type Certificate = LandParcel["schemas"]["Certificate"];

/** Chuyển nhượng, tặng cho, thừa kế cấp Giấy chứng nhận mới; thế chấp, cho thuê thì không (docs/01 mục 2). */
const NEW_CERT_TYPES: readonly CaseType[] = ["transfer", "gift", "inheritance"];

export function issuesNewCertificate(t: CaseType | undefined): boolean {
  return t !== undefined && NEW_CERT_TYPES.includes(t);
}

export type RegistrationAction = "start" | "complete";

/** Nút nào hiện theo trạng thái: contract_signing → bắt đầu; registering → hoàn tất. Trạng thái khác: không nút. */
export function registrationActionOf(state: CaseState | undefined): RegistrationAction | null {
  if (state === "contract_signing") return "start";
  if (state === "registering") return "complete";
  return null;
}

const SETTLED: readonly string[] = ["paid", "waived", "cancelled"];

/**
 * Lý do chưa bấm được (hiện kèm nút vô hiệu): địa chỉ cũ chưa xác nhận đơn vị hiện hành chặn bước 7 (BR-019); hoàn tất
 * cần mọi khoản thu đã nộp, được miễn hoặc huỷ (QT-F15). Máy chủ vẫn kiểm lại.
 */
export function registrationBlocker(
  action: RegistrationAction,
  opts: { addressNeedsUnit: boolean; fees: readonly FeeItem[] },
): string | null {
  if (opts.addressNeedsUnit) return "Cần xác nhận đơn vị hành chính hiện hành cho địa chỉ cũ trên Giấy chứng nhận trước khi đăng ký biến động.";
  if (action === "complete") {
    const open = opts.fees.filter((f) => !SETTLED.includes(f.status ?? ""));
    if (open.length > 0) return `Còn ${open.length} khoản thu chưa nộp; hoàn tất khi mọi khoản đã nộp, được miễn hoặc huỷ.`;
  }
  return null;
}

/** Thế chấp: số đăng ký thế chấp do cơ quan đăng ký cấp, bắt buộc khi hoàn tất (QT-F15, QT-MD5; T3.C2). */
export function needsRegistrationNo(t: CaseType | undefined): boolean {
  return t === "mortgage";
}

export const REGISTRATION_NO_MAX = 100;

export interface CompleteRegistrationInput {
  certId: string;
  registrationNo: string;
  note: string;
}

export function completeRegistrationError(t: CaseType | undefined, input: Pick<CompleteRegistrationInput, "certId" | "registrationNo">): string | null {
  if (issuesNewCertificate(t) && !input.certId) return "Chọn Giấy chứng nhận mới trong danh sách Giấy chứng nhận của thửa.";
  if (needsRegistrationNo(t)) {
    const v = input.registrationNo.trim();
    if (!v) return "Nhập số đăng ký thế chấp do cơ quan đăng ký đất đai cấp.";
    if (v.length > REGISTRATION_NO_MAX) return `Số đăng ký thế chấp tối đa ${REGISTRATION_NO_MAX} ký tự.`;
  }
  return null;
}

/**
 * Thân gửi đi (chưa có signature): new_certificate_id chỉ với chuyển nhượng, tặng cho, thừa kế; registration_no chỉ với thế
 * chấp (hình thức khác gửi thì 400); ghi chú rỗng thì bỏ.
 */
export function completeRegistrationBody(
  t: CaseType | undefined,
  input: CompleteRegistrationInput,
): { new_certificate_id?: string; registration_no?: string; note?: string } {
  return {
    ...(issuesNewCertificate(t) ? { new_certificate_id: input.certId } : {}),
    ...(needsRegistrationNo(t) ? { registration_no: input.registrationNo.trim() } : {}),
    ...(input.note.trim() ? { note: input.note.trim() } : {}),
  };
}

/**
 * Giấy chứng nhận chọn được (QT-F15a): của chính thửa, status issued. "Khác Giấy chứng nhận lúc lập hồ sơ"
 * (transaction_case.current_certificate_id, T3.C3) máy chủ kiểm, trả 422 same_as_current; cột này chưa có trong phản hồi
 * hồ sơ của OpenAPI nên giao diện chưa ẩn được giấy đó khỏi danh sách.
 */
export function selectableCertificates(certs: readonly Certificate[] | undefined): Certificate[] {
  return (certs ?? []).filter((c) => c.id && c.status === "issued");
}

const CERT_ISSUE_TEXT: Readonly<Record<string, string>> = {
  not_found: "Giấy chứng nhận đã chọn không thuộc thửa đất của hồ sơ. Đồng bộ lại thửa từ VNPT iLIS rồi chọn lại.",
  not_issued: "Giấy chứng nhận đã chọn chưa ở trạng thái đã cấp. Chọn Giấy chứng nhận mới đã cấp.",
  same_as_current: "Giấy chứng nhận đã chọn là Giấy chứng nhận đang có lúc lập hồ sơ. Chọn Giấy chứng nhận mới do VNPT iLIS cấp.",
};

export function registrationErrorText(e: unknown): string {
  if (e instanceof ApiError) {
    const cert = e.details.find((d) => d.field === "new_certificate_id" && d.issue && CERT_ISSUE_TEXT[d.issue]);
    if (cert?.issue) return CERT_ISSUE_TEXT[cert.issue] ?? errorMessage(e);
    if (e.code === "CASE_INVALID_TRANSITION")
      return "Hồ sơ chưa đủ điều kiện chuyển bước: cần kết quả công chứng và (với chuyển nhượng, tặng cho, thừa kế) thông báo nghĩa vụ tài chính của cơ quan thuế.";
    if (e.code === "CONFLICT_STALE_VERSION") return "Hồ sơ vừa thay đổi ở nơi khác. Đã tải lại; kiểm tra rồi thực hiện lại.";
    if (e.code === "INTEGRATION_UNAVAILABLE") return "Chưa kiểm được chữ ký số do dịch vụ ký số không phản hồi. Hồ sơ chưa thay đổi; thử lại sau.";
  }
  return errorMessage(e);
}

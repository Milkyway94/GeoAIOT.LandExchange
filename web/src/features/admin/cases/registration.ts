// Logic thuần của nút bước 7 trên A-03 (docs/01 bước 7 và bảng chuyển trạng thái; docs/04 QT-F14, QT-F15).
import { ApiError, errorMessage } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";

type CaseType = components["schemas"]["CaseType"];
type CaseState = components["schemas"]["CaseState"];
type FeeItem = components["schemas"]["FeeItem"];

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

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export function completeRegistrationError(t: CaseType | undefined, certId: string): string | null {
  if (!issuesNewCertificate(t)) return null;
  const v = certId.trim();
  if (!v) return "Nhập mã định danh Giấy chứng nhận mới.";
  if (!UUID.test(v)) return "Mã định danh Giấy chứng nhận mới không đúng dạng UUID.";
  return null;
}

/** Thân gửi đi (chưa có signature): thế chấp, cho thuê không gửi new_certificate_id; ghi chú rỗng thì bỏ. */
export function completeRegistrationBody(t: CaseType | undefined, certId: string, note: string): { new_certificate_id?: string; note?: string } {
  return {
    ...(issuesNewCertificate(t) ? { new_certificate_id: certId.trim().toLowerCase() } : {}),
    ...(note.trim() ? { note: note.trim() } : {}),
  };
}

export function registrationErrorText(e: unknown): string {
  if (e instanceof ApiError) {
    if (e.code === "CASE_INVALID_TRANSITION")
      return "Hồ sơ chưa đủ điều kiện chuyển bước: cần kết quả công chứng và (với chuyển nhượng, tặng cho, thừa kế) thông báo nghĩa vụ tài chính của cơ quan thuế.";
    if (e.code === "CONFLICT_STALE_VERSION") return "Hồ sơ vừa thay đổi ở nơi khác. Đã tải lại; kiểm tra rồi thực hiện lại.";
    if (e.code === "INTEGRATION_UNAVAILABLE") return "Chưa kiểm được chữ ký số do dịch vụ ký số không phản hồi. Hồ sơ chưa thay đổi; thử lại sau.";
  }
  return errorMessage(e);
}

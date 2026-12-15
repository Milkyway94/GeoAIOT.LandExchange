// Logic thuần khối "Giá, thuế và lệ phí" và "Thời hạn xử lý" của A-03 (CaseDetail.dc.html). Enum FeeStatus lấy đúng từ
// contracts/openapi/transaction-service (khớp db/transaction/migrations); không thêm giá trị mới.
import type { components } from "@/api/generated/transaction-service";
import { formatDate } from "@/lib/format";
import { waivedText } from "@/lib/feeWaive";

type FeeItem = components["schemas"]["FeeItem"];


/** Cột "Trạng thái" của một khoản. Không bao giờ in null, undefined. */
export function feeStatusText(item: FeeItem, taxNoticeNo?: string | null): string {
  switch (item.status) {
    case "paid":
      return item.paid_at ? `Đã thu ${formatDate(item.paid_at)}` : "Đã thu";
    case "waived":
      return waivedText(item, taxNoticeNo);
    case "pending_settlement":
      return "Đã nộp, chờ Kho bạc đối soát";
    case "cancelled":
      return "Đã huỷ";
    default:
      return "Chưa thu";
  }
}

/** Tổng nghĩa vụ (không tính khoản miễn, huỷ) và phần còn chưa thu. */
export function feeTotals(items: readonly FeeItem[]): { total: number; outstanding: number } {
  const counted = items.filter((i) => i.status !== "waived" && i.status !== "cancelled");
  const total = counted.reduce((s, i) => s + (i.amount_vnd ?? 0), 0);
  const outstanding = counted.filter((i) => i.status === "unpaid").reduce((s, i) => s + (i.amount_vnd ?? 0), 0);
  return { total, outstanding };
}

/** "n ngày" hoặc "—" khi máy chủ chưa trả số (null, undefined). Không in "null ngày" (V3 L2). */
export function daysText(n: number | null | undefined, unit = "ngày"): string {
  return typeof n === "number" && Number.isFinite(n) ? `${n} ${unit}` : "—";
}

type Certificate = components["schemas"]["Certificate"];
type CaseState = components["schemas"]["CaseState"];
const BEFORE_COMPLETION: readonly CaseState[] = ["published", "deposit_held", "contract_signing", "registering"];

/**
 * QT-F15a (T3.C4): thửa có từ hai Giấy chứng nhận `issued` thì `current_certificate_id` của hồ sơ giữ null, nên kiểm
 * `same_as_current` không có tác dụng; A-03 cảnh báo để cán bộ tự đối chiếu iLIS trước khi hoàn tất. Từ T4.C0 (V3 G-17)
 * OfficerCaseDetail trả `current_certificate_id` và `parcel_detail.certificates`: cảnh báo khi id null mà thửa có từ hai
 * giấy `issued`, chỉ khi hồ sơ chưa hoàn tất. Truyền `undefined` (phản hồi cũ thiếu trường) thì suy từ danh sách giấy.
 */
/** Giấy chứng nhận hiển thị ở A-03: giấy ứng với current_certificate_id; không có thì giấy issued đầu tiên, rồi giấy đầu. */
export function caseCertificate(certs: readonly Certificate[] | undefined, currentCertificateId: string | null | undefined): Certificate | undefined {
  const list = certs ?? [];
  return (currentCertificateId ? list.find((c) => c.id === currentCertificateId) : undefined) ?? list.find((c) => c.status === "issued") ?? list[0];
}

export function multipleIssuedWarning(
  certs: readonly Certificate[] | undefined,
  state: CaseState | undefined,
  currentCertificateId?: string | null,
): boolean {
  if (!state || !BEFORE_COMPLETION.includes(state)) return false;
  if (currentCertificateId) return false;
  return (certs ?? []).filter((c) => c.status === "issued").length >= 2;
}

type Timeline = components["schemas"]["CaseTimelineEntry"];

/** Nhãn thao tác của một dòng nhật ký xử lý (V3 G-18: nhật ký phải ghi thao tác, không chỉ người thực hiện). */
export const ACTION_LABEL: Readonly<Record<string, string>> = {
  "case.submit": "Gửi hồ sơ",
  "case.receive": "Tiếp nhận hồ sơ",
  "case.intake": "Tiếp nhận hồ sơ",
  "case.assign": "Phân công cán bộ",
  "case.reassign": "Chuyển cán bộ xử lý",
  "case.verify.claim": "Nhận xử lý xác thực",
  "case.verify_claim": "Nhận xử lý xác thực",
  "case.verification_decide": "Ghi kết quả kiểm điều kiện",
  "case.eligibility.decide": "Ghi kết quả kiểm điều kiện",
  "case.approve": "Duyệt hồ sơ",
  "case.leader_approve": "Lãnh đạo duyệt cấp hai",
  "case.leader_reject": "Lãnh đạo không duyệt",
  "case.reject": "Từ chối hồ sơ",
  "case.return": "Trả lại hồ sơ do quá hạn bổ sung",
  "case.request_supplement": "Yêu cầu bổ sung",
  "case.suspend": "Tạm dừng hồ sơ",
  "case.resume": "Tiếp tục xử lý",
  "case.internal_note": "Ghi chú nội bộ",
  "case.notarize": "Ghi nhận hợp đồng công chứng",
  "case.start_registration": "Bắt đầu đăng bộ",
  "case.complete_registration": "Hoàn tất đăng bộ",
  "case.state_changed": "Chuyển trạng thái",
};

export function actionLabel(code: string | null | undefined): string | null {
  if (!code) return null;
  return ACTION_LABEL[code] ?? null;
}

const OFFICER_TAKE_ACTIONS: ReadonlySet<string> = new Set(["case.verify.claim", "case.verify_claim", "case.assign", "case.reassign", "case.receive", "case.intake"]);

/**
 * Cán bộ phụ trách (V3 G-18): phân công hiện hành; không có thì người cán bộ gần nhất nhận, tiếp nhận hoặc được phân
 * công theo nhật ký xử lý của chính phản hồi. Không có cả hai thì null ("Chưa phân công").
 */
export function responsibleOfficer(
  assigned: { full_name?: string | null; unit_name?: string | null } | null | undefined,
  history: readonly Timeline[] | undefined,
): { name: string; unit: string | null; fromHistory: boolean } | null {
  if (assigned?.full_name) return { name: assigned.full_name, unit: assigned.unit_name ?? null, fromHistory: false };
  const last = [...(history ?? [])]
    .filter((h) => h.actor_kind === "officer" && h.action_code && OFFICER_TAKE_ACTIONS.has(h.action_code) && h.actor_label)
    .sort((a, b) => (b.occurred_at ?? "").localeCompare(a.occurred_at ?? ""))[0];
  return last?.actor_label ? { name: last.actor_label, unit: null, fromHistory: true } : null;
}

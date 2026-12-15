// Mô hình phản ánh, kiến nghị, khiếu nại, tố cáo dùng chung cho C-14 (Complaints.dc.html) và màn xử lý của cán bộ, task T4.7.
// Sàn tiếp nhận và lưu văn bản trả lời của cơ quan có thẩm quyền; sàn không phán quyết tranh chấp (ràng buộc 5).
import type { components as Tx } from "@/api/generated/transaction-service";
import type { BadgeTone } from "@/design";

export type Complaint = Tx["schemas"]["Complaint"];
export type ComplaintType = Tx["schemas"]["ComplaintType"];
export type ComplaintStatus = Tx["schemas"]["ComplaintStatus"];
export type Conclusion = Tx["schemas"]["ComplaintResponseRequest"]["conclusion"];

export interface TypeInfo {
  label: string;
  short: string;
  hint: string;
  /** Câu thời hạn trả lời trên artboard; số ngày thực lấy từ cấu hình, giá trị nạp sẵn 15 và 30 ngày (db transaction V001). */
  deadline: string;
}

export const COMPLAINT_TYPE_INFO: Readonly<Record<ComplaintType, TypeInfo>> = {
  feedback: { label: "Phản ánh, kiến nghị", short: "Phản ánh", hint: "Góp ý về dịch vụ, thủ tục chậm", deadline: "Trả lời trong 15 ngày" },
  appeal: { label: "Khiếu nại", short: "Khiếu nại", hint: "Không đồng ý với quyết định hành chính", deadline: "Trả lời trong 30 ngày" },
  denunciation: { label: "Tố cáo", short: "Tố cáo", hint: "Tố cáo hành vi vi phạm của cán bộ", deadline: "Trả lời trong 30 ngày" },
};

export const COMPLAINT_TYPES: readonly ComplaintType[] = ["feedback", "appeal", "denunciation"];

export const COMPLAINT_STATUS_VIEW: Readonly<Record<ComplaintStatus, { label: string; tone: BadgeTone }>> = {
  draft: { label: "Nháp", tone: "m" },
  submitted: { label: "Đã gửi", tone: "i" },
  processing: { label: "Đang xử lý", tone: "w" },
  answered: { label: "Đã trả lời", tone: "ok" },
  closed: { label: "Đã đóng", tone: "m" },
  rejected: { label: "Không thụ lý", tone: "e" },
};

export const CONCLUSION_LABEL: Readonly<Record<Conclusion, string>> = {
  upheld: "Giữ nguyên quyết định",
  partially_accepted: "Chấp nhận một phần",
  accepted: "Chấp nhận",
  transferred: "Chuyển cơ quan có thẩm quyền",
  not_eligible: "Không đủ điều kiện thụ lý",
};

/** Kích thước tối đa một tệp kèm theo (artboard: tối đa 10 MB mỗi tệp). */
export const MAX_FILE_BYTES = 10 * 1024 * 1024;

export interface ComplaintDraft {
  type: ComplaintType | null;
  caseId: string;
  title: string;
  content: string;
  confirmed: boolean;
}

/** Lỗi theo trường của biểu mẫu gửi mới (độ dài theo ComplaintCreateRequest: tiêu đề ≥ 5, nội dung ≥ 20). */
export function draftErrors(d: ComplaintDraft): Partial<Record<"type" | "title" | "content" | "confirmed", string>> {
  const e: Partial<Record<"type" | "title" | "content" | "confirmed", string>> = {};
  if (!d.type) e.type = "Chọn loại văn bản.";
  if (d.title.trim().length < 5) e.title = "Tiêu đề cần tối thiểu 5 ký tự.";
  if (d.content.trim().length < 20) e.content = "Nội dung cần tối thiểu 20 ký tự.";
  if (!d.confirmed) e.confirmed = "Cần cam đoan nội dung trình bày là đúng sự thật.";
  return e;
}

/** Tệp quá 10 MB báo tại chính dòng tệp. */
export function fileError(size: number): string | null {
  return size > MAX_FILE_BYTES ? "Tệp vượt 10 MB, chọn tệp nhỏ hơn." : null;
}

/**
 * Người gửi ở góc nhìn cán bộ. Danh tính người tố cáo được bảo vệ (BR-072, QT-K3): API trả `identity_hidden = true` thì
 * giao diện che, không hiển thị mã công dân. Không có cờ thì hiển thị là đã xác thực VNeID.
 */
export function reporterText(c: Pick<Complaint, "identity_hidden" | "is_identity_protected" | "reporter_citizen_id">): string {
  if (c.identity_hidden) return "Danh tính được bảo vệ theo quy định về tố cáo";
  if (c.is_identity_protected) return "Danh tính được bảo vệ — bạn được xem (đã ghi nhật ký truy cập)";
  return "Công dân đã xác thực VNeID";
}

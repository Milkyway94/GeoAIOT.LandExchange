import type { components } from "@/api/generated/transaction-service";
import type { Tone } from "@/design/tokens";

export type ComplaintType = components["schemas"]["ComplaintType"];
export type ComplaintStatus = components["schemas"]["ComplaintStatus"];

/** Ba loại văn bản trên artboard M-Complaints; thời hạn trả lời hiển thị theo artboard, hạn thật do máy chủ tính (due_at). */
export const COMPLAINT_TYPES: readonly { type: ComplaintType; label: string; sub: string; due: string }[] = [
  { type: "feedback", label: "Phản ánh, kiến nghị", sub: "Góp ý về dịch vụ, thủ tục chậm", due: "Trả lời trong 15 ngày" },
  { type: "appeal", label: "Khiếu nại", sub: "Không đồng ý với quyết định hành chính", due: "Trả lời trong 30 ngày" },
  { type: "denunciation", label: "Tố cáo", sub: "Tố cáo hành vi vi phạm của cán bộ", due: "Trả lời trong 30 ngày" },
];

export const COMPLAINT_TYPE_SHORT: Readonly<Record<ComplaintType, string>> = {
  feedback: "Phản ánh",
  appeal: "Khiếu nại",
  denunciation: "Tố cáo",
};

export const COMPLAINT_STATUS_VIEW: Readonly<Record<ComplaintStatus, { label: string; tone: Tone }>> = {
  draft: { label: "Bản nháp", tone: "n" },
  submitted: { label: "Đã tiếp nhận", tone: "i" },
  processing: { label: "Đang xử lý", tone: "w" },
  answered: { label: "Đã trả lời", tone: "ok" },
  closed: { label: "Đã đóng", tone: "n" },
  rejected: { label: "Không thụ lý", tone: "e" },
};

/** Tham số ?loai= trên route /phan-anh (ví dụ từ C-10: hồ sơ bị từ chối → loai=appeal). */
export function parseComplaintType(v: string | undefined): ComplaintType {
  return v === "appeal" || v === "denunciation" ? v : "feedback";
}

export const TITLE_MAX = 200;
export const CONTENT_MIN = 20;

export interface ComplaintDraft {
  type: ComplaintType;
  caseId: string | null;
  title: string;
  content: string;
  declared: boolean;
}

export type ComplaintErrors = Partial<Record<"title" | "content" | "declared", string>>;

export function validateComplaint(d: ComplaintDraft): ComplaintErrors {
  const e: ComplaintErrors = {};
  if (d.title.trim() === "") e.title = "Nhập tiêu đề.";
  else if (d.title.trim().length > TITLE_MAX) e.title = `Tiêu đề tối đa ${TITLE_MAX} ký tự.`;
  if (d.content.trim().length < CONTENT_MIN) e.content = `Nội dung tối thiểu ${CONTENT_MIN} ký tự để cơ quan xử lý được.`;
  if (!d.declared) e.declared = "Cần cam đoan nội dung trước khi gửi.";
  return e;
}

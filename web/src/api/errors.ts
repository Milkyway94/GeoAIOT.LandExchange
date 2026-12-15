// Chuẩn hoá lỗi theo ErrorEnvelope (contracts/openapi/common.yaml).
import type { components } from "./generated/transaction-service";

type ErrorEnvelope = components["schemas"]["ErrorEnvelope"];

/** Một phần tử ErrorEnvelope.error.details: trường lỗi và mô tả. */
export interface ApiErrorDetail {
  field?: string;
  issue?: string;
}

export type ApiErrorKind = "unauthorized" | "forbidden" | "not_found" | "rate_limited" | "server" | "network";

export class ApiError extends Error {
  readonly status: number;
  readonly code: string | undefined;
  readonly kind: ApiErrorKind;
  readonly requestId: string | undefined;
  /** ErrorEnvelope.error.details: lỗi theo trường (ví dụ VALIDATION_FAILED). Rỗng khi máy chủ không trả. */
  readonly details: readonly ApiErrorDetail[];

  constructor(status: number, message: string, code?: string, requestId?: string, details: readonly ApiErrorDetail[] = []) {
    super(message);
    this.name = "ApiError";
    this.status = status;
    this.code = code;
    this.requestId = requestId;
    this.details = details;
    this.kind = kindOf(status);
  }
}

function kindOf(status: number): ApiErrorKind {
  if (status === 0) return "network";
  if (status === 401) return "unauthorized";
  if (status === 403) return "forbidden";
  if (status === 404) return "not_found";
  if (status === 429) return "rate_limited";
  return "server";
}

function isEnvelope(value: unknown): value is ErrorEnvelope {
  if (typeof value !== "object" || value === null || !("error" in value)) return false;
  const inner = (value as { error: unknown }).error;
  return typeof inner === "object" && inner !== null && "message" in inner;
}

const FALLBACK_MESSAGE = "Máy chủ chưa trả về dữ liệu. Vui lòng thử lại sau ít phút.";

interface FetchResult<T> {
  data?: T;
  error?: unknown;
  response: Response;
}

/** Lấy data hoặc ném ApiError có message tiếng Việt từ máy chủ (không chứa dấu vết kỹ thuật). */
export async function unwrap<T>(call: Promise<FetchResult<T>>): Promise<T> {
  let result: FetchResult<T>;
  try {
    result = await call;
  } catch {
    throw new ApiError(0, "Không kết nối được máy chủ. Kiểm tra kết nối mạng rồi thử lại.");
  }
  if (result.response.ok && result.data !== undefined) return result.data;
  const body = result.error;
  if (isEnvelope(body)) {
    const details = (body.error.details ?? []).map((d) => ({ field: d.field, issue: d.issue }));
    throw new ApiError(result.response.status, body.error.message, body.error.code, body.error.request_id, details);
  }
  throw new ApiError(result.response.status, FALLBACK_MESSAGE);
}

/**
 * Câu hiển thị theo mã lỗi, cột "Câu hiển thị" của bảng mã lỗi docs/04-api.md mục 1.5.
 * Mã có trong bảng thì dùng đúng câu của tài liệu, không dùng message máy chủ trả.
 */
export const ERROR_DISPLAY_TEXT: Readonly<Record<string, string>> = {
  PRICE_REFERENCE_UNAVAILABLE: "Chưa xác định được giá tham chiếu theo bảng giá đất cho thửa đất này.",
  AUTH_SIGNATURE_REQUIRED: "Thao tác này cần chữ ký số cá nhân.",
  AUTH_SIGNATURE_INVALID: "Chữ ký số không hợp lệ. Vui lòng kiểm tra chứng thư số và ký lại.",
  // QT-RT11 (T4.C1): giấy tờ đã tiêu huỷ theo quyết định thời hạn lưu trữ trả 410; hiện thông báo, không thử lại.
  DOCUMENT_DESTROYED: "Giấy tờ này đã được tiêu huỷ theo quyết định của cơ quan, không còn tải được.",
  SIGNER_CERTIFICATE_NOT_REGISTERED: "Chưa có chứng thư số cá nhân dùng được để ký. Vui lòng đăng ký chứng thư số rồi thử lại.",
};

export function errorMessage(error: unknown): string {
  if (!(error instanceof ApiError)) return FALLBACK_MESSAGE;
  return (error.code && ERROR_DISPLAY_TEXT[error.code]) || error.message;
}

/** Lỗi do chưa xác định được giá tham chiếu (422 PRICE_REFERENCE_UNAVAILABLE): không phải lỗi tải, không thử lại. */
export function isPriceReferenceUnavailable(error: unknown): boolean {
  return error instanceof ApiError && error.code === "PRICE_REFERENCE_UNAVAILABLE";
}

/**
 * Lỗi theo trường từ details của 400 VALIDATION_FAILED, lọc theo tiền tố trường (ví dụ "sample_data.").
 * Trả map tên trường (bỏ tiền tố) -> mô tả. Không phải ApiError hoặc không có details thì rỗng.
 */
export function fieldErrors(error: unknown, prefix = ""): Readonly<Record<string, string>> {
  if (!(error instanceof ApiError)) return {};
  const out: Record<string, string> = {};
  for (const d of error.details) {
    if (!d.field || !d.field.startsWith(prefix)) continue;
    const name = d.field.slice(prefix.length);
    if (name && out[name] === undefined) out[name] = d.issue?.trim() || "Giá trị không hợp lệ.";
  }
  return out;
}

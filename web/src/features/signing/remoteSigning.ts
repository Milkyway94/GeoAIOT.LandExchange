// Ký số cá nhân qua nhà cung cấp ký từ xa (docs/04 mục 3.6a, QT-SR1–QT-SR9; task T2.13d).
// Đề xuất mặc định đang áp của tài liệu: CC-169, CC-176, CC-189 còn mở.
// CẦN CHỐT: CC-169 — hình thức ký (USB token, ký từ xa hay cả hai). Đổi hình thức thì thay SigningTransport,
// không sửa các màn gọi.
//
// Luồng: dựng đối tượng được ký của chính thao tác → POST tạo yêu cầu ký → thăm dò GET theo poll_after_seconds →
// signed thì trả khối Signature để gửi kèm thao tác nghiệp vụ. Không có chữ ký giả: mọi signature_id do nhà
// cung cấp cấp (QT-SR8); mã này không có nhánh nào tự sinh signature_id.
import type { components as Doc } from "@/api/generated/document-service";
import type { components as Tx } from "@/api/generated/transaction-service";
import { ApiError } from "@/api/errors";

export type SigningRequest = Doc["schemas"]["SigningRequest"];
export type SigningRequestStatus = SigningRequest["status"];
export type Signature = Tx["schemas"]["Signature"];

/**
 * Đối tượng được ký (docs/09 mục 9.4a, lược đồ SignedObjectInput). `body` là thân yêu cầu nghiệp vụ bỏ khối
 * `signature`; kiểu sinh từ OpenAPI là Record<string, never> vì lược đồ thiếu additionalProperties (ghi ở
 * "Cần sửa hợp đồng" của T2.13d), nên module này dùng kiểu riêng và ép kiểu ở tầng gửi.
 */
export interface SignedObject {
  action_code: string;
  target_type: string;
  target_id: string;
  target_version: string | null;
  body: Readonly<Record<string, unknown>>;
}

export interface SigningRequestInput {
  signed_object: SignedObject;
  /** Câu ngắn hiện trên ứng dụng ký số; không chứa họ tên, số định danh. */
  display_text?: string;
  /** Chỉ cổng quản trị: chọn chứng thư khi có nhiều dòng gắn. */
  binding_id?: string;
}

/** Cách gọi tạo và đọc yêu cầu ký; công dân và cán bộ dùng hai nhóm đường dẫn khác nhau. */
export interface SigningTransport {
  create(input: SigningRequestInput, idempotencyKey: string): Promise<SigningRequest>;
  get(id: string): Promise<SigningRequest>;
}

/** Phân loại lỗi ký để giao diện chọn câu hiển thị và cách xử lý. */
export type SigningFailure =
  | "not_registered"
  | "declined"
  | "provider_rejected"
  | "provider_mismatch"
  | "identity_unverifiable"
  | "signer_mismatch"
  | "expired"
  | "unavailable"
  | "cancelled"
  | "failed";

export class SigningError extends Error {
  readonly kind: SigningFailure;
  readonly request: SigningRequest | undefined;

  constructor(kind: SigningFailure, request?: SigningRequest, cause?: unknown) {
    super(kind, cause === undefined ? undefined : { cause });
    this.name = "SigningError";
    this.kind = kind;
    this.request = request;
  }
}

export function isSigningError(e: unknown): e is SigningError {
  return e instanceof SigningError;
}

/** Mặc định của tài liệu khi phản hồi pending không có poll_after_seconds (QT-SR6, đề xuất 2 giây). */
export const DEFAULT_POLL_SECONDS = 2;

/**
 * Chuẩn hoá If-Match thành target_version (docs/09 mục 9.4a): bỏ khoảng trắng, tiền tố W/, cặp nháy kép;
 * rỗng thì null. Chỉ nhận số thập phân dạng ngắn nhất; sai dạng thì ném lỗi (máy chủ cũng trả 400).
 */
export function normalizeTargetVersion(ifMatch: string | number | null | undefined): string | null {
  if (ifMatch === null || ifMatch === undefined) return null;
  let v = String(ifMatch).trim();
  if (v.startsWith("W/")) v = v.slice(2);
  if (v.length >= 2 && v.startsWith('"') && v.endsWith('"')) v = v.slice(1, -1);
  if (v === "") return null;
  if (!/^(0|[1-9][0-9]*)$/.test(v)) throw new Error(`If-Match không đúng dạng số phiên bản: ${v}`);
  return v;
}

/** Bỏ khối `signature` ở cấp đầu của thân yêu cầu: đó là phần được ký (QT-SIG1). */
export function withoutSignature(body: Readonly<Record<string, unknown>>): Record<string, unknown> {
  return Object.fromEntries(Object.entries(body).filter(([k, v]) => k !== "signature" && v !== undefined));
}

export function buildSignedObject(args: {
  actionCode: string;
  targetType: string;
  targetId: string;
  ifMatch: string | number | null | undefined;
  body: Readonly<Record<string, unknown>>;
}): SignedObject {
  return {
    action_code: args.actionCode,
    target_type: args.targetType,
    target_id: args.targetId,
    target_version: normalizeTargetVersion(args.ifMatch),
    body: withoutSignature(args.body),
  };
}

/** Kết quả cuối của một yêu cầu ký: khối Signature khi signed, lỗi phân loại khi rejected, expired. */
export function outcomeOf(req: SigningRequest): Signature {
  if (req.status === "signed") {
    if (!req.signature_id || !req.certificate_serial) throw new SigningError("failed", req);
    return { signature_id: req.signature_id, certificate_serial: req.certificate_serial, ...(req.signed_at ? { signed_at: req.signed_at } : {}) };
  }
  if (req.status === "expired") throw new SigningError("expired", req);
  if (req.status === "rejected") throw new SigningError(rejectedKind(req.status_reason), req);
  throw new SigningError("failed", req);
}

/**
 * Ánh xạ `status_reason` của yêu cầu ký `rejected` (docs/04 QT-SR10) sang loại lỗi hiển thị. `signer_identity_unverifiable`
 * (thêm ở T2.C13: công dân ký bằng chứng thư không chứng minh được danh tính, QT-SIG6 bước c) có câu hướng dẫn riêng;
 * `provider_mismatch` chỉ còn nghĩa chữ ký không khớp mã băm hoặc chứng thư thuộc người khác. Nhận thêm `signer_mismatch`
 * (mã `failure_reason` của QT-SIG6) phòng khi nhà cung cấp chuyển nguyên mã. Mã lạ: nhóm "nhà cung cấp từ chối" như QT-SR10.
 */
export function rejectedKind(reason: string | null | undefined): SigningFailure {
  switch (reason) {
    case "declined_by_signer":
      return "declined";
    case "provider_mismatch":
      return "provider_mismatch";
    case "signer_identity_unverifiable":
      return "identity_unverifiable";
    case "signer_mismatch":
      return "signer_mismatch";
    case "expired_unconfirmed":
    case "cancelled_by_relying_party":
      return "expired";
    default:
      return "provider_rejected";
  }
}

function isUnavailable(e: unknown): boolean {
  return e instanceof ApiError && (e.status === 502 || e.kind === "network");
}

/** Lỗi khi tạo yêu cầu: 422 SIGNER_CERTIFICATE_NOT_REGISTERED, 502 nhà cung cấp; lỗi khác giữ nguyên. */
function mapCreateError(e: unknown): unknown {
  if (e instanceof ApiError && e.code === "SIGNER_CERTIFICATE_NOT_REGISTERED") return new SigningError("not_registered", undefined, e);
  if (isUnavailable(e)) return new SigningError("unavailable", undefined, e);
  return e;
}

function abortableWait(ms: number, signal?: AbortSignal): Promise<void> {
  return new Promise((resolve, reject) => {
    if (signal?.aborted) {
      reject(new SigningError("cancelled"));
      return;
    }
    const t = setTimeout(() => {
      signal?.removeEventListener("abort", onAbort);
      resolve();
    }, ms);
    function onAbort() {
      clearTimeout(t);
      reject(new SigningError("cancelled"));
    }
    signal?.addEventListener("abort", onAbort, { once: true });
  });
}

export interface RunSigningOptions {
  onUpdate?: (req: SigningRequest) => void;
  signal?: AbortSignal;
  idempotencyKey?: string;
  /** Thay đồng hồ chờ trong kiểm thử. */
  wait?: (ms: number, signal?: AbortSignal) => Promise<void>;
  now?: () => number;
}

/**
 * Tạo yêu cầu ký rồi thăm dò tới trạng thái cuối. Nhà cung cấp không phản hồi khi thăm dò (502): yêu cầu vẫn
 * pending ở máy chủ, tiếp tục thăm dò tới hết expires_at rồi báo "unavailable" (QT-SR6).
 */
export async function runRemoteSigning(transport: SigningTransport, input: SigningRequestInput, opts: RunSigningOptions = {}): Promise<Signature> {
  const wait = opts.wait ?? abortableWait;
  const now = opts.now ?? Date.now;
  const key = opts.idempotencyKey ?? crypto.randomUUID();
  let req: SigningRequest;
  try {
    req = await transport.create(input, key);
  } catch (e) {
    throw mapCreateError(e);
  }
  opts.onUpdate?.(req);
  while (req.status === "pending") {
    await wait(Math.max(1, req.poll_after_seconds ?? DEFAULT_POLL_SECONDS) * 1000, opts.signal);
    if (opts.signal?.aborted) throw new SigningError("cancelled", req);
    try {
      req = await transport.get(req.id);
    } catch (e) {
      if (!isUnavailable(e)) throw e;
      if (now() >= Date.parse(req.expires_at)) throw new SigningError("unavailable", req, e);
      continue;
    }
    opts.onUpdate?.(req);
  }
  return outcomeOf(req);
}

/** Số giây còn lại tới expires_at, không âm. */
export function secondsLeft(expiresAt: string, nowMs: number): number {
  const ms = Date.parse(expiresAt) - nowMs;
  return Number.isFinite(ms) ? Math.max(0, Math.ceil(ms / 1000)) : 0;
}

/** "4:05" — phút:giây còn lại. */
export function formatCountdown(seconds: number): string {
  const s = Math.max(0, Math.floor(seconds));
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, "0")}`;
}

export type SigningAudience = "officer" | "citizen";

/** Hướng dẫn chung cho công dân khi chứng thư không chứng minh được là của mình (QT-SIG6 bước c). */
const CITIZEN_CERT_GUIDANCE =
  "Hãy ký lại bằng chứng thư số cá nhân có số định danh (số căn cước) của chính bạn, hoặc nộp hồ sơ tại quầy của chi nhánh Văn phòng Đăng ký đất đai nơi có đất.";
const CITIZEN_UNVERIFIABLE_TEXT = `Chứng thư số đã dùng để ký không mang số định danh cá nhân, nên hệ thống không xác định được chứng thư này là của bạn. ${CITIZEN_CERT_GUIDANCE}`;
const OFFICER_UNVERIFIABLE_TEXT = "Chứng thư số đã dùng để ký không xác định được người ký. Ký lại bằng chứng thư số cá nhân đã khai cho tài khoản của bạn.";
const CITIZEN_SIGNER_MISMATCH_TEXT =
  "Chứng thư số đã dùng để ký không phải của bạn (không khớp số định danh của tài khoản VNeID đang đăng nhập). Hãy ký bằng chứng thư số cá nhân của chính bạn.";
const OFFICER_SIGNER_MISMATCH_TEXT =
  "Chứng thư số đã dùng để ký không phải chứng thư đang khai cho tài khoản của bạn, hoặc đã bị thu hồi. Đề nghị quản trị hệ thống kiểm tra chứng thư đã khai rồi ký lại.";

/** Câu hiển thị theo loại lỗi ký (docs/04 mục 1.5, QT-SR9). Dữ liệu đã nhập luôn được giữ nguyên. */
export function signingFailureText(kind: SigningFailure, audience: SigningAudience): string {
  switch (kind) {
    case "not_registered":
      return audience === "officer"
        ? "Tài khoản của bạn chưa được khai chứng thư số cá nhân đang hiệu lực để ký từ xa. Đề nghị quản trị hệ thống khai chứng thư cho tài khoản (màn Người dùng và phân quyền) rồi ký lại."
        : "Chưa có chứng thư số cá nhân dùng được để ký. Vui lòng đăng ký chứng thư số rồi thử lại.";
    case "declined":
      return "Yêu cầu ký đã bị từ chối trên ứng dụng ký số. Có thể ký lại bằng một yêu cầu mới.";
    case "provider_rejected":
      return "Nhà cung cấp dịch vụ ký số từ chối yêu cầu ký. Có thể ký lại bằng một yêu cầu mới; lặp lại nhiều lần thì liên hệ nhà cung cấp.";
    case "provider_mismatch":
      // QT-SR10 sau T2.C13: chữ ký không khớp mã băm hoặc chứng thư thuộc người khác. Trường hợp chứng thư không mang số
      // định danh đã tách thành signer_identity_unverifiable (câu riêng ở identity_unverifiable).
      return audience === "citizen"
        ? "Chữ ký nhận về không khớp nội dung cần ký, hoặc chứng thư số đã dùng không phải của bạn, nên không được dùng. Hãy ký lại bằng chứng thư số cá nhân của chính bạn bằng một yêu cầu mới."
        : "Chữ ký nhận về không khớp nội dung cần ký hoặc không thuộc chứng thư của bạn, nên không được dùng. Có thể ký lại bằng một yêu cầu mới.";
    case "identity_unverifiable":
      return audience === "citizen" ? CITIZEN_UNVERIFIABLE_TEXT : OFFICER_UNVERIFIABLE_TEXT;
    case "signer_mismatch":
      return audience === "citizen" ? CITIZEN_SIGNER_MISMATCH_TEXT : OFFICER_SIGNER_MISMATCH_TEXT;
    case "expired":
      return "Yêu cầu ký đã hết hạn mà chưa được xác nhận trên ứng dụng ký số. Có thể ký lại bằng một yêu cầu mới.";
    case "unavailable":
      return "Nhà cung cấp dịch vụ ký số tạm thời không phản hồi. Vui lòng thử lại sau ít phút.";
    case "cancelled":
      return "Đã dừng chờ xác nhận ký. Có thể ký lại khi sẵn sàng.";
    default:
      return "Chưa ký được. Vui lòng thử lại.";
  }
}

/**
 * Câu hiển thị khi thao tác trả 403 AUTH_SIGNATURE_INVALID theo `details[].issue` (docs/04 danh mục `failure_reason`
 * của VerifySignature, QT-SIG6; docs/07 C-09 bước 5). Mã lạ hoặc lỗi khác: null, bên gọi dùng câu chung.
 */
export function signatureInvalidText(e: unknown, audience: SigningAudience): string | null {
  if (!(e instanceof ApiError) || e.code !== "AUTH_SIGNATURE_INVALID") return null;
  const issues = e.details.map((d) => d.issue);
  if (issues.includes("signer_identity_unverifiable")) return signingFailureText("identity_unverifiable", audience);
  if (issues.includes("signer_mismatch")) return signingFailureText("signer_mismatch", audience);
  return null;
}

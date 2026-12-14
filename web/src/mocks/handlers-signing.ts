// MSW đóng vai document-service và nhà cung cấp ký từ xa (infra/mocks/ca) cho luồng ký số (docs/04 mục 3.6a,
// task T2.13d). Chỉ chạy dưới MSW; mã sản phẩm không có nhánh ký giả (QT-SR8). Mọi số sê-ri, mã chữ ký ở đây
// là dữ liệu giả lập, không có giá trị pháp lý.
import { http, HttpResponse } from "msw";
import type { components as Doc } from "@/api/generated/document-service";
import { mockOfficer } from "./fixtures";
import { MOCK_USERS, ROLE_PERMISSIONS } from "./fixtures-admin";
import { BASE, envelope, isEmpty, pageMeta, scenarioResponse } from "./respond";
import { getMockOfficerRole, getMockSigningOutcome } from "./scenario";

type SigningRequest = Doc["schemas"]["SigningRequest"];
type SignerBinding = Doc["schemas"]["SignerBinding"];
type Signer = "citizen" | "officer";

const TTL_MS = 5 * 60 * 1000;
const POLL_SECONDS = 1;

/** Tuần tự hoá khoá sắp xếp (gần JCS) để so đối tượng được ký trong giả lập. */
export function canonical(v: unknown): string {
  if (v === null || typeof v !== "object") return JSON.stringify(v);
  if (Array.isArray(v)) return `[${v.map(canonical).join(",")}]`;
  const o = v as Record<string, unknown>;
  return `{${Object.keys(o)
    .filter((k) => o[k] !== undefined)
    .sort()
    .map((k) => `${JSON.stringify(k)}:${canonical(o[k])}`)
    .join(",")}}`;
}

/** Mã băm giả lập 64 ký tự hệ 16 (không phải SHA-256; chỉ để đúng dạng của hợp đồng). */
function fakeDigest(s: string): string {
  let out = "";
  for (let seed = 0; out.length < 64; seed++) {
    let h = 0x811c9dc5 ^ seed;
    for (let i = 0; i < s.length; i++) h = Math.imul(h ^ s.charCodeAt(i), 0x01000193);
    out += (h >>> 0).toString(16).padStart(8, "0");
  }
  return out.slice(0, 64);
}

interface StoredRequest {
  signer: Signer;
  record: SigningRequest;
  canonical: string;
}

const requests = new Map<string, StoredRequest>();
/** signature_id do "nhà cung cấp" cấp → đối tượng đã ký. */
const signatures = new Map<string, string>();

function signedObjectOf(raw: unknown): { ok: true; obj: Record<string, unknown> } | { ok: false } {
  if (typeof raw !== "object" || raw === null) return { ok: false };
  const o = raw as Record<string, unknown>;
  const body = o.body;
  const tv = o.target_version;
  if (typeof o.action_code !== "string" || typeof o.target_type !== "string" || typeof o.target_id !== "string") return { ok: false };
  if (!(tv === null || (typeof tv === "string" && /^(0|[1-9][0-9]*)$/.test(tv)))) return { ok: false };
  if (typeof body !== "object" || body === null || Array.isArray(body) || "signature" in body) return { ok: false };
  return { ok: true, obj: o };
}

async function createRequest(request: Request, signer: Signer): Promise<Response> {
  const r = await scenarioResponse(signer === "officer");
  if (r) return r;
  const outcome = getMockSigningOutcome();
  if (outcome === "unavailable") return envelope(502, "INTEGRATION_UNAVAILABLE", "Hệ thống liên thông tạm thời không phản hồi. Vui lòng thử lại sau.");
  if (outcome === "not_registered") {
    return envelope(422, "SIGNER_CERTIFICATE_NOT_REGISTERED", "Chưa có chứng thư số cá nhân dùng được để ký. Vui lòng đăng ký chứng thư số rồi thử lại.");
  }
  if (!request.headers.get("Idempotency-Key")) return envelope(400, "VALIDATION_FAILED", "Thiếu header Idempotency-Key.", [{ field: "Idempotency-Key", issue: "required" }]);
  const body = (await request.json()) as Record<string, unknown>;
  if (signer === "citizen" && "binding_id" in body) return envelope(400, "VALIDATION_FAILED", "Công dân không gửi binding_id.", [{ field: "binding_id", issue: "not_allowed" }]);
  const so = signedObjectOf(body.signed_object);
  if (!so.ok) return envelope(400, "VALIDATION_FAILED", "Đối tượng được ký không đúng dạng.", [{ field: "signed_object", issue: "invalid" }]);
  const text = canonical(so.obj);
  const now = Date.now();
  const id = crypto.randomUUID();
  const record: SigningRequest = {
    id,
    status: "pending",
    status_reason: null,
    action_code: String(so.obj.action_code),
    target_type: String(so.obj.target_type),
    target_id: String(so.obj.target_id),
    target_version: (so.obj.target_version as string | null) ?? null,
    signed_digest: fakeDigest(text),
    display_text: typeof body.display_text === "string" ? body.display_text : null,
    provider_code: "ca_mock",
    signature_id: null,
    certificate_serial: null,
    signed_at: null,
    expires_at: new Date(now + TTL_MS).toISOString(),
    created_at: new Date(now).toISOString(),
    completed_at: null,
    poll_after_seconds: POLL_SECONDS,
  };
  requests.set(id, { signer, record, canonical: text });
  return HttpResponse.json({ data: record }, { status: 201 });
}

/** Lần thăm dò đầu tiên sau khi tạo: "nhà cung cấp" trả kết cục theo ?msw_sign=. */
function advance(s: StoredRequest): SigningRequest {
  const r = s.record;
  if (r.status !== "pending") return r;
  const outcome = getMockSigningOutcome();
  const done = { poll_after_seconds: null, completed_at: new Date().toISOString() };
  let next: SigningRequest = r;
  if (outcome === "pending") return r;
  if (outcome === "declined") next = { ...r, ...done, status: "rejected", status_reason: "declined_by_signer" };
  else if (outcome === "provider_rejected") next = { ...r, ...done, status: "rejected", status_reason: "provider_rejected" };
  else if (outcome === "provider_mismatch") next = { ...r, ...done, status: "rejected", status_reason: "provider_mismatch" };
  else if (outcome === "signer_unverifiable") next = { ...r, ...done, status: "rejected", status_reason: "signer_identity_unverifiable" };
  else if (outcome === "expired") next = { ...r, ...done, status: "expired", status_reason: "expired_unconfirmed" };
  else {
    const signatureId = crypto.randomUUID();
    signatures.set(signatureId, s.canonical);
    next = { ...r, ...done, status: "signed", signature_id: signatureId, certificate_serial: s.signer === "officer" ? "5a3f0c21e9b7" : "7d10e4b2c8a1", signed_at: done.completed_at };
  }
  s.record = next;
  return next;
}

function getRequest(id: string, signer: Signer): Response {
  const s = requests.get(id);
  if (!s || s.signer !== signer) return envelope(404, "NOT_FOUND", "Không tìm thấy yêu cầu ký.");
  return HttpResponse.json({ data: advance(s) });
}

export function normalizeIfMatch(v: string | null): string | null {
  if (v === null) return null;
  let t = v.trim();
  if (t.startsWith("W/")) t = t.slice(2);
  if (t.startsWith('"') && t.endsWith('"') && t.length >= 2) t = t.slice(1, -1);
  return t === "" ? null : t;
}

/**
 * Kiểm chữ ký của một thao tác như DocumentService.VerifySignature (QT-SIG1, QT-SIG2): thiếu khối signature thì
 * 403 AUTH_SIGNATURE_REQUIRED; signature_id không do "nhà cung cấp" cấp, hoặc đối tượng dựng lại khác đối tượng
 * đã ký (digest_mismatch) thì 403 AUTH_SIGNATURE_INVALID. Trả null khi hợp lệ.
 */
export function checkMockSignature(
  request: Request,
  body: Record<string, unknown>,
  action: { actionCode: string; targetType: string; targetId: string; useIfMatch: boolean },
): Response | null {
  const sig = body.signature as { signature_id?: string; certificate_serial?: string } | undefined;
  if (!sig?.signature_id || !sig.certificate_serial) return envelope(403, "AUTH_SIGNATURE_REQUIRED", "Thao tác này cần chữ ký số cá nhân.");
  const invalid = (issue: string) =>
    envelope(403, "AUTH_SIGNATURE_INVALID", "Chữ ký số không hợp lệ. Vui lòng kiểm tra chứng thư số và ký lại.", [{ field: "signature", issue }]);
  if (getMockSigningOutcome() === "invalid") return invalid("certificate_revoked");
  if (getMockSigningOutcome() === "signer_mismatch") return invalid("signer_mismatch");
  const signed = signatures.get(sig.signature_id);
  if (!signed) return invalid("signature_not_found");
  const rest = Object.fromEntries(Object.entries(body).filter(([k]) => k !== "signature"));
  const rebuilt = canonical({
    action_code: action.actionCode,
    target_type: action.targetType,
    target_id: action.targetId,
    target_version: action.useIfMatch ? normalizeIfMatch(request.headers.get("If-Match")) : null,
    body: rest,
  });
  return rebuilt === signed ? null : invalid("digest_mismatch");
}

// ---------- Gắn chứng thư cá nhân với tài khoản cán bộ (QT-SB1–QT-SB5) ----------

const ADMIN_REF = { id: MOCK_USERS.find((u) => (u.roles ?? []).includes("system_admin"))?.id ?? "", full_name: "Quản trị giả lập" };
const SELF = mockOfficer("unit_leader");
const SECOND = MOCK_USERS[1];

function initialBindings(): SignerBinding[] {
  return [
    {
      id: "5b000000-0000-4000-8000-000000000001",
      officer: { id: SELF.id, full_name: SELF.full_name, unit_name: SELF.unit_name },
      provider_code: "ca_mock",
      provider_signer_ref: "canbo.gialap@ca-gia-lap",
      certificate_serial: "5a3f0c21e9b7",
      certificate_issuer: "CN=CA giả lập (infra/mocks/ca)",
      certificate_subject: "CN=Cán bộ giả lập",
      certificate_valid_from: "2026-01-01T00:00:00+07:00",
      certificate_valid_to: "2028-01-01T00:00:00+07:00",
      status: "active",
      declared_by: ADMIN_REF,
      declared_at: "2026-12-01T09:00:00+07:00",
      declare_reason: "Văn bản cấp chứng thư giả lập số GL-01",
      revoked_by: null,
      revoked_at: null,
      revoke_reason: null,
      version: 1,
    },
    {
      id: "5b000000-0000-4000-8000-000000000002",
      officer: { id: SECOND?.id, full_name: SECOND?.full_name, unit_name: SECOND?.unit_name },
      provider_code: "ca_mock",
      provider_signer_ref: "canbo.gialap2@ca-gia-lap",
      certificate_serial: "3c9e7a10f4",
      certificate_issuer: "CN=CA giả lập (infra/mocks/ca)",
      certificate_subject: "CN=Cán bộ giả lập số 2",
      certificate_valid_from: "2025-06-01T00:00:00+07:00",
      certificate_valid_to: "2027-06-01T00:00:00+07:00",
      status: "revoked",
      declared_by: ADMIN_REF,
      declared_at: "2025-06-02T09:00:00+07:00",
      declare_reason: "Văn bản cấp chứng thư giả lập số GL-02",
      revoked_by: ADMIN_REF,
      revoked_at: "2026-11-20T10:00:00+07:00",
      revoke_reason: "Cán bộ báo mất thiết bị ký số (giả lập)",
      version: 2,
    },
  ];
}

let bindings: SignerBinding[] = initialBindings();

export function resetMockSigning(): void {
  bindings = initialBindings();
  requests.clear();
  signatures.clear();
}

function canManage(): boolean {
  return ROLE_PERMISSIONS[getMockOfficerRole()].includes("user.manage");
}

const denied = () => envelope(403, "PERMISSION_DENIED", "Tài khoản không có quyền thực hiện thao tác này.");

let serialSeq = 0x1a2b3c;

export const signingHandlers = [
  http.post(`${BASE}/signing-requests`, ({ request }) => createRequest(request, "citizen")),
  http.get(`${BASE}/signing-requests/:id`, ({ params }) => getRequest(String(params.id), "citizen")),
  http.post(`${BASE}/admin/signing-requests`, ({ request }) => createRequest(request, "officer")),
  http.get(`${BASE}/admin/signing-requests/:id`, ({ params }) => getRequest(String(params.id), "officer")),

  http.get(`${BASE}/admin/signer-bindings`, async ({ request }) => {
    const r = await scenarioResponse(true);
    if (r) return r;
    const q = new URL(request.url).searchParams;
    const officerId = canManage() ? q.get("officer_id") : SELF.id;
    const status = q.get("status");
    const rows = isEmpty()
      ? []
      : bindings.filter((b) => (!officerId || b.officer.id === officerId) && (!status || b.status === status));
    return HttpResponse.json({ data: rows, meta: pageMeta(rows.length, Number(q.get("page_size") ?? "20")) });
  }),

  http.post(`${BASE}/admin/signer-bindings`, async ({ request }) => {
    if (!canManage()) return denied();
    const body = (await request.json()) as Record<string, string>;
    if (body.officer_id === SELF.id) return envelope(403, "PERMISSION_DENIED", "Không tự khai chứng thư cho tài khoản của mình.");
    const officer = MOCK_USERS.find((u) => u.id === body.officer_id && u.account_status === "active");
    if (!officer) return envelope(404, "NOT_FOUND", "Không tìm thấy tài khoản cán bộ đang hoạt động.");
    const ref = (body.provider_signer_ref ?? "").trim();
    if (ref.includes("khong-ton-tai")) {
      return envelope(422, "SIGNER_CERTIFICATE_NOT_REGISTERED", "Nhà cung cấp không có tài khoản ký này.", [{ field: "provider_signer_ref", issue: "signer_not_found" }]);
    }
    if (bindings.some((b) => b.status === "active" && b.provider_signer_ref === ref)) {
      return envelope(409, "CONFLICT_DUPLICATE", "Tài khoản ký này đã gắn với một cán bộ khác đang hiệu lực.");
    }
    serialSeq += 1;
    const created: SignerBinding = {
      id: crypto.randomUUID(),
      officer: { id: officer.id, full_name: officer.full_name, unit_name: officer.unit_name },
      provider_code: body.provider_code ?? "ca_mock",
      provider_signer_ref: ref,
      certificate_serial: serialSeq.toString(16),
      certificate_issuer: "CN=CA giả lập (infra/mocks/ca)",
      certificate_subject: `CN=${officer.full_name ?? "Cán bộ"}`,
      certificate_valid_from: "2026-12-01T00:00:00+07:00",
      certificate_valid_to: "2028-12-01T00:00:00+07:00",
      status: "active",
      declared_by: ADMIN_REF,
      declared_at: new Date().toISOString(),
      declare_reason: body.declare_reason,
      revoked_by: null,
      revoked_at: null,
      revoke_reason: null,
      version: 1,
    };
    bindings = [created, ...bindings];
    return HttpResponse.json({ data: created }, { status: 201 });
  }),

  http.post(`${BASE}/admin/signer-bindings/:id/revoke`, async ({ params, request }) => {
    if (!canManage()) return denied();
    const b = bindings.find((x) => x.id === params.id);
    if (!b) return envelope(404, "NOT_FOUND", "Không tìm thấy dòng gắn chứng thư.");
    if (normalizeIfMatch(request.headers.get("If-Match")) !== String(b.version)) {
      return envelope(409, "CONFLICT_STALE_VERSION", "Dữ liệu đã được người khác cập nhật. Tải lại rồi thử lại.");
    }
    if (b.status !== "active") return envelope(409, "CONFLICT_STALE_VERSION", "Chứng thư đã thu hồi, không thu hồi lại được.");
    const body = (await request.json()) as { reason?: string };
    if (!body.reason?.trim()) return envelope(400, "VALIDATION_FAILED", "Thiếu lý do thu hồi.", [{ field: "reason", issue: "required" }]);
    const revoked: SignerBinding = { ...b, status: "revoked", revoked_by: ADMIN_REF, revoked_at: new Date().toISOString(), revoke_reason: body.reason.trim(), version: b.version + 1 };
    bindings = bindings.map((x) => (x.id === b.id ? revoked : x));
    return HttpResponse.json({ data: revoked });
  }),
];

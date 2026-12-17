// Handler giả lập riêng cho ứng dụng di động: đăng nhập VNeID với redirect_uri của ứng dụng, gửi phản ánh và
// khiếu nại, bước xử lý theo hình thức. DỮ LIỆU GIẢ LẬP — không phải số liệu thật của TP Cần Thơ.
import { http, HttpResponse } from "msw";
import type { components as Tx } from "@/api/generated/transaction-service";
import { MOBILE_REDIRECT_URI } from "@/lib/env";
import { MOCK_COMPLAINTS } from "./fixtures-citizen";
import { mockDraftStore } from "./handlers-citizen";
import { BASE, envelope, json, scenarioResponse } from "./respond";

type CaseType = Tx["schemas"]["CaseType"];
type CaseProcedure = Tx["schemas"]["CaseProcedure"];
type Complaint = Tx["schemas"]["Complaint"];
type ComplaintCreate = Tx["schemas"]["ComplaintCreateRequest"];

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
const CASE_TYPES: readonly CaseType[] = ["transfer", "gift", "mortgage", "inheritance", "lease"];

/** Bước theo hình thức như transaction-service: chỉ chuyển nhượng có bước 4, 5 (công bố, đặt cọc). */
export function mockProcedure(t: CaseType): CaseProcedure {
  const listing = t === "transfer";
  return {
    case_type: t,
    steps: [1, 2, 3, 4, 5, 6, 7, 8].map((n) => {
      const applies = (n !== 4 && n !== 5) || listing;
      return {
        step_no: n,
        step_label: LABEL[n] ?? "",
        applies,
        sla_working_days: applies ? (SLA[n] ?? null) : null,
        handled_by: applies ? (HANDLED_BY[n] ?? null) : null,
      };
    }),
  };
}

const sent: Complaint[] = [];
let seq = 1;

/** Xoá văn bản đã gửi trong phiên giả lập (kiểm thử). */
export function resetMobileMocks(): void {
  sent.length = 0;
  seq = 1;
}

const DUE_DAYS: Readonly<Record<Tx["schemas"]["ComplaintType"], number>> = { feedback: 15, appeal: 30, denunciation: 30 };
const PREFIX: Readonly<Record<Tx["schemas"]["ComplaintType"], string>> = { feedback: "PA", appeal: "KN", denunciation: "TC" };

/**
 * Hạn khiếu nại và cờ quá thời hiệu như transaction-service (BR-074, T4.C2): chỉ với khiếu nại gắn hồ sơ bị từ chối có
 * reject_reason.appeal_deadline_at. Quá hạn vẫn nhận (201), không trả 422.
 */
function appealWindow(type: Tx["schemas"]["ComplaintType"], caseId: string | null | undefined, now: Date): { caseCode: string | null; deadline: string | null; late: boolean } {
  const detail = caseId ? mockDraftStore.find(caseId) : null;
  const caseCode = detail?.case_code ?? null;
  const deadline = type === "appeal" ? (detail?.reject_reason?.appeal_deadline_at ?? null) : null;
  return { caseCode, deadline, late: deadline !== null && now.getTime() > new Date(deadline).getTime() };
}

export const mobileHandlers = [
  // identity-service: GET /auth/vneid/authorize-url — redirect_uri phải khớp tuyệt đối giá trị của ứng dụng (QT-VR2).
  http.get(`${BASE}/auth/vneid/authorize-url`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const redirect = new URL(request.url).searchParams.get("redirect_uri") ?? "";
    if (redirect !== MOBILE_REDIRECT_URI) {
      return envelope(400, "VALIDATION_FAILED", "Dữ liệu gửi lên không hợp lệ.", [{ field: "redirect_uri", issue: "not_allowed" }]);
    }
    // Realm công dân của Keycloak giả lập (infra/keycloak); ở chế độ giả lập ứng dụng không mở trình duyệt.
    const authorize = new URL("http://localhost:8180/realms/citizen/protocol/openid-connect/auth");
    authorize.searchParams.set("kc_idp_hint", "vneid");
    authorize.searchParams.set("redirect_uri", redirect);
    authorize.searchParams.set("state", "gia-lap-state");
    return json({
      data: {
        authorize_url: authorize.toString(),
        state: "gia-lap-state",
        code_challenge: "gia-lap-code-challenge",
        code_challenge_method: "S256",
      },
    });
  }),
  http.get(`${BASE}/case-procedures`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const t = new URL(request.url).searchParams.get("case_type") as CaseType | null;
    if (!t || !CASE_TYPES.includes(t)) {
      return envelope(400, "VALIDATION_FAILED", "Thiếu hình thức giao dịch.", [{ field: "case_type", issue: "required" }]);
    }
    return json({ data: mockProcedure(t) });
  }),
  // POST /complaints: cấp giấy biên nhận ngay, hạn trả lời 15 ngày (phản ánh) hoặc 30 ngày (khiếu nại, tố cáo).
  http.post(`${BASE}/complaints`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const body = (await request.json()) as Partial<ComplaintCreate>;
    const details: { field: string; issue: string }[] = [];
    if (!body.complaint_type || !(body.complaint_type in DUE_DAYS)) details.push({ field: "complaint_type", issue: "required" });
    if (!body.title?.trim()) details.push({ field: "title", issue: "Nhập tiêu đề." });
    if (!body.content?.trim()) details.push({ field: "content", issue: "Nhập nội dung chi tiết." });
    if (body.declaration_confirmed !== true) details.push({ field: "declaration_confirmed", issue: "must_be_true" });
    if (details.length > 0 || !body.complaint_type) {
      return envelope(400, "VALIDATION_FAILED", "Dữ liệu gửi lên không hợp lệ.", details);
    }
    const now = new Date();
    const due = new Date(now.getTime() + DUE_DAYS[body.complaint_type] * 24 * 60 * 60 * 1000);
    const code = `${PREFIX[body.complaint_type]}-2026-${String(900 + seq).padStart(5, "0")}`;
    seq += 1;
    const window = appealWindow(body.complaint_type, body.case_id, now);
    const created: Complaint = {
      id: `c0000000-0000-4000-8000-${String(seq).padStart(12, "0")}`,
      complaint_code: code,
      complaint_type: body.complaint_type,
      case_code: window.caseCode,
      title: body.title,
      status: "submitted",
      receipt_no: `BN-${code}`,
      submitted_at: now.toISOString(),
      due_at: due.toISOString(),
      assigned_unit: null,
      responses: [],
      version: 1,
      appeal_deadline_at: window.deadline,
      filed_after_deadline: window.late,
    };
    sent.unshift(created);
    return HttpResponse.json({ data: created }, { status: 201 });
  }),
  // GET /complaints: văn bản vừa gửi trong phiên giả lập đứng trước danh sách mẫu.
  http.get(`${BASE}/complaints`, async () => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const rows = [...sent, ...MOCK_COMPLAINTS];
    return json({ data: rows, meta: { page: 1, page_size: 20, total_items: rows.length, total_pages: 1 } });
  }),
];

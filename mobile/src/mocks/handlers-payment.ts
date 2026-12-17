// Handler MSW cho C-11 (task T3.3): phí, đơn nộp, lần nộp, tiền đặt cọc, biên lai. Dựng theo
// contracts/openapi/transaction-service.openapi.yaml; transaction-service chưa hiện thực (T3.2).
// DỮ LIỆU GIẢ LẬP: số tiền, số tài khoản, mã đơn không phải số liệu thật của Kho bạc hay cơ quan thuế.
import { http, HttpResponse } from "msw";
import type { components as Tx } from "@/api/generated/transaction-service";
import { CITIZEN_CASES, MOCK_FEES } from "./fixtures-citizen";
import { BASE, envelope, isEmpty, json, scenarioResponse } from "./respond";
import { isMockFeesNotice, isMockGatewayDown } from "./scenario";
import { PAYMENT_RETURN_PREFIX } from "@/lib/deepLink";
import { WEB_PORTAL_URL } from "@/lib/env";

/** Payment:AllowedReturnUrlPrefixes giả lập (docs/04 QT-F28): cổng web <origin>/ho-so/ và ứng dụng <lược đồ ứng dụng>://ho-so/. */
const ALLOWED_RETURN_PREFIXES: readonly string[] = [`${WEB_PORTAL_URL}/ho-so/`, PAYMENT_RETURN_PREFIX];

export function isAllowedReturnUrl(url: string): boolean {
  return url.length <= 512 && !/[\u0000-\u001f\u007f]/.test(url) && ALLOWED_RETURN_PREFIXES.some((p) => url.startsWith(p));
}

type PaymentOrder = Tx["schemas"]["PaymentOrder"];
type PaymentMethod = Tx["schemas"]["PaymentMethod"];
type EscrowDeposit = Tx["schemas"]["EscrowDeposit"];
type Receipt = Tx["schemas"]["Receipt"];

const BENEFICIARY = "Kho bạc Nhà nước (giả lập)";
const ACCOUNT = "0000.0000.GIA-LAP";

const orders = new Map<string, PaymentOrder>();
let orderSeq = 0;

function caseById(id: string) {
  return CITIZEN_CASES.find((c) => c.id === id) ?? null;
}

/**
 * Hồ sơ đã hoàn tất: khoản của bạn đã nộp đủ, một khoản 0 đồng ghi `waived` theo thông báo (BR-092). C-11 không hiện khung
 * chọn cách nộp (V3 G-13). Số tiền, số biên lai giả lập.
 */
function completedFees(caseCode: string): Tx["schemas"]["CaseFees"] {
  return {
    case_code: caseCode,
    tax_notice: { tax_notice_no: "GL-TB-0005", determined_at: "2026-09-15T09:00:00+07:00", determined_by: "tax_office" },
    due_at: "2026-09-30T23:59:59+07:00",
    items: [
      { id: "6f0e0000-0000-4000-8000-0000000005f1", fee_type: "personal_income_tax", payer_party_id: "6f0e0000-0000-4000-8000-0000000000a1", is_mine: true, payer_name: "Nguyễn Văn A", name: "Thuế thu nhập cá nhân", rate_desc: null, amount_vnd: 84_000_000, payer_role: "transferor", status: "paid", paid_at: "2026-09-22T15:00:00+07:00", receipt_no: "GL-BL-0002" },
      { id: "6f0e0000-0000-4000-8000-0000000005f2", fee_type: "appraisal_fee", payer_party_id: "6f0e0000-0000-4000-8000-0000000000a1", is_mine: true, payer_name: "Nguyễn Văn A", name: "Phí thẩm định hồ sơ", rate_desc: null, amount_vnd: 0, payer_role: "transferor", status: "waived" },
      { id: "6f0e0000-0000-4000-8000-0000000005f3", fee_type: "registration_fee", payer_party_id: "6f0e0000-0000-4000-8000-0000000000a2", is_mine: false, payer_name: "Trần Thị B (giả lập)", name: "Lệ phí trước bạ", rate_desc: null, amount_vnd: 21_000_000, payer_role: "transferee", status: "paid", paid_at: "2026-09-23T10:00:00+07:00", receipt_no: "GL-BL-0003" },
    ],
    totals: { my_payable_vnd: 0, my_paid_vnd: 84_000_000, other_party_payable_vnd: 0, all_parties_total_vnd: 105_000_000 },
    notice: "Số tiền theo thông báo nghĩa vụ tài chính giả lập của cơ quan thuế (dữ liệu giả lập).",
  };
}

function mockFees(caseCode: string, state?: Tx["schemas"]["CaseState"]): Tx["schemas"]["CaseFees"] {
  if (state === "completed") return completedFees(caseCode);
  if (!isMockFeesNotice()) return { ...MOCK_FEES, case_code: caseCode };
  return {
    ...MOCK_FEES,
    case_code: caseCode,
    tax_notice: { tax_notice_no: "GL-TB-0001", determined_at: "2026-12-06T09:00:00+07:00", determined_by: "tax_office" },
    due_at: "2026-12-24T23:59:59+07:00",
    notice: "Số tiền theo thông báo nghĩa vụ tài chính giả lập của cơ quan thuế (dữ liệu giả lập).",
  };
}

export const MOCK_ESCROW: EscrowDeposit = {
  id: "6f0e0000-0000-4000-8000-0000000000e1",
  case_id: "3e9c7f4b-0000-4000-8000-000000000001",
  case_code: "GL-HS-0001",
  amount_vnd: 200_000_000,
  depositor_name: "Trần Thị B (giả lập)",
  deposited_at: "2026-12-05T10:00:00+07:00",
  hold_until: "2027-01-04T23:59:59+07:00",
  status: "holding",
  treasury_account_masked: "•••• 0001",
  movements: [],
  version: 1,
};

export const MOCK_RECEIPTS: readonly Receipt[] = [
  {
    id: "6f0e0000-0000-4000-8000-0000000000b1",
    receipt_no: "GL-BL-0001",
    amount_vnd: 500_000,
    method: "online_gateway",
    settled_at: "2026-12-01T09:10:00+07:00",
    case_code: "GL-HS-0001",
    fee_types: ["appraisal_fee"],
    has_document: true,
  },
  {
    id: "6f0e0000-0000-4000-8000-0000000000b2",
    receipt_no: "GL-BL-0002",
    amount_vnd: 84_000_000,
    method: "bank_transfer",
    settled_at: "2026-09-22T15:00:00+07:00",
    case_code: "GL-HS-0005",
    fee_types: ["personal_income_tax"],
    has_document: false,
  },
];

export const paymentHandlers = [
  http.get(`${BASE}/cases/:id/fees`, async ({ params }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const c = caseById(String(params.id));
    // Hồ sơ nháp tạo trong phiên giả lập: để handler cổng công dân (T2.8) trả lời.
    if (!c) return undefined;
    const fees = mockFees(c.case_code ?? "", c.state);
    return json({ data: isEmpty() ? { ...fees, items: [] } : fees });
  }),

  http.post(`${BASE}/payment-orders`, async ({ request }) => {
    if (!request.headers.get("Idempotency-Key")) return envelope(400, "VALIDATION_FAILED", "Thiếu Idempotency-Key.");
    const body = (await request.json()) as { case_id: string; fee_item_ids: string[]; method: PaymentMethod };
    const c = caseById(body.case_id);
    if (!c) return envelope(404, "NOT_FOUND", "Không tìm thấy hồ sơ.");
    if (!isMockFeesNotice()) return envelope(422, "UNPROCESSABLE", "Chưa có thông báo nghĩa vụ tài chính, chưa nộp được.");
    const items = (MOCK_FEES.items ?? []).filter((i) => i.id && body.fee_item_ids.includes(i.id));
    if (items.length !== body.fee_item_ids.length || items.some((i) => i.status !== "unpaid")) {
      return envelope(422, "UNPROCESSABLE", "Có khoản không còn ở trạng thái chưa nộp.");
    }
    if (items.some((i) => i.is_mine === false)) return envelope(422, "UNPROCESSABLE", "Có khoản thuộc bên kia, bạn không nộp thay được.");
    orderSeq += 1;
    const order: PaymentOrder = {
      id: `6f0e0000-0000-4000-8000-0000000001${String(orderSeq).padStart(2, "0")}`,
      case_id: body.case_id,
      order_code: `GL-DN-${String(orderSeq).padStart(4, "0")}`,
      method: body.method,
      status: "created",
      total_amount_vnd: items.reduce((s, i) => s + (i.amount_vnd ?? 0), 0),
      beneficiary_name: BENEFICIARY,
      beneficiary_account: ACCOUNT,
      transfer_memo: body.method === "bank_transfer" ? `${c.case_code} GL-DN-${String(orderSeq).padStart(4, "0")}` : null,
      expires_at: "2026-12-24T23:59:59+07:00",
      gateway_redirect_url: null,
      paid_at: null,
      version: 1,
    };
    orders.set(order.id as string, order);
    return HttpResponse.json({ data: order }, { status: 201 });
  }),

  http.get(`${BASE}/payment-orders/:id`, async ({ params }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const o = orders.get(String(params.id));
    return o ? json({ data: o }) : envelope(404, "NOT_FOUND", "Không tìm thấy đơn nộp.");
  }),

  http.post(`${BASE}/payment-orders/:id/transactions`, async ({ params, request }) => {
    const o = orders.get(String(params.id));
    if (!o) return envelope(404, "NOT_FOUND", "Không tìm thấy đơn nộp.");
    if (isMockGatewayDown()) return envelope(502, "INTEGRATION_UNAVAILABLE", "Cổng thanh toán đang không phản hồi.");
    const body = (await request.json()) as { channel_name: string; return_url?: string };
    // QT-F28: return_url phải bắt đầu bằng một tiền tố trong Payment:AllowedReturnUrlPrefixes (giả lập: cổng web và ứng dụng).
    if (body.return_url !== undefined && !isAllowedReturnUrl(body.return_url)) {
      return envelope(400, "VALIDATION_FAILED", "Dữ liệu gửi lên không hợp lệ.", [{ field: "return_url", issue: "not_allowed" }]);
    }
    const pending: PaymentOrder = { ...o, status: "pending" };
    orders.set(o.id as string, pending);
    // Giả lập không chuyển sang cổng thật: gateway_redirect_url null, lần nộp ở trạng thái chờ xác nhận.
    return HttpResponse.json(
      {
        data: {
          id: "6f0e0000-0000-4000-8000-0000000002a1",
          payment_order_id: o.id,
          method: "online_gateway",
          channel_name: body.channel_name,
          amount_vnd: o.total_amount_vnd,
          status: "pending",
          initiated_at: new Date().toISOString(),
          gateway_redirect_url: null,
          version: 1,
        },
      },
      { status: 201 },
    );
  }),

  http.get(`${BASE}/cases/:id/escrow`, async ({ params }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    if (String(params.id) !== MOCK_ESCROW.case_id || isEmpty()) return envelope(404, "NOT_FOUND", "Hồ sơ chưa có khoản đặt cọc.");
    return json({ data: MOCK_ESCROW });
  }),

  http.get(`${BASE}/me/receipts`, async () => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const rows = isEmpty() ? [] : MOCK_RECEIPTS;
    return json({ data: rows, meta: { page: 1, page_size: 10, total_items: rows.length, total_pages: rows.length ? 1 : 0 } });
  }),

  http.get(`${BASE}/me/receipts/:id/download`, async ({ params }) => {
    const rc = MOCK_RECEIPTS.find((x) => x.id === params.id);
    if (!rc?.has_document) return envelope(404, "NOT_FOUND", "Biên lai chưa có tệp.");
    return json({
      data: { download_url: `/gia-lap/bien-lai-${rc.receipt_no}.pdf`, expires_at: new Date(Date.now() + 300_000).toISOString(), file_name: `${rc.receipt_no}.pdf` },
    });
  }),
];

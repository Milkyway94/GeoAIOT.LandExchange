// Handler MSW cho POST /admin/exports (reporting-service, Mốc 4 chưa hiện thực), dựng theo
// contracts/openapi/reporting-service.openapi.yaml. Task T3.3b dùng hai mã integration_call_log, treasury_reconciliation
// (reporting V004, T3.C1). DỮ LIỆU GIẢ LẬP.
import { HttpResponse, http } from "msw";
import { ROLE_PERMISSIONS } from "./fixtures-admin";
import { BASE, envelope } from "./respond";
import { getMockOfficerRole } from "./scenario";

const REPORT_CODES = [
  "case_volume", "case_by_admin_unit", "case_by_type", "article55_pass_rate", "revenue_by_fee_type", "escrow_balance",
  "audit_trail", "case_list", "integration_call_log", "treasury_reconciliation",
] as const;

/** Quyền nguồn theo report_code (QT-F13, QT-IL7); thiếu thì 403. */
const SOURCE_PERMISSION: Partial<Record<(typeof REPORT_CODES)[number], string>> = {
  integration_call_log: "integration.log.export",
  treasury_reconciliation: "treasury.reconcile.read",
  case_list: "case.list",
};

let seq = 0;

export const exportHandlers = [
  http.post(`${BASE}/admin/exports`, async ({ request }) => {
    const perms = ROLE_PERMISSIONS[getMockOfficerRole()];
    const body = (await request.json()) as { report_code?: string; format?: string; filters?: unknown; purpose?: string | null };
    const code = REPORT_CODES.find((c) => c === body.report_code);
    if (!code || !["xlsx", "pdf", "csv"].includes(body.format ?? "")) return envelope(400, "VALIDATION_FAILED", "report_code hoặc format không hợp lệ.");
    const need = SOURCE_PERMISSION[code];
    if ((need && !perms.includes(need)) || !(perms.includes("export.small") || perms.includes("export.large"))) {
      return envelope(403, "PERMISSION_DENIED", "Tài khoản không có quyền kết xuất báo cáo này.");
    }
    seq += 1;
    // Nhật ký gọi kết nối đi luồng này khi đã vượt ngưỡng (QT-IL7) nên luôn chờ phê duyệt.
    const status = code === "integration_call_log" ? "pending_approval" : "approved";
    return HttpResponse.json(
      {
        data: {
          id: `6f0e0000-0000-4000-8000-0000000007${String(seq).padStart(2, "0")}`,
          export_code: `GL-KX-${String(seq).padStart(4, "0")}`,
          status,
          estimated_record_count: code === "integration_call_log" ? 1_200 : 5,
          includes_personal_data: code === "treasury_reconciliation",
        },
      },
      { status: 201 },
    );
  }),
];

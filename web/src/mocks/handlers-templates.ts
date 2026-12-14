// Handler MSW cho xem thử bản nháp mẫu thông báo (notification-service):
// POST /admin/templates/{code}/drafts/{draft_id}/preview. Thiếu giá trị placeholder trả 400 VALIDATION_FAILED,
// mỗi placeholder thiếu một phần tử details (field = sample_data.<placeholder>), theo task T2.C5.
import { http, HttpResponse } from "msw";
import { ROLE_PERMISSIONS } from "./fixtures-admin";
import { BASE, envelope } from "./respond";
import { getMockOfficerRole } from "./scenario";

/** Bản nháp giả lập: nội dung mẫu là DỮ LIỆU GIẢ LẬP. */
export const MOCK_TEMPLATE_DRAFT = {
  code: "case_rejected",
  draft_id: "6f3e0000-0000-4000-8000-000000000001",
  title: "Hồ sơ {{case_code}} không được chấp thuận",
  body: "Hồ sơ {{case_code}} bị từ chối. Lý do: {{reject_reason}}. Căn cứ: {{legal_basis}}.",
  placeholders: ["case_code", "reject_reason", "legal_basis"],
} as const;

function render(text: string, data: Readonly<Record<string, unknown>>): string {
  return text.replace(/\{\{(\w+)\}\}/g, (_, k: string) => String(data[k] ?? ""));
}

export const templateHandlers = [
  http.post(`${BASE}/admin/templates/:code/drafts/:draftId/preview`, async ({ params, request }) => {
    const perms = ROLE_PERMISSIONS[getMockOfficerRole()];
    if (!perms.includes("template.read")) return envelope(403, "PERMISSION_DENIED", "Tài khoản không có quyền thực hiện thao tác này.");
    const d = MOCK_TEMPLATE_DRAFT;
    if (params.code !== d.code || params.draftId !== d.draft_id) return envelope(404, "NOT_FOUND", "Không tìm thấy bản nháp.");
    const body = (await request.json().catch(() => ({}))) as { sample_data?: Record<string, unknown>; channel?: string };
    const data = body.sample_data ?? {};
    const missing = d.placeholders.filter((p) => data[p] === undefined || data[p] === null || data[p] === "");
    if (missing.length > 0) {
      return envelope(
        400,
        "VALIDATION_FAILED",
        "Dữ liệu đầu vào không hợp lệ.",
        missing.map((p) => ({ field: `sample_data.${p}`, issue: "Thiếu giá trị cho biến thay thế này." })),
      );
    }
    return HttpResponse.json(
      { data: { channel: body.channel ?? "in_app", title: render(d.title, data), body: render(d.body, data), missing_placeholders: [] } },
      { status: 201 },
    );
  }),
];

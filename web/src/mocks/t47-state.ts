// Trạng thái bộ nhớ của handler MSW T4.7 (dữ liệu giả lập). Xoá bằng resetT47State giữa các bài kiểm thử.
import { ROLE_PERMISSIONS } from "./fixtures-admin";
import {
  mockAdminComplaints,
  mockAdminNews,
  mockDocTemplates,
  mockLegalHolds,
  mockNotifyTemplates,
  mockPeriodicReports,
  mockPrivacyRequests,
  mockRetentionPolicies,
  mockSettings,
} from "./fixtures-t47";
import { envelope, scenarioResponse } from "./respond";
import { getMockOfficerRole } from "./scenario";

function fresh() {
  return {
    settings: mockSettings(),
    periodic: mockPeriodicReports(),
    news: mockAdminNews(),
    docTemplates: mockDocTemplates(),
    notifyTemplates: mockNotifyTemplates(),
    policies: mockRetentionPolicies(),
    holds: mockLegalHolds(),
    privacy: mockPrivacyRequests(),
    complaints: mockAdminComplaints(),
    citizenComplaints: [] as ReturnType<typeof mockAdminComplaints>,
  };
}

export let t47 = fresh();

export function resetT47State(): void {
  t47 = fresh();
}

export function hasPerm(permission: string): boolean {
  return ROLE_PERMISSIONS[getMockOfficerRole()].includes(permission);
}

export function denied(): Response {
  return envelope(403, "PERMISSION_DENIED", "Tài khoản không có quyền thực hiện thao tác này.");
}

/** Kịch bản ?msw= trước, rồi kiểm một trong các mã quyền. */
export async function guardAny(...permissions: string[]): Promise<Response | null> {
  const r = await scenarioResponse(true);
  if (r) return r;
  return permissions.some(hasPerm) ? null : denied();
}

export function paged<T>(rows: readonly T[], url: string) {
  const p = new URL(url).searchParams;
  const size = Number(p.get("page_size") ?? "20") || 20;
  const page = Number(p.get("page") ?? "1") || 1;
  const data = rows.slice((page - 1) * size, page * size);
  return { data, meta: { page, page_size: size, total_items: rows.length, total_pages: Math.max(1, Math.ceil(rows.length / size)) } };
}

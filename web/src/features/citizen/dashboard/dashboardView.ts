// Việc cần làm có hạn của công dân (docs/07 C-07): gộp ba nguồn — hồ sơ cần thao tác, hạn trả lời khiếu nại,
// hạn 72 giờ của yêu cầu chủ thể dữ liệu. Hàm thuần, có kiểm thử đơn vị.
import type { components as Identity } from "@/api/generated/identity-service";
import type { components as Transaction } from "@/api/generated/transaction-service";

type CaseRow = Transaction["schemas"]["CitizenCaseSummary"];
type Complaint = Transaction["schemas"]["Complaint"];
type PrivacyRequest = Identity["schemas"]["PrivacyRequest"];

export interface TodoItem {
  key: string;
  kind: "case" | "complaint" | "privacy";
  title: string;
  detail: string;
  dueAt: string | null;
  href: string;
}

const OPEN_COMPLAINT: readonly NonNullable<Complaint["status"]>[] = ["submitted", "processing"];
const OPEN_PRIVACY: readonly NonNullable<PrivacyRequest["status"]>[] = ["submitted", "assigned", "processing", "overdue"];

function byDue(a: TodoItem, b: TodoItem): number {
  const da = a.dueAt ? Date.parse(a.dueAt) : Number.POSITIVE_INFINITY;
  const db = b.dueAt ? Date.parse(b.dueAt) : Number.POSITIVE_INFINITY;
  return da - db;
}

export function buildTodos(
  cases: readonly CaseRow[],
  complaints: readonly Complaint[],
  privacy: readonly PrivacyRequest[],
): TodoItem[] {
  const fromCases: TodoItem[] = cases
    .filter((c) => c.citizen_action_required)
    .map((c) => ({
      key: `case-${c.id ?? c.case_code}`,
      kind: "case",
      title: c.citizen_action_label ?? "Hồ sơ cần bạn thao tác",
      detail: `Hồ sơ ${c.case_code ?? ""}`,
      dueAt: c.action_due_at ?? null,
      href: `/ho-so/${encodeURIComponent(c.case_code ?? "")}`,
    }));
  const fromComplaints: TodoItem[] = complaints
    .filter((c) => c.status !== undefined && OPEN_COMPLAINT.includes(c.status))
    .map((c) => ({
      key: `kn-${c.id ?? c.complaint_code}`,
      kind: "complaint",
      title: "Chờ cơ quan trả lời phản ánh, khiếu nại",
      detail: `${c.complaint_code ?? ""} — ${c.title ?? ""}`,
      dueAt: c.due_at ?? null,
      href: "/phan-anh",
    }));
  const fromPrivacy: TodoItem[] = privacy
    .filter((p) => p.status !== undefined && OPEN_PRIVACY.includes(p.status))
    .map((p) => ({
      key: `yc-${p.id ?? p.request_code}`,
      kind: "privacy",
      title: "Yêu cầu về dữ liệu cá nhân — hạn trả lời 72 giờ",
      detail: p.request_code ?? "",
      dueAt: p.due_at ?? null,
      href: "/tai-khoan#du-lieu",
    }));
  return [...fromCases, ...fromComplaints, ...fromPrivacy].sort(byDue);
}

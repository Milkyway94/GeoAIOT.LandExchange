// Bộ lọc A-02 giữ trên URL (chia sẻ được, quay lại được) và ánh xạ sang tham số GET /admin/cases.
import type { CaseState, CaseType } from "@/design";
import { CASE_TYPES, type RiskFlagCode } from "../common/labels";

export type CaseTab = "all" | "sla" | "supplement" | "suspended" | "risk" | "unassigned";

export const CASE_TABS: readonly { key: CaseTab; label: string; facet: keyof Facets | "total" }[] = [
  { key: "all", label: "Tất cả", facet: "total" },
  { key: "sla", label: "Quá hạn SLA", facet: "sla_breached" },
  { key: "supplement", label: "Chờ bổ sung", facet: "awaiting_supplement" },
  // Artboard ghi "Có tranh chấp"; hợp đồng chỉ có facet suspended (tranh chấp hoặc ngăn chặn) — xem báo cáo.
  { key: "suspended", label: "Tạm dừng", facet: "suspended" },
  { key: "risk", label: "Giá bất thường", facet: "has_risk_flag" },
  { key: "unassigned", label: "Chưa phân công", facet: "unassigned" },
];

export interface Facets {
  by_state?: Record<string, number>;
  sla_breached?: number;
  awaiting_supplement?: number;
  suspended?: number;
  has_risk_flag?: number;
  unassigned?: number;
}

export interface CaseFilters {
  tab: CaseTab;
  step: number | null;
  unit: string;
  caseType: CaseType | "";
  q: string;
  page: number;
}

export const PAGE_SIZE = 20;

export function readFilters(p: URLSearchParams): CaseFilters {
  const tab = CASE_TABS.find((t) => t.key === p.get("nhom"))?.key ?? "all";
  const stepRaw = Number(p.get("buoc"));
  const ct = p.get("loai") ?? "";
  const page = Number(p.get("trang"));
  return {
    tab,
    step: Number.isInteger(stepRaw) && stepRaw >= 1 && stepRaw <= 8 ? stepRaw : null,
    unit: p.get("dia_ban") ?? "",
    caseType: (CASE_TYPES as readonly string[]).includes(ct) ? (ct as CaseType) : "",
    q: p.get("q") ?? "",
    page: Number.isInteger(page) && page > 1 ? page : 1,
  };
}

export function writeFilters(f: CaseFilters): string {
  const p = new URLSearchParams();
  if (f.tab !== "all") p.set("nhom", f.tab);
  if (f.step) p.set("buoc", String(f.step));
  if (f.unit) p.set("dia_ban", f.unit);
  if (f.caseType) p.set("loai", f.caseType);
  if (f.q) p.set("q", f.q);
  if (f.page > 1) p.set("trang", String(f.page));
  const s = p.toString();
  return s ? `?${s}` : "";
}

export interface ApiCaseQuery {
  page: number;
  page_size: number;
  sort: string;
  step_no?: number[];
  admin_unit_code?: string[];
  case_type?: CaseType[];
  q?: string;
  sla_breached?: boolean;
  state?: CaseState[];
  has_risk_flag?: RiskFlagCode[];
  officer_id?: string;
}

/** Ánh xạ bộ lọc giao diện sang tham số của GET /admin/cases. Phạm vi dữ liệu do máy chủ giao thêm (QT-AC1). */
export function toApiQuery(f: CaseFilters): ApiCaseQuery {
  const q: ApiCaseQuery = { page: f.page, page_size: PAGE_SIZE, sort: "-submitted_at" };
  if (f.step) q.step_no = [f.step];
  if (f.unit) q.admin_unit_code = [f.unit];
  if (f.caseType) q.case_type = [f.caseType];
  if (f.q.trim()) q.q = f.q.trim();
  if (f.tab === "sla") q.sla_breached = true;
  if (f.tab === "supplement") q.state = ["awaiting_supplement"];
  if (f.tab === "suspended") q.state = ["suspended"];
  if (f.tab === "risk") q.has_risk_flag = ["low_price"];
  if (f.tab === "unassigned") q.officer_id = "unassigned";
  return q;
}

/** Số hồ sơ theo bước 1..8 từ facets.by_state (QT-AC2). Bước 2 gồm đã gửi và đã tiếp nhận. */
const STATE_STEP: Readonly<Partial<Record<CaseState, number>>> = {
  draft: 1,
  submitted: 2,
  received: 2,
  verifying: 3,
  pending_leader_approval: 3,
  published: 4,
  deposit_held: 5,
  contract_signing: 6,
  registering: 7,
  completed: 8,
};

export function stepCounts(byState: Record<string, number> | undefined): (number | null)[] {
  if (!byState) return Array.from({ length: 8 }, () => null);
  const counts = Array.from({ length: 8 }, () => 0);
  for (const [state, n] of Object.entries(byState)) {
    const step = STATE_STEP[state as CaseState];
    if (step) counts[step - 1] = (counts[step - 1] ?? 0) + n;
  }
  return counts;
}

/** Mô tả bộ lọc đang áp, dùng ở trạng thái rỗng (docs/07 A-02). */
export function activeFilterText(f: CaseFilters, unitName: (code: string) => string | undefined, typeLabel: (t: CaseType) => string): string[] {
  const out: string[] = [];
  const tab = CASE_TABS.find((t) => t.key === f.tab);
  if (tab && f.tab !== "all") out.push(tab.label);
  if (f.step) out.push(`Bước ${f.step}`);
  if (f.unit) out.push(unitName(f.unit) ?? f.unit);
  if (f.caseType) out.push(typeLabel(f.caseType));
  if (f.q) out.push(`“${f.q}”`);
  return out;
}

// Đọc phòng thủ các phản hồi mà hợp đồng contracts/openapi chỉ khai `data: type: object` (chưa có lược đồ).
// Tên trường dưới đây là ĐỀ XUẤT của task T2.9, lấy theo tên cột trong db/ và mô tả docs/04; mỗi nhóm
// mang một mã CẦN CHỐT và được liệt kê ở báo cáo mục "Cần sửa hợp đồng". Trường thiếu hoặc sai kiểu
// thì trả null để giao diện hiển thị dấu gạch, không tự điền số.

type Obj = Record<string, unknown>;

function obj(v: unknown): Obj | null {
  return typeof v === "object" && v !== null && !Array.isArray(v) ? (v as Obj) : null;
}
function arr(v: unknown): unknown[] {
  return Array.isArray(v) ? v : [];
}
function num(v: unknown): number | null {
  return typeof v === "number" && Number.isFinite(v) ? v : null;
}
function text(v: unknown): string | null {
  return typeof v === "string" && v !== "" ? v : null;
}

// ---- GET /admin/workload — CẦN CHỐT: T2.9-WORKLOAD-SCHEMA -----------------------------------------
export interface WorkloadRow {
  officerId: string | null;
  officerName: string;
  openCount: number | null;
  breachedCount: number | null;
  avgDays: number | null;
}

export function parseWorkload(data: unknown): WorkloadRow[] {
  const d = obj(data);
  return arr(d?.officers).flatMap((raw) => {
    const r = obj(raw);
    const officer = obj(r?.officer);
    const name = text(officer?.full_name);
    if (!r || !name) return [];
    return [
      {
        officerId: text(officer?.id),
        officerName: name,
        openCount: num(r.open_case_count),
        breachedCount: num(r.breached_case_count),
        avgDays: num(r.avg_processing_days),
      },
    ];
  });
}

// ---- GET /admin/reports/processing-time — CẦN CHỐT: T2.9-PROCESSING-TIME-SCHEMA --------------------
export interface StepTimeRow {
  stepNo: number;
  avgDays: number | null;
  limitDays: number | null;
}

export function parseProcessingTime(data: unknown): StepTimeRow[] {
  return arr(obj(data)?.steps).flatMap((raw) => {
    const r = obj(raw);
    const stepNo = num(r?.step_no);
    if (!r || stepNo === null || stepNo < 1 || stepNo > 8) return [];
    return [{ stepNo, avgDays: num(r.avg_days), limitDays: num(r.limit_days) }];
  });
}

// ---- GET /admin/users — CẦN CHỐT: T2.9-USER-SCHEMA ------------------------------------------------
export interface UserRow {
  id: string;
  kind: "officer" | "citizen";
  fullName: string;
  username: string | null;
  roles: string[];
  unitName: string | null;
  accountStatus: string | null;
  lastLoginAt: string | null;
}

export function parseUsers(items: readonly unknown[] | undefined): UserRow[] {
  return (items ?? []).flatMap((raw) => {
    const r = obj(raw);
    const id = text(r?.id);
    const fullName = text(r?.full_name);
    if (!r || !id || !fullName) return [];
    return [
      {
        id,
        kind: r.user_kind === "citizen" ? ("citizen" as const) : ("officer" as const),
        fullName,
        username: text(r.username),
        roles: arr(r.roles).filter((x): x is string => typeof x === "string"),
        unitName: text(r.unit_name),
        accountStatus: text(r.account_status),
        lastLoginAt: text(r.last_login_at),
      },
    ];
  });
}

// ---- GET /admin/roles — CẦN CHỐT: T2.9-ROLE-SCHEMA ------------------------------------------------
export interface RoleRow {
  code: string;
  name: string;
  permissions: string[];
  scopeKind: string | null;
  canViewCaseContent: boolean | null;
}

export function parseRoles(items: readonly unknown[] | undefined): RoleRow[] {
  return (items ?? []).flatMap((raw) => {
    const r = obj(raw);
    const code = text(r?.code);
    if (!r || !code) return [];
    return [
      {
        code,
        name: text(r.name) ?? code,
        permissions: arr(r.permissions).filter((x): x is string => typeof x === "string"),
        scopeKind: text(r.default_scope_kind),
        canViewCaseContent: typeof r.can_view_case_content === "boolean" ? r.can_view_case_content : null,
      },
    ];
  });
}

// ---- GET /admin/audit-logs/security-alerts — CẦN CHỐT: T2.9-SECURITY-ALERT-SCHEMA -----------------
export interface SecurityAlert {
  id: string;
  title: string;
  detail: string | null;
  severity: "info" | "warning" | "critical";
  occurredAt: string | null;
}

export function parseSecurityAlerts(data: unknown): SecurityAlert[] {
  return arr(obj(data)?.alerts).flatMap((raw) => {
    const r = obj(raw);
    const id = text(r?.id);
    const title = text(r?.title);
    if (!r || !id || !title) return [];
    const sev = r.severity === "critical" || r.severity === "info" ? r.severity : "warning";
    return [{ id, title, detail: text(r.detail), severity: sev, occurredAt: text(r.occurred_at) }];
  });
}

// ---- GET /admin/parcels/address-resolution — CẦN CHỐT: T2.9-ADDRESS-RESOLUTION-SCHEMA --------------
export interface AddressExample {
  legacyName: string;
  candidates: string[];
  parcelCount: number | null;
  note: string | null;
}

export interface AddressResolutionSummary {
  autoMatched: number | null;
  needsManual: number | null;
  unresolved: number | null;
  examples: AddressExample[];
}

export function parseAddressResolution(data: unknown): AddressResolutionSummary {
  const d = obj(data);
  return {
    autoMatched: num(d?.auto_matched_count),
    needsManual: num(d?.needs_manual_count),
    unresolved: num(d?.unresolved_count),
    examples: arr(d?.examples).flatMap((raw) => {
      const r = obj(raw);
      const legacyName = text(r?.legacy_name);
      if (!r || !legacyName) return [];
      return [
        {
          legacyName,
          candidates: arr(r.candidate_names).filter((x): x is string => typeof x === "string"),
          parcelCount: num(r.parcel_count),
          note: text(r.note),
        },
      ];
    }),
  };
}

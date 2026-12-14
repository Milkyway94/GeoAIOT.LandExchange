// Nhãn người thực hiện trên nhật ký kiểm toán (A-01 "Hoạt động gần đây", A-10). V2 lần 5, G-ACTOR-LABEL:
// blockchain-service trả actor_label dạng "officer:<uuid>" khi chưa tra được họ tên. Không hiện mã định danh thô:
// thay bằng vai trò (actor_role_code) hoặc loại người thực hiện (actor_kind). Họ tên thật phải do service điền
// (OfficerRef qua AccessService.BatchGetOfficerNames) — ghi ở mục "Cần sửa hợp đồng" của báo cáo T3.3.
import { OFFICER_ROLE_LABEL, type OfficerRole } from "@/layout/routes";

const RAW_ACTOR = /^(officer|citizen|system|user)\s*:\s*[0-9a-f-]{8,}$/i;
const UUID_ONLY = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

const KIND_LABEL: Readonly<Record<string, string>> = {
  officer: "Cán bộ",
  citizen: "Công dân",
  system: "Hệ thống",
  unknown: "Không xác định",
};

export interface ActorFields {
  actor_label?: string | null;
  actor_kind?: string | null;
  actor_role_code?: string | null;
}

/** true khi nhãn chỉ là mã định danh (officer:<uuid>, uuid trần), không phải họ tên. */
export function isRawActorLabel(label: string | null | undefined): boolean {
  if (!label) return false;
  const s = label.trim();
  return RAW_ACTOR.test(s) || UUID_ONLY.test(s);
}

export function actorDisplay(e: ActorFields): string {
  if (e.actor_label && !isRawActorLabel(e.actor_label)) return e.actor_label;
  const role = e.actor_role_code && e.actor_role_code in OFFICER_ROLE_LABEL ? OFFICER_ROLE_LABEL[e.actor_role_code as OfficerRole] : null;
  if (role) return role;
  const kind = e.actor_kind ?? (e.actor_label?.split(":")[0]?.toLowerCase() || null);
  return (kind && KIND_LABEL[kind]) || (e.actor_label ? "Không xác định" : "Hệ thống");
}

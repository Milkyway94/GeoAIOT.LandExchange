// Bộ lọc nhật ký kiểm toán A-10 (GET /admin/audit-logs, task T2.C5): target_label, actor_kind, client_ip.
// client_ip là địa chỉ IPv4/IPv6 hoặc dải CIDR; kiểm dạng phía client trước khi gửi.
import type { components as Bc } from "@/api/generated/blockchain-service";

export type ActorKind = NonNullable<Bc["schemas"]["AuditLogEntry"]["actor_kind"]>;

/** Đúng bốn giá trị của tham số actor_kind trong contracts/openapi/blockchain-service.openapi.yaml. */
export const ACTOR_KIND_LABEL: Readonly<Record<ActorKind, string>> = {
  officer: "Cán bộ",
  citizen: "Công dân",
  system: "Hệ thống",
  unknown: "Không xác định",
};

export const ACTOR_KINDS = Object.keys(ACTOR_KIND_LABEL) as ActorKind[];

export function isActorKind(v: string): v is ActorKind {
  return (ACTOR_KINDS as string[]).includes(v);
}

const IPV4_OCTET = "(25[0-5]|2[0-4]\\d|1\\d\\d|[1-9]?\\d)";
const IPV4 = new RegExp(`^${IPV4_OCTET}(\\.${IPV4_OCTET}){3}$`);
const HEX_GROUP = /^[0-9a-f]{1,4}$/i;

function isIpv4(s: string): boolean {
  return IPV4.test(s);
}

/** IPv6 dạng đầy đủ, rút gọn "::" và dạng nhúng IPv4 ở cuối (::ffff:10.0.0.1). */
function isIpv6(s: string): boolean {
  if (!s.includes(":")) return false;
  const halves = s.split("::");
  if (halves.length > 2) return false;
  const groupsOf = (part: string): string[] => (part === "" ? [] : part.split(":"));
  const head = groupsOf(halves[0] ?? "");
  const tail = halves.length === 2 ? groupsOf(halves[1] ?? "") : [];
  const all = [...head, ...tail];
  let width = 0;
  for (let i = 0; i < all.length; i += 1) {
    const g = all[i] ?? "";
    const last = i === all.length - 1;
    if (last && g.includes(".")) {
      if (!isIpv4(g)) return false;
      width += 2;
    } else if (HEX_GROUP.test(g)) {
      width += 1;
    } else {
      return false;
    }
  }
  return halves.length === 2 ? width < 8 : width === 8;
}

/** Địa chỉ IP hoặc dải CIDR hợp lệ; tiền tố tối đa 32 với IPv4, 128 với IPv6. */
export function isIpOrCidr(raw: string): boolean {
  const s = raw.trim();
  if (s.length < 2) return false;
  const [addr = "", prefix, extra] = s.split("/");
  if (extra !== undefined) return false;
  const v4 = isIpv4(addr);
  const v6 = !v4 && isIpv6(addr);
  if (!v4 && !v6) return false;
  if (prefix === undefined) return true;
  if (!/^\d{1,3}$/.test(prefix)) return false;
  return Number(prefix) <= (v4 ? 32 : 128);
}

/** Câu lỗi tại ô IP; null khi trống hoặc hợp lệ. */
export function clientIpError(raw: string): string | null {
  if (!raw.trim()) return null;
  return isIpOrCidr(raw) ? null : "Nhập địa chỉ IP (ví dụ 10.80.12.5) hoặc dải CIDR (ví dụ 10.80.12.0/24).";
}

export interface AuditTextFilters {
  target: string;
  actor: ActorKind | "";
  ip: string;
}

/** Tham số query thêm cho GET /admin/audit-logs; ô trống hoặc IP sai dạng thì không gửi. */
export function auditTextQuery(f: AuditTextFilters): { target_label?: string; actor_kind?: ActorKind; client_ip?: string } {
  const target = f.target.trim();
  const ip = f.ip.trim();
  return {
    ...(target ? { target_label: target } : {}),
    ...(f.actor ? { actor_kind: f.actor } : {}),
    ...(ip && isIpOrCidr(ip) ? { client_ip: ip } : {}),
  };
}

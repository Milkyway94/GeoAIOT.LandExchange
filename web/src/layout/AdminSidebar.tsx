"use client";

import {
  Ban,
  BarChart3,
  FileSearch,
  FileText,
  Landmark,
  LayoutDashboard,
  Map as MapIcon,
  PlugZap,
  ScrollText,
  Settings,
  ShieldCheck,
  Users,
  type LucideIcon,
} from "lucide-react";
import Link from "next/link";
import { usePathname } from "next/navigation";
import { ThemeToggle } from "@/design";
import { OfficerLogoutButton } from "@/features/admin/auth/OfficerLogoutButton";
import { localityText } from "@/lib/locality";
import { BrandMark } from "./BrandMark";
import { ADMIN_NAV, OFFICER_ROLE_LABEL, canAccess, isActive, type AdminIcon, type OfficerRole } from "./routes";
import type { OfficerSelf } from "./useOfficer";

const ICONS: Record<AdminIcon, LucideIcon> = {
  dashboard: LayoutDashboard,
  cases: FileText,
  verify: ShieldCheck,
  restrict: Ban,
  parcel: MapIcon,
  finance: Landmark,
  users: Users,
  reports: BarChart3,
  audit: ScrollText,
  integrations: PlugZap,
  settings: Settings,
};

function initials(name: string): string {
  const parts = name.trim().split(/\s+/);
  const first = parts[0]?.[0] ?? "";
  const last = parts.length > 1 ? (parts[parts.length - 1]?.[0] ?? "") : "";
  return `${first}${last}`.toUpperCase();
}

function roleLabel(roles: readonly string[]): string {
  const known = roles.filter((r): r is OfficerRole => r in OFFICER_ROLE_LABEL);
  return known.map((r) => OFFICER_ROLE_LABEL[r]).join(", ") || "—";
}

interface AdminSidebarProps {
  officer: OfficerSelf | undefined;
}

/** Thanh dọc cổng quản trị theo AdminDashboard.dc.html. Mục ngoài vai trò bị ẩn; backend vẫn kiểm quyền. */
export function AdminSidebar({ officer }: AdminSidebarProps) {
  const pathname = usePathname();
  const roles = officer?.roles ?? [];
  const items = officer ? ADMIN_NAV.filter((i) => canAccess(roles, i.roles)) : [];
  return (
    <aside className="a-sidebar">
      <Link href="/admin" className="a-brand">
        <BrandMark />
        <span className="a-brand__text">
          <span className="a-brand__name">Cổng quản trị</span>
          <span className="a-brand__unit">{localityText().agencyShort}</span>
        </span>
      </Link>
      <nav className="a-nav" aria-label="Điều hướng cổng quản trị">
        {items.map((item) => {
          const Icon = ICONS[item.icon] ?? FileSearch;
          const active = isActive(pathname, item.href);
          return (
            <Link
              key={item.href}
              href={item.href}
              className={active ? "sn on" : "sn"}
              aria-current={active ? "page" : undefined}
            >
              <Icon size={16} strokeWidth={2} aria-hidden="true" />
              {item.label}
            </Link>
          );
        })}
      </nav>
      <div className="a-user">
        <span className="a-user__avatar" aria-hidden="true">
          {officer?.full_name ? initials(officer.full_name) : ""}
        </span>
        <span className="a-user__text">
          <span className="a-user__name">{officer?.full_name ?? "—"}</span>
          <span className="a-user__role">{roleLabel(roles)}</span>
        </span>
        <ThemeToggle small />
        {officer ? <OfficerLogoutButton /> : null}
      </div>
    </aside>
  );
}

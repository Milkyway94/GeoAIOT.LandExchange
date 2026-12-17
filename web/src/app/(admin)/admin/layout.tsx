import "@/features/admin/admin-pages.css";
import "@/features/admin/admin-t47.css";
import type { ReactNode } from "react";
import { OfficerAuthProvider } from "@/features/admin/auth/OfficerAuthProvider";
import { AdminShell } from "@/layout/AdminShell";

export const metadata = {
  title: { default: "Cổng quản trị", template: "%s — Cổng quản trị" },
  robots: { index: false, follow: false },
};

export default function AdminLayout({ children }: { children: ReactNode }) {
  return (
    <OfficerAuthProvider>
      <AdminShell>{children}</AdminShell>
    </OfficerAuthProvider>
  );
}

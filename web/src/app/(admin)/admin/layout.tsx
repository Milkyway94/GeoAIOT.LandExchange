import type { ReactNode } from "react";
import { AdminShell } from "@/layout/AdminShell";

export const metadata = {
  title: { default: "Cổng quản trị", template: "%s — Cổng quản trị" },
  robots: { index: false, follow: false },
};

export default function AdminLayout({ children }: { children: ReactNode }) {
  return <AdminShell>{children}</AdminShell>;
}

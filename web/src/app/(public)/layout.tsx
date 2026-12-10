import type { ReactNode } from "react";
import { CitizenShell } from "@/layout/CitizenShell";

export default function PublicLayout({ children }: { children: ReactNode }) {
  return <CitizenShell>{children}</CitizenShell>;
}

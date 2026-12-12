import type { ReactNode } from "react";
import { CitizenFooter } from "./CitizenFooter";
import { CitizenHeader } from "./CitizenHeader";
import { CitizenTabBar } from "./CitizenTabBar";

/** Khung cổng công dân: đầu trang, nội dung, chân trang; điện thoại có thanh tab dưới. */
export function CitizenShell({ children }: { children: ReactNode }) {
  return (
    <div className="c-shell">
      <a href="#noi-dung" className="skip-link">
        Bỏ qua điều hướng
      </a>
      <CitizenHeader />
      <main id="noi-dung" className="c-main">
        {children}
      </main>
      <CitizenFooter />
      <CitizenTabBar />
    </div>
  );
}

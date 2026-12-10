import { isMockingEnabled } from "@/lib/env";

/** Nhãn bắt buộc khi khối đang hiển thị dữ liệu giả lập từ MSW (8.6 F5, CLAUDE.md). */
export function MockNote() {
  if (!isMockingEnabled()) return null;
  return <span className="mock-note">Dữ liệu giả lập</span>;
}

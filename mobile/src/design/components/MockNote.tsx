import { isApiMocking } from "@/lib/env";
import { Badge } from "./Badge";

/** Nhãn "Dữ liệu giả lập" đặt cạnh mọi khối hiển thị dữ liệu khi chạy giả lập (8.6 F5, CLAUDE.md). */
export function MockNote() {
  if (!isApiMocking()) return null;
  return <Badge tone="w" label="Dữ liệu giả lập" testID="mock-note" />;
}

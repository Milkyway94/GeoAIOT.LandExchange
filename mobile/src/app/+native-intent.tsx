// Viết lại liên kết sâu đi vào ứng dụng trước khi expo-router dựng route (quay về sau VNeID và sau Cổng thanh toán).
import { rewriteIncomingPath } from "@/lib/deepLink";

export function redirectSystemPath({ path, initial }: { path: string; initial: boolean }): string | null {
  try {
    return rewriteIncomingPath(path, initial);
  } catch {
    return initial ? "/" : null;
  }
}

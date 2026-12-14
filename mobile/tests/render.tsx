// Dựng một màn trong khung Providers và expo-router giả lập cho kiểm thử.
import type { QueryClient } from "@tanstack/react-query";
import { render } from "@testing-library/react-native";
import type { ReactElement } from "react";
import { Providers, makeQueryClient } from "@/app-shell/Providers";

const clients: QueryClient[] = [];

export async function renderScreen(ui: ReactElement) {
  const client = makeQueryClient();
  // gcTime vô hạn: không để hẹn giờ dọn cache giữ tiến trình Jest sau khi chạy xong.
  client.setDefaultOptions({ queries: { retry: false, staleTime: 0, gcTime: Infinity }, mutations: { gcTime: Infinity } });
  clients.push(client);
  return await render(<Providers client={client}>{ui}</Providers>);
}

export function clearClients(): void {
  for (const c of clients.splice(0)) c.clear();
}

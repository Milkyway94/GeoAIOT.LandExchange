"use client";

import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { useEffect, useState, type ReactNode } from "react";
import { ApiError } from "@/api/errors";
import { isMockingEnabled } from "@/lib/env";

function makeQueryClient(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 30_000,
        refetchOnWindowFocus: false,
        // Không thử lại khi lỗi quyền hoặc chưa đăng nhập.
        retry: (count, error) =>
          !(error instanceof ApiError && (error.kind === "forbidden" || error.kind === "unauthorized")) &&
          count < 1,
      },
    },
  });
}

let mockStart: Promise<void> | null = null;

/** Khởi động MSW đúng một lần cho cả phiên trình duyệt (StrictMode gọi effect hai lần). */
function startMocks(): Promise<void> {
  mockStart ??= (async () => {
    const { setMockScenarioFromSearch } = await import("@/mocks/scenario");
    setMockScenarioFromSearch(window.location.search);
    const { worker } = await import("@/mocks/browser");
    await worker.start({ onUnhandledRequest: "bypass", quiet: true });
  })();
  return mockStart;
}

/** Chờ MSW sẵn sàng trước khi dựng cây con để lời gọi đầu tiên không lọt ra mạng. */
function useMockWorker(): boolean {
  const [ready, setReady] = useState(!isMockingEnabled());
  useEffect(() => {
    if (!isMockingEnabled()) return;
    let cancelled = false;
    startMocks()
      .catch((err: unknown) => console.error("Không khởi động được MSW", err))
      .finally(() => {
        if (!cancelled) setReady(true);
      });
    return () => {
      cancelled = true;
    };
  }, []);
  return ready;
}

export function Providers({ children }: { children: ReactNode }) {
  const [client] = useState(makeQueryClient);
  const ready = useMockWorker();
  return <QueryClientProvider client={client}>{ready ? children : null}</QueryClientProvider>;
}

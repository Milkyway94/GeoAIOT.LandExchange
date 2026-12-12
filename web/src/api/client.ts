// Client API sinh kiểu từ contracts/openapi/ (openapi-typescript + openapi-fetch).
// Mỗi service một client; mọi lời gọi đi qua API Gateway ở đường dẫn gốc /api/v1 (docs/07 mục 6.1).
import createClient from "openapi-fetch";
import { authMiddleware } from "./auth";
import type { paths as BlockchainPaths } from "./generated/blockchain-service";
import type { paths as DocumentPaths } from "./generated/document-service";
import type { paths as IdentityPaths } from "./generated/identity-service";
import type { paths as IntegrationPaths } from "./generated/integration-gateway";
import type { paths as LandParcelPaths } from "./generated/land-parcel-service";
import type { paths as NotificationPaths } from "./generated/notification-service";
import type { paths as PricingPaths } from "./generated/pricing-service";
import type { paths as ReportingPaths } from "./generated/reporting-service";
import type { paths as TransactionPaths } from "./generated/transaction-service";

/** Đường dẫn gốc API. Mặc định cùng origin qua gateway. */
export const API_BASE_URL = process.env.NEXT_PUBLIC_API_BASE_URL ?? "/api/v1";

function resolveBaseUrl(): string {
  if (API_BASE_URL.startsWith("http")) return API_BASE_URL;
  // openapi-fetch cần URL tuyệt đối khi chạy ngoài trình duyệt (kiểm thử, SSR).
  const origin = typeof window !== "undefined" ? window.location.origin : "http://localhost";
  return `${origin}${API_BASE_URL}`;
}

// Token truy cập gắn qua authMiddleware (./auth.ts, T2.8): header Authorization: Bearer theo docs/04 mục 2.3.
// fetch đọc lại globalThis.fetch ở mỗi lời gọi để MSW (cài sau khi module nạp) chặn được.
const common = {
  credentials: "include" as const,
  fetch: (input: Request) => globalThis.fetch(input),
};

export const api = {
  blockchain: createClient<BlockchainPaths>({ baseUrl: resolveBaseUrl(), ...common }),
  document: createClient<DocumentPaths>({ baseUrl: resolveBaseUrl(), ...common }),
  identity: createClient<IdentityPaths>({ baseUrl: resolveBaseUrl(), ...common }),
  integration: createClient<IntegrationPaths>({ baseUrl: resolveBaseUrl(), ...common }),
  landParcel: createClient<LandParcelPaths>({ baseUrl: resolveBaseUrl(), ...common }),
  notification: createClient<NotificationPaths>({ baseUrl: resolveBaseUrl(), ...common }),
  pricing: createClient<PricingPaths>({ baseUrl: resolveBaseUrl(), ...common }),
  reporting: createClient<ReportingPaths>({ baseUrl: resolveBaseUrl(), ...common }),
  transaction: createClient<TransactionPaths>({ baseUrl: resolveBaseUrl(), ...common }),
};

// Mọi client cùng gắn token của phiên hiện tại (nếu có).
for (const client of Object.values(api)) client.use(authMiddleware);

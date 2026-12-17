// Client API sinh kiểu từ contracts/openapi/ (openapi-typescript + openapi-fetch), cùng cách với web/.
// Mọi lời gọi đi qua API Gateway ở đường dẫn gốc /api/v1 (docs/07 mục 6.1); không có endpoint riêng cho điện thoại.
import createClient from "openapi-fetch";
import { API_BASE_URL, isApiMocking } from "@/lib/env";
import { authMiddleware } from "./auth";
import type { paths as BlockchainPaths } from "./generated/blockchain-service";
import type { paths as DocumentPaths } from "./generated/document-service";
import type { paths as IdentityPaths } from "./generated/identity-service";
import type { paths as LandParcelPaths } from "./generated/land-parcel-service";
import type { paths as NotificationPaths } from "./generated/notification-service";
import type { paths as PricingPaths } from "./generated/pricing-service";
import type { paths as ReportingPaths } from "./generated/reporting-service";
import type { paths as TransactionPaths } from "./generated/transaction-service";

/**
 * Khi bật giả lập, yêu cầu được trả lời bởi bộ handler MSW trong src/mocks (getResponse, không chặn mạng);
 * ngược lại gửi thật qua fetch. Nạp mocks lười (chỉ khi bật cờ) để luồng thật không chạy mã giả lập.
 */
async function transport(input: Request): Promise<Response> {
  if (isApiMocking()) {
    // require trong nhánh: Metro chỉ nạp mô-đun giả lập khi bật cờ; Jest không hỗ trợ import() động.
    // eslint-disable-next-line @typescript-eslint/no-require-imports
    const { mockFetch } = require("@/mocks") as typeof import("@/mocks");
    return mockFetch(input);
  }
  return globalThis.fetch(input);
}

const common = { baseUrl: API_BASE_URL, fetch: transport };

export const api = {
  blockchain: createClient<BlockchainPaths>(common),
  document: createClient<DocumentPaths>(common),
  identity: createClient<IdentityPaths>(common),
  landParcel: createClient<LandParcelPaths>(common),
  notification: createClient<NotificationPaths>(common),
  pricing: createClient<PricingPaths>(common),
  reporting: createClient<ReportingPaths>(common),
  transaction: createClient<TransactionPaths>(common),
};

for (const client of Object.values(api)) client.use(authMiddleware);

// Giả lập API cho ứng dụng di động: dùng lại handler MSW (cùng bộ với web/) nhưng không chặn mạng —
// client gọi mockFetch thay fetch khi EXPO_PUBLIC_API_MOCKING=enabled. Mọi dữ liệu ở đây là DỮ LIỆU GIẢ LẬP.
import "react-native-url-polyfill/auto";
import { getResponse } from "msw";
import { catalogHandlers } from "./handlers-catalog";
import { citizenHandlers } from "./handlers-citizen";
import { mobileHandlers } from "./handlers-mobile";
import { paymentHandlers } from "./handlers-payment";
import { publicHandlers } from "./handlers-public";

/** Thứ tự quan trọng: handler riêng của ứng dụng đứng trước để ghi đè tuyến trùng (complaints). */
export const handlers = [...mobileHandlers, ...paymentHandlers, ...citizenHandlers, ...publicHandlers, ...catalogHandlers];

export async function mockFetch(request: Request): Promise<Response> {
  const res = await getResponse(handlers, request);
  if (res) return res;
  return new Response(
    JSON.stringify({ error: { code: "NOT_FOUND", message: "Bộ giả lập chưa có tuyến này.", request_id: "gia-lap", occurred_at: new Date().toISOString() } }),
    { status: 404, headers: { "Content-Type": "application/json" } },
  );
}

export { resetMockScenario, setMockScenarioFromSearch } from "./scenario";

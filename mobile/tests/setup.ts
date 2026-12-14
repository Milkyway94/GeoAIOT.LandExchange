import { resetMockScenario } from "@/mocks/scenario";
import { resetMobileMocks } from "@/mocks/handlers-mobile";
import { resetCitizenDrafts } from "@/mocks/handlers-citizen";
import { setAccessToken } from "@/api/auth";
import { clearClients } from "./render";

afterEach(() => {
  clearClients();
  resetMockScenario();
  resetMobileMocks();
  resetCitizenDrafts();
  setAccessToken(null);
});

jest.mock("react-native-safe-area-context", () => require("react-native-safe-area-context/jest/mock").default);
(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
// Mô-đun gốc expo-crypto không có trong Jest: dùng randomUUID của Node để khoá chống gửi trùng (Idempotency-Key) có giá trị.
jest.mock("expo-crypto", () => ({ randomUUID: () => require("node:crypto").randomUUID() }));

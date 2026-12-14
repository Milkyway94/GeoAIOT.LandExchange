import { screen } from "@testing-library/react-native";
import { HomeScreen } from "@/features/home/HomeScreen";
import { renderScreen } from "./render";

jest.mock("expo-router", () => require("./router-mock"));

test("trang chủ hiện tin mới đăng từ API giả lập và nhãn dữ liệu giả lập", async () => {
  await renderScreen(<HomeScreen />);
  expect(await screen.findByText("Đất ở, KDC Hưng Phú, phường Hưng Phú")).toBeTruthy();
  expect(screen.getAllByText("Dữ liệu giả lập").length).toBeGreaterThan(0);
  // Chỉ số chưa có nguồn hiện dấu gạch, không số 0.
  expect(await screen.findByLabelText("giao dịch: chưa có số liệu")).toBeTruthy();
});

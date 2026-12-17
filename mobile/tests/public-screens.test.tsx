import { act, fireEvent, screen } from "@testing-library/react-native";
import { StyleSheet } from "react-native";
import { LandPriceScreen } from "@/features/landPrice/LandPriceScreen";
import { LegalScreen } from "@/features/legal/LegalScreen";
import { ListingScreen } from "@/features/listing/ListingScreen";
import { LoginScreen } from "@/features/login/LoginScreen";
import { GuideScreen } from "@/features/guide/GuideScreen";
import { TabBar } from "@/layout/TabBar";
import { renderScreen } from "./render";
import { renderSignedIn } from "./signed-in";
import { pushed, setParams } from "./router-mock";
import { flush } from "./flush";

jest.mock("expo-router", () => require("./router-mock"));

beforeEach(() => {
  pushed.splice(0);
  setParams({});
});

test("đăng nhập chỉ có VNeID: không ô mật khẩu, không chữ ký số hay Cổng DVCQG", async () => {
  await renderScreen(<LoginScreen />);
  expect(screen.getByLabelText("Đăng nhập bằng VNeID")).toBeTruthy();
  expect(screen.queryAllByPlaceholderText(/./)).toHaveLength(0);
  expect(screen.getByText("Không có đăng nhập bằng mật khẩu")).toBeTruthy();
  expect(screen.queryByText(/USB Token/i)).toBeNull();
  expect(screen.queryByText(/Cổng Dịch vụ công quốc gia/i)).toBeNull();
});

test("đăng nhập VNeID giả lập xong quay về đường dẫn nội bộ đã yêu cầu", async () => {
  setParams({ quay_lai: "/ho-so/GL-HS-0001" });
  await renderScreen(<LoginScreen />);
  await act(async () => {
    await fireEvent.press(screen.getByTestId("login-vneid"));
    await flush();
  });
  expect(pushed).toContain("/ho-so/GL-HS-0001");
});

test("tin rao bán chưa ghi mốc hiện 'đang chờ', không có mã xác minh giả", async () => {
  setParams({ id: "0b6f4c1e-0000-4000-8000-000000000001" });
  await renderScreen(<ListingScreen />);
  expect(await screen.findByText("Đất ở, KDC Hưng Phú, phường Hưng Phú")).toBeTruthy();
  expect(await screen.findByTestId("anchor-block")).toBeTruthy();
  expect(screen.queryByTestId("anchor-code")).toBeNull();
  expect(screen.getByTestId("anchor-pending")).toBeTruthy();
  // Khối AI ở trạng thái đang phát triển, không có số.
  expect(screen.getAllByText("Đang phát triển").length).toBeGreaterThan(0);
});

test("tra cứu giá đất hiện bảng giá theo khu vực mặc định", async () => {
  await renderScreen(<LandPriceScreen />);
  expect(await screen.findByTestId("price-table")).toBeTruthy();
  expect(screen.getByText("Phường / Xã")).toBeTruthy();
  expect(screen.queryByText(/[Qq]uận|[Hh]uyện/)).toBeNull();
});

test("hướng dẫn: bước thủ tục từ API, giấy tờ nhân thân lấy từ VNeID", async () => {
  await renderScreen(<GuideScreen />);
  expect(await screen.findByText("Các bước và thời hạn")).toBeTruthy();
  expect(await screen.findByText(/hệ thống tự lấy từ VNeID/)).toBeTruthy();
  await fireEvent.press(screen.getByText("Câu hỏi thường gặp"));
  expect(await screen.findByText("Chưa có câu hỏi thường gặp")).toBeTruthy();
});

test("điều khoản: hiện văn bản, không lấy ngày công bố thay ngày hiệu lực", async () => {
  await renderScreen(<LegalScreen />);
  expect(await screen.findByText("Phạm vi áp dụng")).toBeTruthy();
  expect(screen.getByTestId("legal-meta")).toBeTruthy();
  expect(screen.getByText(/chưa công bố ngày hiệu lực/)).toBeTruthy();
});

test("thanh tab: huy hiệu số việc dùng cỡ chữ sàn 13px (L3)", async () => {
  await renderSignedIn(<TabBar active="cases" />);
  const badge = await screen.findByTestId("tab-badge");
  expect(badge).toBeTruthy();
  const label = await screen.findByText("1");
  expect(StyleSheet.flatten(label.props.style).fontSize).toBeGreaterThanOrEqual(13);
});

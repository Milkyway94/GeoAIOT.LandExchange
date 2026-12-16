// T4.28: cùng mã nguồn, bộ biến của bản triển khai mẫu (DỮ LIỆU GIẢ LẬP) — màn hình hiện giá trị của bộ biến, không còn
// tên địa phương cũ. Biến EXPO_PUBLIC_* được nhúng lúc chuyển mã, nên ở đây thay LOCALITY bằng bộ biến mẫu.
import { fireEvent, screen } from "@testing-library/react-native";
import { Linking } from "react-native";
import { ComplaintsScreen } from "@/features/complaints/ComplaintsScreen";
import { HomeScreen } from "@/features/home/HomeScreen";
import { LoginScreen } from "@/features/login/LoginScreen";
import { renderScreen } from "./render";
import { renderSignedIn } from "./signed-in";

jest.mock("expo-router", () => require("./router-mock"));
jest.mock("@/lib/locality", () => {
  const actual = jest.requireActual("@/lib/locality");
  const cfg = actual.readLocality({
    LOCALITY_NAME: "Tỉnh Giả Lập",
    REGISTRY_OFFICE_NAME: "Văn phòng Đăng ký đất đai Tỉnh Giả Lập",
    SUPPORT_HOTLINE: "1900 0000 (giả lập)",
    SUPPORT_ADDRESS: "Số 01 Đường Giả Lập",
    LEGACY_PROVINCES: "GL-A:Tỉnh Giả Lập A,GL-B:Tỉnh Giả Lập B",
    APP_SCHEME: "sangddmau",
  });
  return {
    ...actual,
    LOCALITY: cfg,
    platformName: () => actual.platformName(cfg),
    operatorName: () => actual.operatorName(cfg),
    registryOfficeName: () => actual.registryOfficeName(cfg),
    contactLine: () => actual.contactLine(cfg),
  };
});

test("trang chủ: tên sàn, cơ quan, dòng liên hệ theo bộ biến mẫu", async () => {
  await renderScreen(<HomeScreen />);
  expect(await screen.findByText("Sở Nông nghiệp và Môi trường Tỉnh Giả Lập")).toBeTruthy();
  expect(screen.getByText("Sàn giao dịch đất đai Tỉnh Giả Lập")).toBeTruthy();
  expect(screen.getByText("Số 01 Đường Giả Lập · Tổng đài 1900 0000 (giả lập)")).toBeTruthy();
  expect(screen.queryByText(/Cần Thơ|Lý Tự Trọng|1022/)).toBeNull();
});

test("đăng nhập: địa phương và đơn vị vận hành theo bộ biến mẫu", async () => {
  await renderScreen(<LoginScreen />);
  expect(screen.getByText("Tỉnh Giả Lập · phường, xã")).toBeTruthy();
  expect(screen.getByText("Vận hành bởi Sở Nông nghiệp và Môi trường Tỉnh Giả Lập")).toBeTruthy();
  expect(screen.queryByText(/Cần Thơ/)).toBeNull();
});

test("phản ánh: nút gọi tổng đài dùng số của bộ biến mẫu", async () => {
  const open = jest.spyOn(Linking, "openURL").mockResolvedValue(undefined);
  await renderSignedIn(<ComplaintsScreen />);
  fireEvent.press(await screen.findByText("Tổng đài 1900 0000 (giả lập)"));
  expect(open).toHaveBeenCalledWith("tel:19000000");
  expect(screen.getByText(/Tiếp công dân trực tiếp tại Sở Nông nghiệp và Môi trường Tỉnh Giả Lập, Số 01 Đường Giả Lập\./)).toBeTruthy();
  open.mockRestore();
});

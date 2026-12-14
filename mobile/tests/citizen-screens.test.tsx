import { act, fireEvent, screen } from "@testing-library/react-native";
import { AccountScreen } from "@/features/account/AccountScreen";
import { CaseDetailScreen } from "@/features/caseDetail/CaseDetailScreen";
import { ComplaintsScreen } from "@/features/complaints/ComplaintsScreen";
import { DashboardScreen } from "@/features/dashboard/DashboardScreen";
import { MyParcelsScreen } from "@/features/parcels/MyParcelsScreen";
import { PaymentScreen } from "@/features/payment/PaymentScreen";
import { SubmitScreen } from "@/features/submit/SubmitScreen";
import { setMockScenarioFromSearch } from "@/mocks/scenario";
import { renderScreen } from "./render";
import { pushed, setParams } from "./router-mock";
import { flush } from "./flush";
import { renderSignedIn } from "./signed-in";

jest.mock("expo-router", () => require("./router-mock"));

beforeEach(() => {
  pushed.splice(0);
  setParams({});
});

test("chưa đăng nhập: màn công dân mời đăng nhập bằng VNeID, không tải dữ liệu", async () => {
  await renderScreen(<DashboardScreen />);
  expect(screen.getByTestId("require-login")).toBeTruthy();
  await fireEvent.press(screen.getByText("Đăng nhập bằng VNeID"));
  expect(pushed[0]).toMatch(/^\/dang-nhap\?quay_lai=/);
});

test("tổng quan hiện hồ sơ của công dân", async () => {
  await renderSignedIn(<DashboardScreen />);
  expect((await screen.findAllByText(/GL-HS-0001/)).length).toBeGreaterThan(0);
});

test("thửa đất của tôi hiện thửa từ API", async () => {
  await renderSignedIn(<MyParcelsScreen />);
  expect((await screen.findAllByText(/GL-2026|GL-2025|GL-2024/)).length).toBeGreaterThan(0);
});

test("hồ sơ bị từ chối (rejected) nêu quyền khiếu nại, khác hồ sơ trả lại", async () => {
  setParams({ case_code: "GL-HS-0003" });
  await renderSignedIn(<CaseDetailScreen />);
  expect(await screen.findByTestId("closure-rejected")).toBeTruthy();
  expect(screen.queryByTestId("closure-returned")).toBeNull();
});

test("hồ sơ trả lại (returned) hướng dẫn nộp hồ sơ mới, không phải khiếu nại", async () => {
  setParams({ case_code: "GL-HS-0004" });
  await renderSignedIn(<CaseDetailScreen />);
  expect(await screen.findByTestId("closure-returned")).toBeTruthy();
  expect(screen.queryByTestId("closure-rejected")).toBeNull();
});

test("nộp nghĩa vụ tài chính: chưa có thông báo thuế thì chỉ tạm tính, không nộp được", async () => {
  setParams({ case_code: "GL-HS-0001" });
  await renderSignedIn(<PaymentScreen />);
  expect(await screen.findByTestId("payment-fees")).toBeTruthy();
  expect(screen.queryByTestId("payment-submit")).toBeNull();
  expect(screen.getByText(/Chưa đến hạn nộp/)).toBeTruthy();
});

test("nộp nghĩa vụ tài chính: tạo đơn nộp chuyển khoản vào tài khoản Kho bạc", async () => {
  setMockScenarioFromSearch("?msw_fees=notice");
  setParams({ case_code: "GL-HS-0001" });
  await renderSignedIn(<PaymentScreen />);
  expect(await screen.findByTestId("payment-fees")).toBeTruthy();
  const submit = await screen.findByTestId("payment-submit");
  await fireEvent.press(screen.getByTestId("method-bank_transfer"));
  await act(async () => {
    await fireEvent.press(submit);
    await flush();
  });
  expect(await screen.findByTestId("payment-order")).toBeTruthy();
});

test("nộp hồ sơ: chưa chọn thửa thì hướng về Thửa đất của tôi", async () => {
  await renderSignedIn(<SubmitScreen />);
  expect(await screen.findByText("Chọn thửa đất")).toBeTruthy();
});

test("nộp hồ sơ bước 1: năm hình thức lấy từ allowed-case-types", async () => {
  setParams({ thua: "148-GL-2026" });
  await renderSignedIn(<SubmitScreen />);
  expect(await screen.findByText("Hình thức giao dịch")).toBeTruthy();
  expect(screen.getByText("Bước 1/5 · Thửa đất và hình thức")).toBeTruthy();
});

test("gửi phản ánh: kiểm lời cam đoan rồi cấp giấy biên nhận", async () => {
  await renderSignedIn(<ComplaintsScreen />);
  await screen.findByTestId("complaint-title");
  await fireEvent.changeText(screen.getByTestId("complaint-title"), "Hồ sơ xử lý chậm");
  await fireEvent.changeText(screen.getByTestId("complaint-content"), "Hồ sơ của tôi quá hạn xác thực pháp lý nhiều ngày.");
  await fireEvent.press(screen.getByTestId("complaint-submit"));
  expect(await screen.findByText("Cần cam đoan nội dung trước khi gửi.")).toBeTruthy();
  await fireEvent.press(screen.getByTestId("complaint-declare"));
  await act(async () => {
    await fireEvent.press(screen.getByTestId("complaint-submit"));
    await flush();
  });
  expect(await screen.findByTestId("complaint-receipt")).toBeTruthy();
});

test("tài khoản: số định danh chỉ hiện dạng che, không có ô sửa thông tin định danh", async () => {
  await renderSignedIn(<AccountScreen />);
  expect(await screen.findByText("0920•••••417")).toBeTruthy();
  expect(screen.queryByText(/^\d{12}$/)).toBeNull();
  expect(screen.getByText(/sàn không sửa được/)).toBeTruthy();
  expect(screen.getByTestId("logout")).toBeTruthy();
});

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

test("nộp hồ sơ bước 2: lưu giá mới thì phí và thuế tạm tính tải lại theo giá vừa khai (L1)", async () => {
  setParams({ thua: "032-GL-2025" });
  await renderSignedIn(<SubmitScreen />);
  await fireEvent.press(await screen.findByTestId("type-Chuyển nhượng"));
  await act(async () => {
    await fireEvent.press(screen.getByTestId("submit-step1"));
    await flush(150);
  });
  // Giá còn trống: thuế thu nhập cá nhân 0, phí thẩm định 500.000, phí đăng ký biến động 350.000.
  expect(await screen.findByTestId("fee-estimate")).toBeTruthy();
  expect(await screen.findByText("850.000")).toBeTruthy();
  await fireEvent.changeText(screen.getByTestId("submit-price"), "3950000000");
  await act(async () => {
    await fireEvent.press(screen.getByTestId("submit-save"));
    await flush(300);
  });
  // Phí tạm tính phải theo giá 3,95 tỷ vừa lưu: thuế 2% = 79.000.000, phần bạn nộp = 79.850.000.
  expect(await screen.findByText("79.000.000")).toBeTruthy();
  expect(screen.getByText("79.850.000")).toBeTruthy();
  expect(screen.queryByText("850.000")).toBeNull();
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

test("hồ sơ: chi nhánh có số điện thoại công khai thì có nút Gọi (M-CitizenCaseDetail)", async () => {
  setParams({ case_code: "GL-HS-0003" });
  await renderSignedIn(<CaseDetailScreen />);
  expect(await screen.findByTestId("agency-call")).toBeTruthy();
  expect(screen.getByText("Địa chỉ giả lập, Phường Ninh Kiều")).toBeTruthy();
  await fireEvent.press(screen.getByTestId("agency-ask"));
  expect(pushed).toContain("/phan-anh?ho_so=GL-HS-0003");
});

test("hồ sơ: chi nhánh chưa có số điện thoại thì không có nút Gọi, không hiện số giả", async () => {
  setParams({ case_code: "GL-HS-0004" });
  await renderSignedIn(<CaseDetailScreen />);
  expect(await screen.findByTestId("case-agency")).toBeTruthy();
  expect(screen.queryByTestId("agency-call")).toBeNull();
});

test("nộp trực tuyến: gửi return_url của ứng dụng, giả lập chấp nhận tiền tố và đơn nộp chờ xác nhận", async () => {
  setMockScenarioFromSearch("?msw_fees=notice");
  setParams({ case_code: "GL-HS-0001" });
  await renderSignedIn(<PaymentScreen />);
  const submit = await screen.findByTestId("payment-submit");
  await fireEvent.press(screen.getByTestId("channel-qr_code"));
  await act(async () => {
    await fireEvent.press(submit);
    await flush(150);
  });
  expect(await screen.findByText("Đang chờ xác nhận")).toBeTruthy();
  expect(screen.queryByText(/Cổng thanh toán đang không phản hồi/)).toBeNull();
});

test("quay về từ Cổng thanh toán (?don=): đọc trạng thái từ hệ thống, không từ địa chỉ quay về", async () => {
  setMockScenarioFromSearch("?msw_fees=notice");
  setParams({ case_code: "GL-HS-0001", don: "6f0e0000-0000-4000-8000-000000000999" });
  await renderSignedIn(<PaymentScreen />);
  expect(await screen.findByTestId("payment-returned")).toBeTruthy();
});

test("phản ánh: khiếu nại gửi quá thời hiệu vẫn được nhận, hiện ghi chú filed_after_deadline", async () => {
  setParams({ loai: "appeal", ho_so: "GL-HS-0003" });
  await renderSignedIn(<ComplaintsScreen />);
  await screen.findByTestId("complaint-title");
  await act(async () => {
    await flush(100);
  });
  await fireEvent.changeText(screen.getByTestId("complaint-title"), "Khiếu nại quyết định từ chối");
  await fireEvent.changeText(screen.getByTestId("complaint-content"), "Tôi không đồng ý với quyết định từ chối hồ sơ của cơ quan.");
  await fireEvent.press(screen.getByTestId("complaint-declare"));
  await act(async () => {
    await fireEvent.press(screen.getByTestId("complaint-submit"));
    await flush();
  });
  expect(await screen.findByTestId("complaint-receipt")).toBeTruthy();
  expect(screen.getByTestId("complaint-receipt-late")).toBeTruthy();
});

import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import type { ReactElement } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { RecentActivity } from "@/features/admin-dashboard/RecentActivity";
import { FinancePage } from "@/features/admin/finance/FinancePage";
import { ApiCallLogPage } from "@/features/admin/integrations/ApiCallLogPage";
import { PaymentPage } from "@/features/citizen/payment/PaymentPage";
import { resetFinanceMock } from "@/mocks/handlers-finance";
import { BASE } from "@/mocks/respond";
import { server } from "@/mocks/node";
import { setMockScenarioFromSearch } from "@/mocks/scenario";
import { http, HttpResponse } from "msw";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
  usePathname: () => "/",
  useSearchParams: () => new URLSearchParams(""),
}));

beforeEach(() => vi.stubEnv("NEXT_PUBLIC_API_MOCKING", "enabled"));
afterEach(() => resetFinanceMock());

function renderWithClient(ui: ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}>{ui}</QueryClientProvider>);
}

describe("C-11 Nộp nghĩa vụ tài chính", () => {
  it("chưa có thông báo thuế: nhãn tạm tính và nút nộp bị khoá", async () => {
    renderWithClient(<PaymentPage code="GL-HS-0001" />);
    expect(await screen.findByText("Chưa đến hạn, số tiền đang là tạm tính")).toBeInTheDocument();
    const btn = await screen.findByRole("button", { name: /^Nộp / });
    expect(btn).toBeDisabled();
  });

  it("có thông báo thuế: chọn khoản của mình, khoản bên kia chỉ để xem, chuyển khoản hiện nội dung chuẩn", async () => {
    setMockScenarioFromSearch("?msw_fees=notice");
    renderWithClient(<PaymentPage code="GL-HS-0001" />);
    const table = await screen.findByRole("table", { name: "Các khoản phải nộp" });
    await waitFor(() => expect(within(table).getAllByText("Bạn").length).toBe(3));
    expect(within(table).getByText("Trần Thị B (giả lập)")).toBeInTheDocument();
    expect(within(table).getAllByRole("checkbox")).toHaveLength(2);
    expect(screen.getByText("56.350.000 đ")).toBeInTheDocument();
    fireEvent.click(screen.getByLabelText(/Chuyển khoản theo mã hồ sơ/));
    fireEvent.click(screen.getByRole("button", { name: "Nộp 56.350.000 đ" }));
    expect(await screen.findByText("Nội dung chuyển khoản — ghi đúng để tự đối soát")).toBeInTheDocument();
    expect(screen.getByText(/chậm 1 đến 2 ngày làm việc/)).toBeInTheDocument();
  });

  it("trực tuyến phải chọn kênh; cổng thanh toán lỗi thì giữ đơn và hướng sang cách khác", async () => {
    setMockScenarioFromSearch("?msw_fees=notice&msw_gateway=down");
    renderWithClient(<PaymentPage code="GL-HS-0001" />);
    const btn = await screen.findByRole("button", { name: "Nộp 56.350.000 đ" });
    await waitFor(() => expect(btn).not.toBeDisabled());
    fireEvent.click(btn);
    expect(await screen.findByText("Chọn một kênh thanh toán trực tuyến.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("radio", { name: "Mã QR" }));
    fireEvent.click(btn);
    expect(await screen.findByText("Cổng thanh toán đang không phản hồi")).toBeInTheDocument();
    expect(screen.getByText(/Đơn nộp của bạn vẫn được giữ/)).toBeInTheDocument();
  });

  it("tiền đặt cọc do Kho bạc tạm giữ, sàn không giữ tiền; biên lai liệt kê kèm mã hồ sơ khác", async () => {
    renderWithClient(<PaymentPage code="GL-HS-0001" />);
    expect(await screen.findByText("Kho bạc đang tạm giữ")).toBeInTheDocument();
    expect(screen.getByText(/Sàn không giữ tiền, không có quyền rút và không bảo lãnh/)).toBeInTheDocument();
    expect(await screen.findByText("GL-BL-0001")).toBeInTheDocument();
    expect(screen.getByText(/— hồ sơ GL-HS-0005/)).toBeInTheDocument();
    expect(screen.getByText("Chưa có tệp")).toBeInTheDocument();
  });

  it("hồ sơ không thuộc công dân: không tìm thấy", async () => {
    renderWithClient(<PaymentPage code="KHONG-CO" />);
    expect(await screen.findByText("Không tìm thấy hồ sơ")).toBeInTheDocument();
  });
});

describe("A-07 Tài chính và đặt cọc", () => {
  it("số dư, cảnh báo lệch, quy tắc giữ nguyên tiền cọc khi tạm dừng", async () => {
    renderWithClient(<FinancePage />);
    expect(await screen.findByText("3 giao dịch lệch khi đối soát với Kho bạc")).toBeInTheDocument();
    expect(screen.getByText(/tiền giữ nguyên tại Kho bạc, hệ thống không\s+tự hoàn trả/)).toBeInTheDocument();
    expect(screen.queryByText(/hoàn trả nguyên vẹn/)).toBeNull();
    const table = await screen.findByRole("table", { name: "Tiền đặt cọc" });
    expect(within(table).getByText("Tranh chấp — giữ nguyên")).toBeInTheDocument();
    // BR-044: không có nút giải ngân, hoàn trả; khoản tranh chấp chỉ có ghi nhận căn cứ đóng (T3.3b).
    expect(within(table).queryByRole("button", { name: /giải ngân|hoàn trả/i })).toBeNull();
    const disputed = within(table).getByText("Tranh chấp — giữ nguyên").closest("tr") as HTMLElement;
    expect(within(disputed).getAllByRole("button").map((b) => b.textContent)).toEqual(["Ghi nhận căn cứ đóng"]);
  });

  it("xử lý dòng lệch số tiền chỉ có ghi nhận, cần ghi chú đủ dài", async () => {
    renderWithClient(<FinancePage />);
    fireEvent.click(await screen.findByRole("button", { name: "Xử lý" }));
    const table = await screen.findByRole("table", { name: "Kết quả đối soát Kho bạc" });
    const row = within(table).getByText("GL-KB-0003").closest("tr") as HTMLElement;
    fireEvent.click(within(row).getByRole("button", { name: "Xử lý" }));
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).queryByText("Gán thủ công vào hồ sơ")).toBeNull();
    fireEvent.click(within(dialog).getByRole("button", { name: "Ghi nhận xử lý" }));
    expect(await within(dialog).findByText("Ghi chú xử lý tối thiểu 10 ký tự.")).toBeInTheDocument();
    fireEvent.change(within(dialog).getByLabelText(/Ghi chú xử lý/), { target: { value: "Đã chuyển cơ quan thuế xử lý phần lệch" } });
    fireEvent.click(within(dialog).getByRole("button", { name: "Ghi nhận xử lý" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
  });

  it("đầu nối Kho bạc lỗi thì khoá nút chạy đối soát và nêu thời điểm thành công cuối", async () => {
    setMockScenarioFromSearch("?msw_treasury=down");
    renderWithClient(<FinancePage />);
    expect(await screen.findByText(/Đầu nối Kho bạc đang lỗi. Lần đối soát thành công cuối: 08\/12\/2026 06:00/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Chạy đối soát kho bạc" })).toBeDisabled();
  });

  it("không có quyền xem tiền cọc", async () => {
    setMockScenarioFromSearch("?msw_role=system_admin");
    renderWithClient(<FinancePage />);
    expect(await screen.findByText(/xem tiền đặt cọc/)).toBeInTheDocument();
  });
});

describe("A-14 Nhật ký gọi kết nối", () => {
  it("403 hiện dấu gạch ở độ trễ; đầu nối chỉ trả 403 có tỷ lệ 0%; khối hai đầu nối trả 403", async () => {
    renderWithClient(<ApiCallLogPage />);
    const table = await screen.findByRole("table", { name: "Lượt gọi kết nối" });
    const row = within(table).getAllByText("POST /organization_verify")[0]?.closest("tr") as HTMLElement;
    expect(within(row).getByText("403")).toBeInTheDocument();
    expect(within(row).getByText("—")).toBeInTheDocument();
    expect(await screen.findByText("Hai đầu nối trả mã 403")).toBeInTheDocument();
    expect(screen.getAllByText("0,00%").length).toBeGreaterThan(0);
  });

  it("bộ lọc không ra kết quả thì nêu bộ lọc và cho xoá", async () => {
    renderWithClient(<ApiCallLogPage />);
    await screen.findByRole("table", { name: "Lượt gọi kết nối" });
    fireEvent.change(screen.getByLabelText("Mã kết quả"), { target: { value: "http_500" } });
    fireEvent.click(screen.getByRole("button", { name: "Lọc" }));
    expect(await screen.findByText("Không có lượt gọi khớp bộ lọc")).toBeInTheDocument();
    expect(screen.getByText(/Bộ lọc đang áp: mã 500 — lỗi hệ thống đối tác/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Xoá bộ lọc" }));
    expect(await screen.findByRole("table", { name: "Lượt gọi kết nối" })).toBeInTheDocument();
  });

  it("phân trang theo con trỏ; kết xuất vượt ngưỡng chuyển sang yêu cầu phê duyệt cần nêu mục đích", async () => {
    setMockScenarioFromSearch("?msw_export=approval");
    renderWithClient(<ApiCallLogPage />);
    await screen.findByRole("table", { name: "Lượt gọi kết nối" });
    fireEvent.click(screen.getByRole("button", { name: "Sau" }));
    expect(await screen.findByText(/trang 2/)).toBeInTheDocument();
    fireEvent.click(await screen.findByRole("button", { name: "Kết xuất theo bộ lọc" }));
    const dialog = await screen.findByRole("dialog");
    fireEvent.click(within(dialog).getByRole("button", { name: "Kết xuất" }));
    const send = await within(dialog).findByRole("button", { name: "Gửi yêu cầu phê duyệt kết xuất" });
    fireEvent.click(send);
    expect(await within(dialog).findByText(/Nêu mục đích kết xuất/)).toBeInTheDocument();
    fireEvent.change(within(dialog).getByLabelText(/Mục đích kết xuất/), { target: { value: "Điều tra sự cố Chi cục Thuế" } });
    fireEvent.click(within(dialog).getByRole("button", { name: "Gửi yêu cầu phê duyệt kết xuất" }));
    expect(await within(dialog).findByText(/đang chờ lãnh đạo phê duyệt.*Mã yêu cầu GL-KX-/)).toBeInTheDocument();
  });

  it("cán bộ xác thực không có quyền xem nhật ký gọi", async () => {
    setMockScenarioFromSearch("?msw_role=verification_officer");
    renderWithClient(<ApiCallLogPage />);
    expect(await screen.findByText(/xem nhật ký gọi kết nối/)).toBeInTheDocument();
  });
});

describe("G-ACTOR-LABEL ở A-01", () => {
  it("không hiện officer:<uuid> trong Hoạt động gần đây", async () => {
    server.use(
      http.get(`${BASE}/admin/audit-logs`, () =>
        HttpResponse.json({
          data: [
            {
              id: "4a1d8e5c-0000-4000-8000-0000000000a1",
              occurred_at: "2026-12-14T10:29:00+07:00",
              category: "case_decision",
              action_code: "case.receive",
              action_label: "Tiếp nhận hồ sơ",
              actor_kind: "officer",
              actor_label: "officer:00000000-0000-4000-8000-0000000b0001",
              actor_role_code: "receiving_officer",
              result: "success",
              is_sensitive: false,
            },
          ],
          meta: { limit: 5, next_cursor: null },
        }),
      ),
    );
    renderWithClient(<RecentActivity />);
    expect(await screen.findByText("Cán bộ tiếp nhận")).toBeInTheDocument();
    expect(screen.queryByText(/officer:/)).toBeNull();
  });
});

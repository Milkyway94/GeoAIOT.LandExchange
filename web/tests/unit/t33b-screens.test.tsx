import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { http, HttpResponse } from "msw";
import type { ReactElement } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { CaseDetailPage } from "@/features/admin/cases/CaseDetailPage";
import { FinancePage } from "@/features/admin/finance/FinancePage";
import { ApiCallLogPage } from "@/features/admin/integrations/ApiCallLogPage";
import { PaymentPage } from "@/features/citizen/payment/PaymentPage";
import { MOCK_FEES } from "@/mocks/fixtures-citizen";
import { resetFinanceMock } from "@/mocks/handlers-finance";
import { server } from "@/mocks/node";
import { BASE } from "@/mocks/respond";
import { setMockScenarioFromSearch } from "@/mocks/scenario";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
  usePathname: () => "/admin",
  useSearchParams: () => new URLSearchParams(""),
}));

const WAIT = { timeout: 6000 };

beforeEach(() => vi.stubEnv("NEXT_PUBLIC_API_MOCKING", "enabled"));
afterEach(() => {
  resetFinanceMock();
  server.events.removeAllListeners();
});

function renderWithClient(ui: ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}>{ui}</QueryClientProvider>);
}

function captureRequests(match: (url: URL, method: string) => boolean): Request[] {
  const seen: Request[] = [];
  server.events.on("request:start", ({ request }) => {
    if (match(new URL(request.url), request.method)) seen.push(request.clone());
  });
  return seen;
}

describe("C-11 khoản của tôi theo is_mine (QT-F23)", () => {
  it("chọn được theo cờ is_mine của máy chủ, không theo vai trò hay số định danh", async () => {
    setMockScenarioFromSearch("?msw_fees=notice");
    // Đảo cờ: công dân là bên nhận dù số định danh trùng bên chuyển nhượng.
    const items = (MOCK_FEES.items ?? []).map((i) => ({ ...i, is_mine: !i.is_mine }));
    server.use(
      http.get(`${BASE}/cases/:id/fees`, () =>
        HttpResponse.json({ data: { ...MOCK_FEES, tax_notice: { tax_notice_no: "GL-TB-1", determined_at: "2026-12-06T00:00:00+07:00", determined_by: "tax_office" }, items } }),
      ),
    );
    renderWithClient(<PaymentPage code="GL-HS-0001" />);
    const table = await screen.findByRole("table", { name: "Các khoản phải nộp" }, WAIT);
    await waitFor(() => expect(within(table).getAllByRole("checkbox")).toHaveLength(1));
    expect(within(table).getByRole("checkbox", { name: /Lệ phí trước bạ/ })).toBeChecked();
    // Khoản của bên kia giờ là phía bên chuyển nhượng.
    expect(await screen.findByText("Tình trạng bên chuyển nhượng")).toBeInTheDocument();
  });
});

describe("A-07 theo hợp đồng T3.C1", () => {
  it("số liệu từ /admin/escrow/summary, kỳ thu ngân sách gửi from, to", async () => {
    const seen = captureRequests((u) => u.pathname.endsWith("/admin/escrow/summary"));
    renderWithClient(<FinancePage />);
    expect(await screen.findByText("Thu ngân sách trong kỳ", undefined, WAIT)).toBeInTheDocument();
    await waitFor(() => expect(seen.length).toBeGreaterThan(0));
    const first = new URL(seen[0]!.url);
    expect(first.searchParams.get("from")).toMatch(/^\d{4}-\d{2}-01$/);
    fireEvent.click(screen.getByRole("tab", { name: "Thu ngân sách" }));
    fireEvent.change(screen.getByLabelText("Đầu kỳ"), { target: { value: "2026-11-01" } });
    fireEvent.change(screen.getByLabelText("Cuối kỳ"), { target: { value: "2026-11-30" } });
    fireEvent.click(screen.getByRole("button", { name: "Xem kỳ này" }));
    await waitFor(() => expect(seen.some((r) => new URL(r.url).searchParams.get("from") === "2026-11-01")).toBe(true));
    expect(new URL(seen.at(-1)!.url).searchParams.get("to")).toBe("2026-11-30");
    expect(await screen.findByText("Thu ngân sách 01/11/2026 – 30/11/2026")).toBeInTheDocument();
  });

  it("lọc tiền cọc ở máy chủ theo mã hồ sơ và ngày nộp", async () => {
    const seen = captureRequests((u) => u.pathname.endsWith("/admin/escrow") && u.searchParams.has("case_code"));
    renderWithClient(<FinancePage />);
    const table = await screen.findByRole("table", { name: "Tiền đặt cọc" }, WAIT);
    await within(table).findByText("GL-HS-2026-0001");
    fireEvent.change(screen.getByLabelText("Mã hồ sơ"), { target: { value: "gl-hs-2026-0004" } });
    fireEvent.change(screen.getByLabelText("Nộp từ ngày"), { target: { value: "2026-11-01" } });
    fireEvent.change(screen.getByLabelText("Đến ngày"), { target: { value: "2026-11-30" } });
    fireEvent.click(screen.getByRole("button", { name: "Lọc" }));
    await waitFor(() => expect(seen.length).toBe(1));
    const p = new URL(seen[0]!.url).searchParams;
    expect(p.get("case_code")).toBe("GL-HS-2026-0004");
    expect(p.get("deposited_from")).toBe("2026-11-01");
    expect(p.get("deposited_to")).toBe("2026-11-30");
    await waitFor(() => expect(within(table).queryByText("GL-HS-2026-0001")).toBeNull());
    expect(within(table).getByText("GL-HS-2026-0004")).toBeInTheDocument();
  });

  it("chạy đối soát gửi thân rỗng và hiện ReconciliationRunResult", async () => {
    const seen = captureRequests((u, m) => m === "POST" && u.pathname.endsWith("/admin/reconciliations/run"));
    renderWithClient(<FinancePage />);
    fireEvent.click(await screen.findByRole("button", { name: "Chạy đối soát kho bạc" }, WAIT));
    expect(await screen.findByText(/Đã đối soát sao kê 05\/12\/2026–08\/12\/2026: 12 dòng sao kê, 6 khớp, 2 lệch/)).toBeInTheDocument();
    expect(await seen[0]!.json()).toEqual({});
  });

  it("ghi nhận mở tranh chấp: câu chữ không hàm ý sàn phán quyết; If-Match là version khoản cọc", async () => {
    const seen = captureRequests((u, m) => m === "POST" && u.pathname.endsWith("/dispute"));
    renderWithClient(<FinancePage />);
    const table = await screen.findByRole("table", { name: "Tiền đặt cọc" }, WAIT);
    const row = (await within(table).findByText("GL-HS-2026-0001")).closest("tr") as HTMLElement;
    fireEvent.click(within(row).getByRole("button", { name: "Ghi nhận tranh chấp" }));
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getByText(/Sàn không phán quyết tranh chấp/)).toBeInTheDocument();
    fireEvent.click(within(dialog).getByRole("button", { name: "Ghi nhận tranh chấp" }));
    expect(await within(dialog).findByText("Ghi nội dung hai bên không thống nhất.")).toBeInTheDocument();
    fireEvent.change(within(dialog).getByLabelText(/Nội dung hai bên không thống nhất/), { target: { value: "Bên nhận đề nghị giảm giá, bên chuyển không đồng ý" } });
    fireEvent.click(within(dialog).getByRole("button", { name: "Ghi nhận tranh chấp" }));
    expect(await screen.findByText(/Đã ghi nhận tranh chấp tiền cọc của hồ sơ GL-HS-2026-0001/, undefined, WAIT)).toBeInTheDocument();
    expect(seen[0]!.headers.get("If-Match")).toBe("1");
    expect(await seen[0]!.json()).toEqual({ dispute_note: "Bên nhận đề nghị giảm giá, bên chuyển không đồng ý" });
  });

  it("ghi nhận căn cứ đóng tranh chấp: SHA-256 của tệp tính ở trình duyệt, ký số rồi gửi", async () => {
    const seen = captureRequests((u, m) => m === "POST" && u.pathname.endsWith("/dispute/close"));
    renderWithClient(<FinancePage />);
    const table = await screen.findByRole("table", { name: "Tiền đặt cọc" }, WAIT);
    const row = (await within(table).findByText("GL-HS-2026-0004")).closest("tr") as HTMLElement;
    fireEvent.click(within(row).getByRole("button", { name: "Ghi nhận căn cứ đóng" }));
    const dialog = await screen.findByRole("dialog");
    fireEvent.click(within(dialog).getByRole("button", { name: "Ký số và ghi nhận" }));
    expect(await within(dialog).findByText("Chọn tệp văn bản để tính mã băm SHA-256.")).toBeInTheDocument();
    fireEvent.click(within(dialog).getByLabelText("Bản án, quyết định của toà án"));
    fireEvent.change(within(dialog).getByLabelText(/Số văn bản/), { target: { value: "12/2026/DS-ST" } });
    fireEvent.change(within(dialog).getByLabelText(/Ngày văn bản/), { target: { value: "2026-12-01" } });
    fireEvent.change(within(dialog).getByLabelText(/Tóm tắt nội dung văn bản/), { target: { value: "Toà tuyên trả cọc cho bên nhận (giả lập)" } });
    const file = new File(["abc"], "ban-an.pdf", { type: "application/pdf" });
    fireEvent.change(within(dialog).getByLabelText(/Tệp văn bản/), { target: { files: [file] } });
    expect(await within(dialog).findByText("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")).toBeInTheDocument();
    fireEvent.click(within(dialog).getByRole("button", { name: "Ký số và ghi nhận" }));
    expect(await screen.findByText(/Đã ghi nhận căn cứ đóng tranh chấp của hồ sơ GL-HS-2026-0004/, undefined, WAIT)).toBeInTheDocument();
    const body = (await seen[0]!.json()) as Record<string, unknown>;
    expect(body).toMatchObject({
      resolution_kind: "court_judgment",
      document_no: "12/2026/DS-ST",
      document_date: "2026-12-01",
      document_sha256: "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
    });
    expect(body.signature).toBeTruthy();
    expect(seen[0]!.headers.get("Idempotency-Key")).toBeTruthy();
  });

  it("cán bộ xác thực có escrow.dispute.record (identity V005) nên có cột ghi nhận", async () => {
    setMockScenarioFromSearch("?msw_role=verification_officer");
    renderWithClient(<FinancePage />);
    const table = await screen.findByRole("table", { name: "Tiền đặt cọc" }, WAIT);
    expect(await within(table).findAllByRole("button", { name: /Ghi nhận/ })).not.toHaveLength(0);
  });

  it("thiếu escrow.dispute.record thì không có cột ghi nhận", async () => {
    server.use(
      http.get(`${BASE}/admin/me`, async () => {
        const { mockOfficer } = await import("@/mocks/fixtures");
        const me = mockOfficer("unit_leader");
        return HttpResponse.json({ data: { ...me, permissions: (me.permissions ?? []).filter((x: string) => x !== "escrow.dispute.record") } });
      }),
    );
    renderWithClient(<FinancePage />);
    const table = await screen.findByRole("table", { name: "Tiền đặt cọc" }, WAIT);
    await within(table).findByText("GL-HS-2026-0001");
    expect(within(table).queryByRole("button", { name: /Ghi nhận/ })).toBeNull();
  });

  it("xuất đối soát đi /admin/exports với report_code treasury_reconciliation", async () => {
    const seen = captureRequests((u, m) => m === "POST" && u.pathname.endsWith("/admin/exports"));
    renderWithClient(<FinancePage />);
    fireEvent.click(await screen.findByRole("button", { name: "Xuất đối soát" }, WAIT));
    const dialog = await screen.findByRole("dialog");
    fireEvent.change(within(dialog).getByLabelText(/Mục đích kết xuất/), { target: { value: "Đối chiếu cuối tháng với Kho bạc" } });
    fireEvent.click(within(dialog).getByRole("button", { name: "Gửi yêu cầu kết xuất" }));
    expect(await within(dialog).findByText(/Mã yêu cầu GL-KX-/)).toBeInTheDocument();
    expect(await seen[0]!.json()).toEqual({ report_code: "treasury_reconciliation", format: "xlsx", purpose: "Đối chiếu cuối tháng với Kho bạc", filters: {} });
  });

  it("quản trị hệ thống không có nút xuất đối soát", async () => {
    setMockScenarioFromSearch("?msw_role=system_admin");
    renderWithClient(<FinancePage />);
    expect(await screen.findByText(/xem tiền đặt cọc/, undefined, WAIT)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Xuất đối soát" })).toBeNull();
  });
});

describe("A-03 bước 7: đăng ký biến động", () => {
  it("contract_signing: Bắt đầu đăng ký biến động, If-Match và Idempotency-Key", async () => {
    const seen = captureRequests((u, m) => m === "POST" && u.pathname.endsWith("/start-registration"));
    renderWithClient(<CaseDetailPage caseCode="GL-HS-2026-0007" />);
    fireEvent.click(await screen.findByRole("button", { name: "Bắt đầu đăng ký biến động" }, WAIT));
    const dialog = await screen.findByRole("dialog");
    fireEvent.click(within(dialog).getByRole("button", { name: "Bắt đầu đăng ký biến động" }));
    expect(await screen.findByText("Đã bắt đầu đăng ký biến động hồ sơ GL-HS-2026-0007", undefined, WAIT)).toBeInTheDocument();
    expect(seen[0]!.headers.get("If-Match")).toBe("7");
    expect(seen[0]!.headers.get("Idempotency-Key")).toBeTruthy();
    expect(await seen[0]!.json()).toEqual({});
    expect(await screen.findByRole("button", { name: "Hoàn tất đăng ký" }, WAIT)).toBeInTheDocument();
  });

  it("registering (cho thuê): Hoàn tất đăng ký bắt buộc ký số, không gửi new_certificate_id", async () => {
    const seen = captureRequests((u, m) => m === "POST" && u.pathname.endsWith("/complete-registration"));
    renderWithClient(<CaseDetailPage caseCode="GL-HS-2026-0008" />);
    fireEvent.click(await screen.findByRole("button", { name: "Hoàn tất đăng ký" }, WAIT));
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).queryByLabelText(/Giấy chứng nhận mới/)).toBeNull();
    fireEvent.click(within(dialog).getByRole("button", { name: "Ký số và hoàn tất" }));
    expect(await screen.findByText("Đã hoàn tất đăng ký biến động hồ sơ GL-HS-2026-0008", undefined, WAIT)).toBeInTheDocument();
    const body = (await seen[0]!.json()) as Record<string, unknown>;
    expect(body).not.toHaveProperty("new_certificate_id");
    expect(body.signature).toBeTruthy();
  });

  it("registering (thế chấp): bắt buộc số đăng ký thế chấp, gửi registration_no (QT-F15, T3.C2)", async () => {
    const seen = captureRequests((u, m) => m === "POST" && u.pathname.endsWith("/complete-registration"));
    renderWithClient(<CaseDetailPage caseCode="GL-HS-2026-0009" />);
    fireEvent.click(await screen.findByRole("button", { name: "Hoàn tất đăng ký" }, WAIT));
    const dialog = await screen.findByRole("dialog");
    fireEvent.click(within(dialog).getByRole("button", { name: "Ký số và hoàn tất" }));
    expect(await within(dialog).findByText("Nhập số đăng ký thế chấp do cơ quan đăng ký đất đai cấp.")).toBeInTheDocument();
    expect(seen).toHaveLength(0);
    fireEvent.change(within(dialog).getByLabelText(/Số đăng ký thế chấp/), { target: { value: "DK-GL-0091" } });
    fireEvent.click(within(dialog).getByRole("button", { name: "Ký số và hoàn tất" }));
    expect(await screen.findByText("Đã hoàn tất đăng ký biến động hồ sơ GL-HS-2026-0009", undefined, WAIT)).toBeInTheDocument();
    const body = (await seen[0]!.json()) as Record<string, unknown>;
    expect(body.registration_no).toBe("DK-GL-0091");
    expect(body).not.toHaveProperty("new_certificate_id");
  });

  it("registering (chuyển nhượng): chọn Giấy chứng nhận mới trong danh sách của thửa (QT-F15a)", async () => {
    const seen = captureRequests((u, m) => m === "POST" && u.pathname.endsWith("/complete-registration"));
    renderWithClient(<CaseDetailPage caseCode="GL-HS-2026-0007" />);
    fireEvent.click(await screen.findByRole("button", { name: "Bắt đầu đăng ký biến động" }, WAIT));
    fireEvent.click(within(await screen.findByRole("dialog")).getByRole("button", { name: "Bắt đầu đăng ký biến động" }));
    fireEvent.click(await screen.findByRole("button", { name: "Hoàn tất đăng ký" }, WAIT));
    const dialog = await screen.findByRole("dialog");
    const radio = await within(dialog).findByRole("radio", { name: /GL-CS 009301/ }, WAIT);
    expect(within(dialog).queryByRole("radio", { name: /GL-CS 000148/ })).toBeNull();
    fireEvent.click(radio);
    fireEvent.click(within(dialog).getByRole("button", { name: "Ký số và hoàn tất" }));
    expect(await screen.findByText("Đã hoàn tất đăng ký biến động hồ sơ GL-HS-2026-0007", undefined, WAIT)).toBeInTheDocument();
    const body = (await seen[0]!.json()) as Record<string, unknown>;
    expect(body.new_certificate_id).toBe("7c1a0000-0000-4000-8000-000000001302");
  });

  it("thiếu case.register hoặc trạng thái khác thì không hiện nút", async () => {
    setMockScenarioFromSearch("?msw_role=receiving_officer");
    renderWithClient(<CaseDetailPage caseCode="GL-HS-2026-0007" />);
    expect(await screen.findByText("Hành động", undefined, WAIT)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Bắt đầu đăng ký biến động" })).toBeNull();
  });

  it("hồ sơ đang xác thực không có nút bước 7", async () => {
    renderWithClient(<CaseDetailPage caseCode="GL-HS-2026-0002" />);
    expect(await screen.findByText("Hành động", undefined, WAIT)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /đăng ký biến động|Hoàn tất đăng ký/ })).toBeNull();
  });
});

describe("A-14 theo hợp đồng T3.C1", () => {
  it("lọc gửi lên máy chủ kể cả case_code; cột Hồ sơ liên quan; số liệu 24 giờ", async () => {
    const seen = captureRequests((u) => u.pathname.endsWith("/admin/integrations/api-calls") && u.searchParams.has("case_code"));
    renderWithClient(<ApiCallLogPage />);
    const table = await screen.findByRole("table", { name: "Lượt gọi kết nối" }, WAIT);
    expect(within(table).getByRole("columnheader", { name: "Hồ sơ liên quan" })).toBeInTheDocument();
    expect(within(table).getAllByText("GL-NK-025-1247").length).toBeGreaterThan(0);
    // Lượt bị từ chối = tổng rejected_24h; p95 = mức cao nhất (Chi cục Thuế 4.180 ms).
    expect(await screen.findByText("123")).toBeInTheDocument();
    expect(screen.getByText("4.180 ms")).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText("Mã hồ sơ"), { target: { value: "gl-nk-025-1198" } });
    fireEvent.change(screen.getByLabelText("Mã kết quả"), { target: { value: "timeout" } });
    fireEvent.click(screen.getByRole("button", { name: "Lọc" }));
    await waitFor(() => expect(seen.length).toBe(1));
    const p = new URL(seen[0]!.url).searchParams;
    expect(p.get("case_code")).toBe("GL-NK-025-1198");
    expect(p.get("result_code")).toBe("timeout");
    await waitFor(() => expect(within(screen.getByRole("table", { name: "Lượt gọi kết nối" })).getAllByRole("row")).toHaveLength(2));
  });

  it("mã hồ sơ sai mẫu thì báo lỗi, không gửi", async () => {
    renderWithClient(<ApiCallLogPage />);
    await screen.findByRole("table", { name: "Lượt gọi kết nối" }, WAIT);
    fireEvent.change(screen.getByLabelText("Mã hồ sơ"), { target: { value: "GD-2026-1247" } });
    fireEvent.click(screen.getByRole("button", { name: "Lọc" }));
    expect(await screen.findByText(/Mã hồ sơ có dạng XX-XX-000-0000/)).toBeInTheDocument();
  });

  it("dưới ngưỡng: kết xuất trả thẳng các dòng, thân là bộ lọc", async () => {
    const seen = captureRequests((u, m) => m === "POST" && u.pathname.endsWith("/api-calls/export"));
    renderWithClient(<ApiCallLogPage />);
    await screen.findByRole("table", { name: "Lượt gọi kết nối" }, WAIT);
    fireEvent.change(screen.getByLabelText("Đầu nối"), { target: { value: "tax" } });
    fireEvent.click(screen.getByRole("button", { name: "Lọc" }));
    fireEvent.click(await screen.findByRole("button", { name: "Kết xuất theo bộ lọc" }));
    const dialog = await screen.findByRole("dialog");
    fireEvent.click(within(dialog).getByRole("button", { name: "Kết xuất" }));
    expect(await within(dialog).findByText(/Đã kết xuất 3 lượt gọi/)).toBeInTheDocument();
    expect(await seen[0]!.json()).toEqual({ endpoint_code: "tax" });
  });

  it("chính sách thử lại chưa có trong API: giữ nhãn Đề xuất, chưa chốt", async () => {
    renderWithClient(<ApiCallLogPage />);
    await screen.findByRole("table", { name: "Lượt gọi kết nối" }, WAIT);
    expect(screen.getByText("Đề xuất, chưa chốt")).toBeInTheDocument();
  });
});

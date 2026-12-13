import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import type { ReactElement } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AuditLogPage } from "@/features/admin/audit/AuditLogPage";
import { SyncErrorDetail } from "@/features/admin/integrations/SyncErrorDetail";
import { TemplatePreview } from "@/features/admin/templates/TemplatePreview";
import { UsersPage } from "@/features/admin/users/UsersPage";
import { resetAccessReviewMocks } from "@/mocks/handlers-access-review";
import { resetIntegrationMocks } from "@/mocks/handlers-integrations";
import { MOCK_TEMPLATE_DRAFT } from "@/mocks/handlers-templates";
import { setMockScenarioFromSearch } from "@/mocks/scenario";
import { server } from "@/mocks/node";
import { BASE, envelope } from "@/mocks/respond";
import { http } from "msw";

let search = "";
const replace = vi.fn();
vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace, push: vi.fn() }),
  usePathname: () => "/admin/nhat-ky",
  useSearchParams: () => new URLSearchParams(search),
}));

const ERR = (n: number) => `5e2b0000-0000-4000-8000-${String(n).padStart(12, "0")}`;
const nameOf = (c: string | undefined) => (c === "ilis" ? "VNPT iLIS" : (c ?? "—"));

beforeEach(() => {
  vi.stubEnv("NEXT_PUBLIC_API_MOCKING", "enabled");
  search = "";
  replace.mockReset();
});
afterEach(() => {
  resetAccessReviewMocks();
  resetIntegrationMocks();
});

function renderWithClient(ui: ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}>{ui}</QueryClientProvider>);
}

describe("A-08 rà soát quyền (T2.C5)", () => {
  it("thẻ công dân hiển thị dấu gạch; đợt đã đóng hiện người đóng", async () => {
    setMockScenarioFromSearch("?msw_role=system_admin");
    renderWithClient(<UsersPage />);
    const stat = (await screen.findByText("Công dân đã xác thực VNeID")).closest("div") as HTMLElement;
    expect(within(stat).getByText("—")).toBeInTheDocument();
    expect(await screen.findByText(/đóng 15\/09\/2026 bởi Quản trị giả lập/)).toBeInTheDocument();
  });

  it("ghi nhận rà soát một tài khoản; không có nút cho chính mình", async () => {
    setMockScenarioFromSearch("?msw_role=system_admin");
    renderWithClient(<UsersPage />);
    expect(await screen.findByText("Không tự rà soát tài khoản của mình")).toBeInTheDocument();
    fireEvent.click(await screen.findByRole("button", { name: "Ghi nhận rà soát" }));
    const dialog = await screen.findByRole("dialog");
    fireEvent.click(within(dialog).getByRole("button", { name: "Ghi nhận đã rà soát" }));
    expect(await within(dialog).findByRole("alert")).toHaveTextContent("Chọn kết quả rà soát.");
    fireEvent.click(within(dialog).getByLabelText(/Giữ nguyên quyền/));
    fireEvent.click(within(dialog).getByRole("button", { name: "Ghi nhận đã rà soát" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(await screen.findByText(/Đã rà soát 2\/3 tài khoản/)).toBeInTheDocument();
    // Sau ghi nhận: last_access_review_at mới, tài khoản hiện đã rà soát và không còn nút ghi nhận (T2.C8).
    await waitFor(() => expect(screen.queryByRole("button", { name: "Ghi nhận rà soát" })).toBeNull());
    expect(screen.getAllByText("Đã rà soát")).toHaveLength(2);
  });

  it("trạng thái đã/chưa rà soát theo last_access_review_at so với ngày mở đợt (T2.C8)", async () => {
    setMockScenarioFromSearch("?msw_role=system_admin");
    renderWithClient(<UsersPage />);
    const reviewedRow = (await screen.findByText("Cán bộ giả lập số 5")).closest("tr") as HTMLElement;
    expect(within(reviewedRow).getByText("Đã rà soát")).toBeInTheDocument();
    expect(within(reviewedRow).getByText("03/12/2026")).toBeInTheDocument();
    expect(within(reviewedRow).queryByRole("button", { name: "Ghi nhận rà soát" })).toBeNull();
    // Rà soát ngày 10/09/2026, trước ngày mở đợt 01/12/2026: chưa rà soát trong đợt.
    const pendingRow = screen.getByText("Cán bộ giả lập số 2").closest("tr") as HTMLElement;
    expect(within(pendingRow).getByText("Chưa rà soát")).toBeInTheDocument();
    expect(within(pendingRow).getByRole("button", { name: "Ghi nhận rà soát" })).toBeInTheDocument();
  });

  it("đóng đợt còn tài khoản chưa rà soát thì ghi chú bắt buộc; đóng xong hiện người đóng", async () => {
    setMockScenarioFromSearch("?msw_role=system_admin");
    renderWithClient(<UsersPage />);
    fireEvent.click(await screen.findByRole("button", { name: "Đóng đợt" }));
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getByText(/Còn 2 tài khoản chưa rà soát/)).toBeInTheDocument();
    fireEvent.click(within(dialog).getByRole("button", { name: "Đóng đợt" }));
    expect(await within(dialog).findByRole("alert")).toHaveTextContent(/lý do đóng đợt/);
    fireEvent.change(within(dialog).getByLabelText(/Ghi chú đóng đợt/), { target: { value: "Hai cán bộ đang nghỉ phép dài ngày" } });
    fireEvent.click(within(dialog).getByRole("button", { name: "Đóng đợt" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(await screen.findByText(/bởi Cán bộ giả lập$/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Đóng đợt" })).toBeNull();
  });

  it("lãnh đạo đơn vị không có user.review.open: không có cột rà soát, không có nút đóng đợt", async () => {
    renderWithClient(<UsersPage />);
    expect(await screen.findByText("Cán bộ giả lập số 2")).toBeInTheDocument();
    expect(screen.queryByText("Rà soát quyền")).toBeNull();
    expect(screen.queryByRole("button", { name: "Đóng đợt" })).toBeNull();
  });
});

describe("A-10 lọc nhật ký (T2.C5) và ẩn kết xuất (CC-180)", () => {
  it("không có nút Xuất nhật ký", async () => {
    renderWithClient(<AuditLogPage />);
    expect(await screen.findByRole("table", { name: "Nhật ký kiểm toán" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Xuất nhật ký" })).toBeNull();
  });

  it("IP sai dạng báo lỗi tại ô, không đổi URL; đúng dạng thì ghi lên URL", async () => {
    renderWithClient(<AuditLogPage />);
    const ip = await screen.findByLabelText("Địa chỉ IP hoặc dải CIDR");
    fireEvent.change(ip, { target: { value: "10.0.0.300" } });
    fireEvent.click(screen.getByRole("button", { name: "Lọc" }));
    expect(await screen.findByRole("alert")).toHaveTextContent(/dải CIDR/);
    expect(ip).toHaveAttribute("aria-invalid", "true");
    expect(replace).not.toHaveBeenCalled();
    fireEvent.change(ip, { target: { value: "10.0.0.0/24" } });
    fireEvent.change(screen.getByLabelText("Mã đối tượng"), { target: { value: "GL-HS-2026-0005" } });
    fireEvent.click(screen.getByRole("button", { name: "Lọc" }));
    expect(replace).toHaveBeenCalledWith(expect.stringMatching(/doi_tuong=GL-HS-2026-0005.*ip=10.0.0.0%2F24/), { scroll: false });
  });

  it("đọc bộ lọc từ URL và lọc theo loại người thực hiện", async () => {
    search = "?ngay=2026-12-13&nguoi=unknown";
    renderWithClient(<AuditLogPage />);
    expect(await screen.findByText("Đăng nhập thất bại")).toBeInTheDocument();
    expect(screen.queryByText("Duyệt hồ sơ")).toBeNull();
    expect((screen.getByLabelText("Loại người thực hiện") as HTMLSelectElement).value).toBe("unknown");
  });
});

describe("A-11 ghi mốc quyết định và hành động theo mã lỗi (T2.C6, T2.C7, T2.C8)", () => {
  it("có quyết định mà anchor null: chưa đọc được trạng thái, không phải đang chờ, không mã", async () => {
    renderWithClient(<SyncErrorDetail id={ERR(7)} endpointName={nameOf} onClose={() => undefined} />);
    expect(await screen.findByText("Chưa đọc được trạng thái ghi mốc")).toBeInTheDocument();
    expect(screen.queryByText("Đang chờ ghi mốc")).toBeNull();
    expect(document.body.textContent).not.toMatch(/0x[0-9a-f]{8,}/i);
  });

  it("bằng chứng ghi mốc mở theo id dòng nhật ký quyết định", async () => {
    renderWithClient(<SyncErrorDetail id={ERR(6)} endpointName={nameOf} onClose={() => undefined} />);
    expect(await screen.findByText(ERR(906))).toBeInTheDocument();
    fireEvent.click(await screen.findByRole("button", { name: "Xem bằng chứng ghi mốc" }));
    expect(await screen.findByText("Mã băm bản ghi")).toBeInTheDocument();
  });

  it("cán bộ xác thực chỉ có audit.read_own: quyết định của người khác không có nút, báo không có quyền xem (CC-187)", async () => {
    setMockScenarioFromSearch("?msw_role=verification_officer");
    renderWithClient(<SyncErrorDetail id={ERR(6)} endpointName={nameOf} onClose={() => undefined} />);
    expect(await screen.findByText(ERR(906))).toBeInTheDocument();
    expect(await screen.findByText("Không có quyền xem bằng chứng ghi mốc của quyết định này.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Xem bằng chứng ghi mốc" })).toBeNull();
  });

  it("cán bộ xác thực mở được bằng chứng quyết định của chính mình (audit.read_own, T2.C8)", async () => {
    setMockScenarioFromSearch("?msw_role=verification_officer");
    renderWithClient(<SyncErrorDetail id={ERR(8)} endpointName={nameOf} onClose={() => undefined} />);
    fireEvent.click(await screen.findByLabelText(/Không cần sửa ở đâu/));
    fireEvent.change(screen.getByLabelText(/Ghi chú căn cứ/), { target: { value: "Đợt đồng bộ sau đã khớp số Giấy chứng nhận." } });
    fireEvent.click(screen.getByRole("button", { name: "Ghi quyết định xử lý" }));
    fireEvent.click(await screen.findByRole("button", { name: "Xem bằng chứng ghi mốc" }));
    expect(await screen.findByText(/đã nối chuỗi băm nội bộ/)).toBeInTheDocument();
  });

  it("máy chủ trả 404 cho bằng chứng: báo không có quyền xem, không hiện mã", async () => {
    server.use(http.get(`${BASE}/admin/audit-logs/:id/proof`, () => envelope(404, "NOT_FOUND", "Không tìm thấy đối tượng.")));
    renderWithClient(<SyncErrorDetail id={ERR(6)} endpointName={nameOf} onClose={() => undefined} />);
    fireEvent.click(await screen.findByRole("button", { name: "Xem bằng chứng ghi mốc" }));
    expect(await screen.findByRole("alert")).toHaveTextContent("Không có quyền xem bằng chứng ghi mốc của quyết định này.");
    expect(screen.queryByText("Mã băm bản ghi")).toBeNull();
  });

  it("không tìm thấy GCN có ba hành động, chọn không xử lý thì bản ghi chuyển đã bỏ qua và đang chờ ghi mốc", async () => {
    renderWithClient(<SyncErrorDetail id={ERR(8)} endpointName={nameOf} onClose={() => undefined} />);
    expect(await screen.findAllByRole("radio")).toHaveLength(3);
    fireEvent.click(screen.getByLabelText(/Không cần sửa ở đâu/));
    fireEvent.change(screen.getByLabelText(/Ghi chú căn cứ/), { target: { value: "Đợt đồng bộ sau đã khớp số Giấy chứng nhận." } });
    fireEvent.click(screen.getByRole("button", { name: "Ghi quyết định xử lý" }));
    expect(await screen.findByText("Đã ghi quyết định xử lý")).toBeInTheDocument();
    const outcome = screen.getByRole("status");
    expect(within(outcome).getByText("Đã bỏ qua")).toBeInTheDocument();
    expect(within(outcome).getByText("Đang chờ ghi mốc")).toBeInTheDocument();
  });

  it("yêu cầu đối chiếu của công dân: cột Công dân khai, không hiện khoá nguồn", async () => {
    renderWithClient(<SyncErrorDetail id={ERR(9)} endpointName={nameOf} onClose={() => undefined} />);
    const compare = await screen.findByRole("region", { name: "Đối chiếu giá trị" });
    expect(within(compare).getByRole("columnheader", { name: "Công dân khai" })).toBeInTheDocument();
    expect(within(compare).getByText("Ghi chú của công dân")).toBeInTheDocument();
    expect(within(compare).queryByText("source")).toBeNull();
  });

  it("bản ghi do đồng bộ phát hiện (không có reconcile_request_id): cột Theo sàn", async () => {
    renderWithClient(<SyncErrorDetail id={ERR(7)} endpointName={nameOf} onClose={() => undefined} />);
    const compare = await screen.findByRole("region", { name: "Đối chiếu giá trị" });
    expect(within(compare).getByRole("columnheader", { name: "Theo sàn" })).toBeInTheDocument();
    expect(within(compare).queryByRole("columnheader", { name: "Công dân khai" })).toBeNull();
  });
});

describe("xem thử mẫu thông báo (T2.C5)", () => {
  it("thiếu placeholder: lỗi hiện tại đúng ô, không có lỗi chung", async () => {
    setMockScenarioFromSearch("?msw_role=system_admin");
    const d = MOCK_TEMPLATE_DRAFT;
    renderWithClient(<TemplatePreview templateCode={d.code} draftId={d.draft_id} placeholders={d.placeholders} initialSample={{ case_code: "GL-HS-0001" }} />);
    fireEvent.click(screen.getByRole("button", { name: "Xem thử" }));
    const reason = await screen.findByLabelText("{{reject_reason}}");
    await waitFor(() => expect(reason).toHaveAttribute("aria-invalid", "true"));
    expect(screen.getByLabelText("{{legal_basis}}")).toHaveAttribute("aria-invalid", "true");
    expect(screen.getByLabelText("{{case_code}}")).toHaveAttribute("aria-invalid", "false");
    expect(screen.getAllByRole("alert")).toHaveLength(2);
    fireEvent.change(reason, { target: { value: "Thiếu giấy tờ (giả lập)" } });
    fireEvent.change(screen.getByLabelText("{{legal_basis}}"), { target: { value: "Điều giả lập" } });
    fireEvent.click(screen.getByRole("button", { name: "Xem thử" }));
    expect(await screen.findByText("Hồ sơ GL-HS-0001 không được chấp thuận")).toBeInTheDocument();
  });
});

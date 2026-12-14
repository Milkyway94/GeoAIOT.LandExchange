import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import type { ReactElement } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { IntegrationsPage } from "@/features/admin/integrations/IntegrationsPage";
import { SyncErrorDetail } from "@/features/admin/integrations/SyncErrorDetail";
import { RunSyncButton } from "@/features/admin/integrations/SyncJobs";
import { ParcelsPage, SYNC_QUEUE_HREF } from "@/features/admin/parcels/ParcelsPage";
import { resetIntegrationMocks } from "@/mocks/handlers-integrations";
import { setMockScenarioFromSearch } from "@/mocks/scenario";

let search = "";
const replace = vi.fn();
vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace, push: vi.fn() }),
  usePathname: () => "/admin/tich-hop",
  useSearchParams: () => new URLSearchParams(search),
}));

const ERR = (n: number) => `5e2b0000-0000-4000-8000-${String(n).padStart(12, "0")}`;
const nameOf = (c: string | undefined) => (c === "ilis" ? "VNPT iLIS" : c ?? "—");

beforeEach(() => {
  vi.stubEnv("NEXT_PUBLIC_API_MOCKING", "enabled");
  search = "";
  replace.mockReset();
});
afterEach(() => resetIntegrationMocks());

function renderWithClient(ui: ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}>{ui}</QueryClientProvider>);
}

describe("A-11 Tích hợp hệ thống", () => {
  it("đầu nối chưa kết nối hiện dấu gạch ở độ trễ, hàng đợi nhóm theo mã lỗi", async () => {
    renderWithClient(<IntegrationsPage />);
    const table = await screen.findByRole("table", { name: "Trạng thái các đầu nối" });
    const court = within(table).getByText("Toà án nhân dân").closest("tr") as HTMLElement;
    expect(within(court).getByText("Chưa kết nối")).toBeInTheDocument();
    expect(within(court).getAllByText("—").length).toBeGreaterThan(0);
    expect(within(court).queryByText(/0 ms/)).toBeNull();
    expect(await screen.findByText("Chọn đơn vị")).toBeInTheDocument();
    expect(screen.getByText("Gán thủ công")).toBeInTheDocument();
    expect(await screen.findByText("203-GL-2026")).toBeInTheDocument();
    expect(screen.getByText("Hai đầu nối còn thiếu")).toBeInTheDocument();
  });

  it("bấm nút của nhóm thì lọc theo mã lỗi trên URL", async () => {
    renderWithClient(<IntegrationsPage />);
    fireEvent.click(await screen.findByText("Chọn đơn vị"));
    expect(replace).toHaveBeenCalledWith("/admin/tich-hop?ma_loi=e_addr_unresolved", { scroll: false });
  });

  it("quản trị hệ thống không xem được hàng đợi lỗi (ràng buộc 9) nhưng vẫn thấy trạng thái đầu nối", async () => {
    setMockScenarioFromSearch("?msw_role=system_admin");
    renderWithClient(<IntegrationsPage />);
    expect(await screen.findByText(/Bạn không có quyền xem hàng đợi lỗi đồng bộ/)).toBeInTheDocument();
    expect(screen.getByText(/Quản trị hệ thống không xem nội dung hồ sơ nghiệp vụ/)).toBeInTheDocument();
    expect((await screen.findAllByText("VNPT iLIS")).length).toBeGreaterThan(0);
    expect(screen.queryByText("203-GL-2026")).toBeNull();
  });

  it("lỗi máy chủ thì báo lỗi theo khối, có nút thử lại", async () => {
    setMockScenarioFromSearch("?msw=error");
    renderWithClient(<IntegrationsPage />);
    expect(await screen.findByText(/Không tải được khối “Trạng thái các đầu nối”/)).toBeInTheDocument();
    expect(screen.getAllByRole("button", { name: "Thử lại" }).length).toBeGreaterThan(0);
  });

  it("hàng đợi rỗng thì nói rõ", async () => {
    setMockScenarioFromSearch("?msw=empty");
    renderWithClient(<IntegrationsPage />);
    expect(await screen.findByText("Hàng đợi lỗi đồng bộ đang trống")).toBeInTheDocument();
  });
});

describe("chi tiết và quyết định xử lý lỗi", () => {
  it("lệch chủ: bảng đối chiếu, hai lựa chọn, ghi chú bắt buộc, sau quyết định đang chờ ghi mốc", async () => {
    renderWithClient(<SyncErrorDetail id={ERR(1)} endpointName={nameOf} onClose={() => undefined} />);
    const compare = await screen.findByRole("region", { name: "Đối chiếu giá trị" });
    expect(within(compare).getByText("Công dân giả lập D1")).toBeInTheDocument();
    expect(await screen.findAllByRole("radio")).toHaveLength(2);
    fireEvent.click(screen.getByRole("button", { name: "Ghi quyết định xử lý" }));
    expect(await screen.findByText("Chọn cách xử lý lệch dữ liệu.")).toBeInTheDocument();
    fireEvent.click(screen.getByLabelText(/Lấy theo VNPT iLIS/));
    fireEvent.change(screen.getByLabelText(/Ghi chú căn cứ/), { target: { value: "ngắn" } });
    fireEvent.click(screen.getByRole("button", { name: "Ghi quyết định xử lý" }));
    expect(await screen.findByRole("alert")).toHaveTextContent(/tối thiểu 10 ký tự/);
    fireEvent.change(screen.getByLabelText(/Ghi chú căn cứ/), { target: { value: "Đã đối chiếu hồ sơ thừa kế, iLIS đúng." } });
    fireEvent.click(screen.getByLabelText(/Mở lại giao dịch thửa đất/));
    fireEvent.click(screen.getByRole("button", { name: "Ghi quyết định xử lý" }));
    expect(await screen.findByText("Đã ghi quyết định xử lý")).toBeInTheDocument();
    expect(screen.getByText("Đang chờ ghi mốc")).toBeInTheDocument();
    expect(document.body.textContent).not.toMatch(/0x[0-9a-f]{8,}/i);
  });

  it("địa chỉ chưa xác định: chỉ chọn trong danh sách ứng viên", async () => {
    renderWithClient(<SyncErrorDetail id={ERR(4)} endpointName={nameOf} onClose={() => undefined} />);
    const radios = await screen.findAllByRole("radio");
    expect(radios).toHaveLength(2);
    expect(screen.getByLabelText(/Phường Tân An/)).toBeInTheDocument();
    expect(screen.getByLabelText(/Phường Ninh Kiều/)).toBeInTheDocument();
    expect(document.querySelector('input[type="text"]')).toBeNull();
  });

  it("lỗi Kho bạc: không mở quyết định, nêu lý do", async () => {
    renderWithClient(<SyncErrorDetail id={ERR(5)} endpointName={nameOf} onClose={() => undefined} />);
    expect(await screen.findByText(/Gán thủ công khoản nộp tiền làm ở màn Tài chính và đặt cọc/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Ghi quyết định xử lý" })).toBeDisabled();
  });

  it("bản ghi đã xử lý hiện quyết định đã ghi, không có biểu mẫu", async () => {
    renderWithClient(<SyncErrorDetail id={ERR(6)} endpointName={nameOf} onClose={() => undefined} />);
    expect(await screen.findByText("Quyết định đã ghi")).toBeInTheDocument();
    expect(screen.getByText("Cán bộ giả lập số 2 · Chi nhánh Văn phòng Đăng ký đất đai khu vực I")).toBeInTheDocument();
    expect(screen.queryByRole("radio")).toBeNull();
  });
});

describe("chạy đồng bộ thủ công", () => {
  it("tạo phiên ilis_delta, hiện trạng thái thật trả về", async () => {
    renderWithClient(<RunSyncButton />);
    await waitFor(() => expect(screen.getByRole("button", { name: "Chạy đồng bộ thủ công" })).toBeEnabled());
    fireEvent.click(screen.getByRole("button", { name: "Chạy đồng bộ thủ công" }));
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getAllByRole("radio")).toHaveLength(2);
    fireEvent.click(within(dialog).getByRole("button", { name: "Chạy đồng bộ" }));
    expect(await within(dialog).findByText("Đã tạo phiên đồng bộ")).toBeInTheDocument();
    expect(within(dialog).getByText(/Đang chờ chạy/)).toBeInTheDocument();
  });

  it("không có quyền parcel.sync.trigger thì vô hiệu kèm lý do", async () => {
    setMockScenarioFromSearch("?msw_role=receiving_officer");
    renderWithClient(<RunSyncButton />);
    expect(await screen.findByText("Tài khoản chưa được cấp quyền chạy đồng bộ thủ công.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Chạy đồng bộ thủ công" })).toBeDisabled();
  });

  it("iLIS lỗi thì vô hiệu và nêu thời điểm đồng bộ thành công cuối", async () => {
    renderWithClient(<RunSyncButton ilisDown={{ lastSyncAt: "2026-12-08T14:00:00+07:00" }} />);
    expect(await screen.findByText(/Kết nối VNPT iLIS đang lỗi. Đồng bộ thành công lần cuối: .*08\/12\/2026/)).toBeInTheDocument();
  });
});

describe("A-06 nối sang hàng đợi", () => {
  it("thẻ iLIS dẫn sang hàng đợi lỗi lọc theo đầu nối iLIS", async () => {
    renderWithClient(<ParcelsPage />);
    const link = await screen.findByRole("link", { name: /Xem hàng đợi lỗi đồng bộ/ });
    expect(link).toHaveAttribute("href", SYNC_QUEUE_HREF);
    expect(SYNC_QUEUE_HREF).toMatch(/^\/admin\/tich-hop\?dau_noi=ilis/);
  });
});

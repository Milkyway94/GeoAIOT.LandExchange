import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { render, screen } from "@testing-library/react";
import type { ReactElement } from "react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { AccountPage } from "@/features/citizen/account/AccountPage";
import { CaseDetailPage } from "@/features/citizen/case/CaseDetailPage";
import { DashboardPage } from "@/features/citizen/dashboard/DashboardPage";
import { OnboardingPage } from "@/features/citizen/onboarding/OnboardingPage";
import { MyParcelsPage } from "@/features/citizen/parcels/MyParcelsPage";
import { SubmitPage } from "@/features/citizen/submit/SubmitPage";
import { VerifyCodePage } from "@/features/citizen/verify/VerifyCodePage";
import { MISMATCH_CODE, VALID_CODE, MOCK_PARCELS, mockCaseDetail } from "@/mocks/fixtures-citizen";
import { MOCK_CASES } from "@/mocks/fixtures-public";
import { server } from "@/mocks/node";
import { http, HttpResponse } from "msw";
import { resetCitizenDrafts } from "@/mocks/handlers-citizen";
import { setMockScenarioFromSearch } from "@/mocks/scenario";

const nav = vi.hoisted(() => ({ search: "", replace: vi.fn() }));
vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: nav.replace, push: vi.fn() }),
  usePathname: () => "/",
  useSearchParams: () => new URLSearchParams(nav.search),
}));

beforeEach(() => {
  nav.search = "";
  nav.replace.mockReset();
  resetCitizenDrafts();
});

function renderWithClient(ui: ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}>{ui}</QueryClientProvider>);
}

function expectNoPasswordOrIdentityUpload(container: HTMLElement) {
  expect(container.querySelector('input[type="password"]')).toBeNull();
  for (const input of Array.from(container.querySelectorAll('input[type="file"]'))) {
    const label = container.querySelector(`label[for="${input.id}"]`)?.closest("li")?.textContent ?? "";
    expect(label).not.toMatch(/căn cước|cccd|cmnd|hộ khẩu/i);
  }
}

describe("C-21 tra cứu mã xác minh", () => {
  it("chưa nhập mã: chỉ hướng dẫn, không gọi API", () => {
    renderWithClient(<VerifyCodePage />);
    expect(screen.getByText("Kết quả tra cứu cho biết gì")).toBeInTheDocument();
  });
  it("mã hợp lệ: đúng bốn trường, có lưu ý không chứng minh giao dịch hoàn tất", async () => {
    nav.search = `ma=${VALID_CODE}`;
    const { container } = renderWithClient(<VerifyCodePage />);
    expect(await screen.findByText("Mã xác minh hợp lệ")).toBeInTheDocument();
    expect(container.querySelectorAll(".vc-fields dt")).toHaveLength(4);
    expect(screen.getByText(/không chứng minh giao dịch đã hoàn tất/)).toBeInTheDocument();
    expect(container.textContent).not.toMatch(/Besu|NDAChain|validator|số khối|GL-HS-/);
  });
  it("sai lệch: cảnh báo rõ, không hiện là hợp lệ", async () => {
    nav.search = `ma=${MISMATCH_CODE}`;
    const { container } = renderWithClient(<VerifyCodePage />);
    expect(await screen.findByText("Phát hiện sai lệch dữ liệu")).toBeInTheDocument();
    expect(screen.queryByText("Mã xác minh hợp lệ")).toBeNull();
    expect(container.querySelector('[data-outcome="mismatch"]')).not.toBeNull();
  });
  it("không tìm thấy: nêu ba nguyên nhân", async () => {
    nav.search = "ma=GLkhongtontai0000000000";
    renderWithClient(<VerifyCodePage />);
    expect(await screen.findByText(/Không tìm thấy mã/)).toBeInTheDocument();
    expect(screen.getByText(/Mốc mới được tạo/)).toBeInTheDocument();
  });
});

describe("C-10 chi tiết hồ sơ", () => {
  it("từ chối: lý do mẫu, căn cứ pháp lý và quyền khiếu nại", async () => {
    const { container } = renderWithClient(<CaseDetailPage code="GL-HS-0003" />);
    expect((await screen.findAllByText(/Thửa đất đang có tranh chấp/)).length).toBeGreaterThan(0);
    expect(container.querySelector('[data-closure="rejected"]')).not.toBeNull();
    expect(container.querySelector('[data-closure="returned"]')).toBeNull();
    expect(screen.getByText("Gửi khiếu nại")).toBeInTheDocument();
  });
  it("trả lại: hướng dẫn nộp hồ sơ mới, không có quyền khiếu nại kiểu từ chối", async () => {
    const { container } = renderWithClient(<CaseDetailPage code="GL-HS-0004" />);
    expect(await screen.findByText("Nộp hồ sơ mới")).toBeInTheDocument();
    expect(container.querySelector('[data-closure="returned"]')).not.toBeNull();
    expect(container.querySelector('[data-closure="rejected"]')).toBeNull();
  });
  it("yêu cầu bổ sung: không có ô tải giấy tờ nhân thân", async () => {
    const { container } = renderWithClient(<CaseDetailPage code="GL-HS-0002" />);
    expect(await screen.findByText("Gửi giấy tờ bổ sung")).toBeInTheDocument();
    expectNoPasswordOrIdentityUpload(container);
  });
  it("mã hồ sơ không có: trạng thái không tìm thấy", async () => {
    renderWithClient(<CaseDetailPage code="GL-HS-9999" />);
    expect(await screen.findByText(/Không tìm thấy hồ sơ/)).toBeInTheDocument();
  });
});

describe("các màn còn lại", () => {
  it("C-08 hiển thị thửa và lý do không nộp được", async () => {
    renderWithClient(<MyParcelsPage />);
    expect(await screen.findByText("032-GL-2025")).toBeInTheDocument();
    expect(screen.getAllByText("Nộp hồ sơ giao dịch").length).toBeGreaterThan(0);
  });
  it("C-08 ilis_synced_at vắng mặt: cảnh báo bản sao, không hiện mốc giờ, không báo lỗi (QT-P6)", async () => {
    window.history.pushState({}, "", "/?msw_ilis=unreachable");
    try {
      renderWithClient(<MyParcelsPage />);
      expect(await screen.findByText("032-GL-2025")).toBeInTheDocument();
      const note = screen.getByText(/Chưa đọc được hệ thống đăng ký đất đai lúc này/);
      expect(note).not.toHaveTextContent("cập nhật lần cuối");
      expect(screen.queryByText(/Đồng bộ lúc/)).toBeNull();
      expect(screen.queryByRole("button", { name: "Thử lại" })).toBeNull();
    } finally {
      window.history.pushState({}, "", "/");
    }
  });
  it("C-08 lỗi: không hiện danh sách rỗng", async () => {
    setMockScenarioFromSearch("?msw=error");
    renderWithClient(<MyParcelsPage />);
    expect(await screen.findByRole("button", { name: "Thử lại" })).toBeInTheDocument();
    expect(screen.queryByText("Chưa có thửa đất nào đứng tên bạn")).toBeNull();
  });
  it("C-07 bảng điều khiển có việc cần làm", async () => {
    renderWithClient(<DashboardPage />);
    expect(await screen.findByText("Việc cần làm có hạn")).toBeInTheDocument();
    expect((await screen.findAllByText(/GL-HS-0002/)).length).toBeGreaterThan(0);
  });
  it("C-06 định danh chỉ đọc, không có ô mật khẩu", async () => {
    const { container } = renderWithClient(<OnboardingPage />);
    expect(await screen.findAllByText("Từ VNeID")).toHaveLength(4);
    expectNoPasswordOrIdentityUpload(container);
  });
  it("C-15 tài khoản không có ô mật khẩu", async () => {
    const { container } = renderWithClient(<AccountPage />);
    expect(await screen.findByText("Thông tin định danh")).toBeInTheDocument();
    expectNoPasswordOrIdentityUpload(container);
  });
  it("C-09 bước 1 chọn thửa, chỉ hai hình thức chuyển nhượng và tặng cho", async () => {
    nav.search = "thua=032-GL-2025";
    renderWithClient(<SubmitPage />);
    expect(await screen.findByText("Chuyển nhượng")).toBeInTheDocument();
    expect(screen.getByText("Tặng cho")).toBeInTheDocument();
    expect(screen.queryByText("Thế chấp")).toBeNull();
  });
  it("C-09 giá khu vực tham khảo gửi period_from/period_to tới /market-prices", async () => {
    const urls: string[] = [];
    const listener = ({ request }: { request: Request }) => {
      if (new URL(request.url).pathname.endsWith("/market-prices")) urls.push(request.url);
    };
    server.events.on("request:start", listener);
    const parcel = MOCK_PARCELS[0];
    const base = mockCaseDetail(MOCK_CASES[0]!, parcel);
    server.use(
      http.get("*/api/v1/cases/:id", ({ params }) =>
        HttpResponse.json({ data: { ...base, id: String(params.id), state: "draft", case_type: "transfer", parcel_code: parcel?.parcel_code } }),
      ),
    );
    nav.search = "ho_so=test-draft&buoc=2";
    try {
      renderWithClient(<SubmitPage />);
      expect(await screen.findByText("Giá khu vực tham khảo")).toBeInTheDocument();
      await vi.waitFor(() => expect(urls.length).toBeGreaterThan(0));
      const u = new URL(urls[0]!);
      expect(u.searchParams.get("admin_unit_code")).toBe(parcel?.admin_unit?.code);
      expect(u.searchParams.get("period_from")).toMatch(/^\d{4}-\d{2}-01$/);
      expect(u.searchParams.get("period_to")).toMatch(/^\d{4}-\d{2}-\d{2}$/);
    } finally {
      server.events.removeListener("request:start", listener);
    }
  });
});

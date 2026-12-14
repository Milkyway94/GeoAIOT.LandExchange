import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, within } from "@testing-library/react";
import type { ReactElement } from "react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { AnchorBlock } from "@/features/admin/common/AnchorBlock";
import { Article55Panel } from "@/features/admin/common/Article55Panel";
import { RejectDialog } from "@/features/admin/verify/DecisionDialogs";
import { VerifyPage } from "@/features/admin/verify/VerifyPage";
import { CaseDetailPage } from "@/features/admin/cases/CaseDetailPage";
import { ParcelsPage } from "@/features/admin/parcels/ParcelsPage";
import { mockVerification } from "@/mocks/fixtures-admin";
import { setMockScenarioFromSearch } from "@/mocks/scenario";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
  usePathname: () => "/admin",
  useSearchParams: () => new URLSearchParams(""),
}));

beforeEach(() => {
  vi.stubEnv("NEXT_PUBLIC_API_MOCKING", "enabled");
});

function renderWithClient(ui: ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}>{ui}</QueryClientProvider>);
}

const TARGET = { id: "7c1a0000-0000-4000-8000-000000000001", caseCode: "GL-HS-2026-0001", version: 4 };

describe("hộp thoại từ chối", () => {
  it("chỉ có lựa chọn mẫu kèm căn cứ, không có ô nhập lý do tự do", async () => {
    renderWithClient(<RejectDialog target={TARGET} onClose={() => undefined} onDone={() => undefined} />);
    const dialog = await screen.findByRole("dialog");
    await within(dialog).findByText("Đất đang có tranh chấp");
    expect(within(dialog).getAllByRole("radio")).toHaveLength(5);
    expect(dialog.querySelectorAll("textarea, input[type=text], input:not([type])")).toHaveLength(0);
    expect(within(dialog).getByText(/Căn cứ: Khoản 2 Điều 55/)).toBeInTheDocument();
  });

  it("bấm từ chối khi chưa chọn thì báo lỗi, không gửi", async () => {
    const onDone = vi.fn();
    renderWithClient(<RejectDialog target={TARGET} onClose={() => undefined} onDone={onDone} />);
    const dialog = await screen.findByRole("dialog");
    await within(dialog).findByText("Đất đang có tranh chấp");
    fireEvent.click(within(dialog).getByRole("button", { name: /Ký số và từ chối/ }));
    expect(await within(dialog).findByRole("alert")).toHaveTextContent(/lý do theo mẫu/);
    expect(onDone).not.toHaveBeenCalled();
  });

  it("chọn mẫu rồi gửi thì nhận kết quả có căn cứ, thời hạn khiếu nại và đang chờ ghi mốc", async () => {
    const onDone = vi.fn();
    renderWithClient(<RejectDialog target={TARGET} onClose={() => undefined} onDone={onDone} />);
    const dialog = await screen.findByRole("dialog");
    fireEvent.click(await within(dialog).findByLabelText(/Đất đang có tranh chấp/));
    fireEvent.click(within(dialog).getByRole("button", { name: /Ký số và từ chối/ }));
    await vi.waitFor(() => expect(onDone).toHaveBeenCalled(), { timeout: 5000 });
    const lines = (onDone.mock.calls[0]?.[0] as { lines: string[] }).lines.join(" ");
    expect(lines).toMatch(/Khoản 2 Điều 55/);
    expect(lines).toMatch(/30 ngày/);
    expect(lines).toMatch(/đang chờ ghi mốc/);
  });
});

describe("khối Điều 55 và ghi mốc", () => {
  it("bốn khoản đếm trên 4, kiểm bổ sung ở khối riêng", () => {
    const v = mockVerification("7c1a0000-0000-4000-8000-000000000001");
    render(<Article55Panel conditions={v.conditions} supplementary={v.supplementary_checks} />);
    expect(screen.getByText("3/4 đạt")).toBeInTheDocument();
    expect(screen.getByText(/Chưa xác định, cán bộ kiểm thủ công/)).toBeInTheDocument();
    const supp = screen.getByLabelText("Kiểm bổ sung, không thuộc Điều 55");
    expect(within(supp).getByText("5. Không bị hạn chế quyền")).toBeInTheDocument();
  });

  it("đang chờ thì không hiện mã và không có nút nào", () => {
    const { container } = render(<AnchorBlock anchor={{ id: "a", network: "besu", status: "submitted", tx_hash: "0xdeadbeef" }} />);
    expect(screen.getByText("Đang chờ ghi mốc")).toBeInTheDocument();
    expect(container.textContent).not.toContain("0xdeadbeef");
    expect(container.querySelectorAll("button, input")).toHaveLength(0);
  });
});

describe("màn xác thực và chi tiết", () => {
  it("còn khoản kiểm thủ công thì nút duyệt bị vô hiệu kèm lý do", async () => {
    setMockScenarioFromSearch("?msw_role=verification_officer");
    renderWithClient(<VerifyPage caseCode="GL-HS-2026-0001" />);
    const approve = await screen.findByRole("button", { name: "Duyệt hồ sơ" });
    expect(approve).toBeDisabled();
    expect(screen.getByText(/chờ kết luận thủ công/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Từ chối" })).toBeEnabled();
  });

  it("quản trị hệ thống không xem được nội dung hồ sơ", async () => {
    setMockScenarioFromSearch("?msw_role=system_admin");
    renderWithClient(<CaseDetailPage caseCode="GL-HS-2026-0001" />);
    expect(await screen.findByText(/không có quyền/i)).toBeInTheDocument();
    expect(screen.queryByText("Công dân giả lập A")).toBeNull();
  });

  it("chi tiết hồ sơ hiện trạng thái đang chờ ghi mốc và cảnh báo địa chỉ cũ", async () => {
    renderWithClient(<CaseDetailPage caseCode="GL-HS-2026-0001" />);
    expect(await screen.findByText("Đang chờ ghi mốc")).toBeInTheDocument();
    expect(screen.getByText(/GCN ghi địa chỉ theo đơn vị hành chính trước 01\/7\/2025/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "In hồ sơ" })).toBeDisabled();
  });

  it("A-06 không có công tắc tắt điều kiện Điều 55", async () => {
    const { container } = renderWithClient(<ParcelsPage />);
    await screen.findByText("148-GL-2026");
    expect(container.querySelectorAll('input[type="checkbox"], [role="switch"]')).toHaveLength(0);
    expect(screen.getAllByText("Luôn áp dụng")).toHaveLength(5);
  });
});

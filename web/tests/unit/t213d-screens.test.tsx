import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, within } from "@testing-library/react";
import type { ReactElement } from "react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { ReleaseDialog } from "@/features/admin/restrictions/RestrictionDialogs";
import { SignerBindingsDialog } from "@/features/admin/users/SignerBindingsDialog";
import { LeaderApproveDialog, RejectDialog } from "@/features/admin/verify/DecisionDialogs";
import { CaseSubmitSigning } from "@/features/citizen/shared/CaseSubmitSigning";
import { MOCK_RESTRICTIONS, MOCK_USERS } from "@/mocks/fixtures-admin";
import { setMockScenarioFromSearch, setMockSigningOutcome } from "@/mocks/scenario";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
  usePathname: () => "/admin",
  useSearchParams: () => new URLSearchParams(""),
}));

beforeEach(() => {
  vi.stubEnv("NEXT_PUBLIC_API_MOCKING", "enabled");
});

const WAIT = { timeout: 6000 };

function renderWithClient(ui: ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}>{ui}</QueryClientProvider>);
}

const TARGET = { id: "7c1a0000-0000-4000-8000-000000000001", caseCode: "GL-HS-2026-0001", version: 4 };

async function openReject(onDone = vi.fn()) {
  renderWithClient(<RejectDialog target={TARGET} onClose={() => undefined} onDone={onDone} />);
  const dialog = await screen.findByRole("dialog");
  fireEvent.click(await within(dialog).findByLabelText(/Đất đang có tranh chấp/));
  fireEvent.click(within(dialog).getByRole("button", { name: /Ký số và từ chối/ }));
  return dialog;
}

describe("UI-11 ký từ xa của cán bộ (QT-SR9)", () => {
  it("đang chờ: hiện chờ xác nhận trên ứng dụng ký số kèm thời gian còn lại; dừng chờ thì giữ lựa chọn", async () => {
    setMockSigningOutcome("pending");
    const onDone = vi.fn();
    const dialog = await openReject(onDone);
    expect(await within(dialog).findByText("Đang chờ xác nhận trên ứng dụng ký số")).toBeInTheDocument();
    expect(within(dialog).getByText(/Thời gian còn lại/)).toHaveTextContent(/[45]:\d\d/);
    expect(within(dialog).getByRole("status")).toHaveTextContent("“Từ chối hồ sơ GL-HS-2026-0001”");
    fireEvent.click(within(dialog).getByRole("button", { name: "Dừng chờ ký" }));
    expect(await within(dialog).findByText(/Đã dừng chờ xác nhận ký/)).toBeInTheDocument();
    expect(within(dialog).getByLabelText(/Đất đang có tranh chấp/)).toBeChecked();
    expect(onDone).not.toHaveBeenCalled();
  });

  it("chưa được khai chứng thư (422): nêu rõ đề nghị quản trị hệ thống khai, không đóng hộp thoại", async () => {
    setMockSigningOutcome("not_registered");
    const onDone = vi.fn();
    const dialog = await openReject(onDone);
    expect(await within(dialog).findByText("Chưa có chứng thư số để ký")).toBeInTheDocument();
    expect(within(dialog).getByText(/Đề nghị quản trị hệ thống khai chứng thư/)).toBeInTheDocument();
    expect(onDone).not.toHaveBeenCalled();
  });

  it("người ký từ chối trên thiết bị rồi ký lại bằng yêu cầu mới thì gửi được", async () => {
    setMockSigningOutcome("declined");
    const onDone = vi.fn();
    const dialog = await openReject(onDone);
    expect(await within(dialog).findByText(/bị từ chối trên ứng dụng ký số/, undefined, WAIT)).toBeInTheDocument();
    setMockSigningOutcome("signed");
    fireEvent.click(await within(dialog).findByRole("button", { name: /Ký số và từ chối/ }));
    await vi.waitFor(() => expect(onDone).toHaveBeenCalled(), WAIT);
  });

  it("hết hạn chưa xác nhận: báo hết hạn, cho ký lại", async () => {
    setMockSigningOutcome("expired");
    const dialog = await openReject();
    expect(await within(dialog).findByText(/đã hết hạn mà chưa được xác nhận/, undefined, WAIT)).toBeInTheDocument();
    expect(await within(dialog).findByRole("button", { name: /Ký số và từ chối/ })).toBeEnabled();
  });

  it("thao tác trả 403 AUTH_SIGNATURE_INVALID: hiện câu theo bảng mã lỗi, hộp thoại giữ nguyên", async () => {
    setMockSigningOutcome("invalid");
    const onDone = vi.fn();
    const dialog = await openReject(onDone);
    expect(await within(dialog).findByText("Chữ ký số không hợp lệ. Vui lòng kiểm tra chứng thư số và ký lại.", undefined, WAIT)).toBeInTheDocument();
    expect(onDone).not.toHaveBeenCalled();
  });

  it("lãnh đạo duyệt cấp hai ký case.leader_approve và gửi được", async () => {
    const onDone = vi.fn();
    renderWithClient(<LeaderApproveDialog target={TARGET} onClose={() => undefined} onDone={onDone} />);
    fireEvent.click(await screen.findByRole("button", { name: "Ký số và duyệt cấp hai" }));
    await vi.waitFor(() => expect(onDone).toHaveBeenCalled(), WAIT);
  });

  it("gỡ chặn ký restriction.release với If-Match của văn bản", async () => {
    const onDone = vi.fn();
    const restriction = MOCK_RESTRICTIONS[0];
    if (!restriction) throw new Error("thiếu dữ liệu giả lập");
    renderWithClient(<ReleaseDialog restriction={restriction} onClose={() => undefined} onDone={onDone} />);
    fireEvent.change(await screen.findByLabelText(/Căn cứ gỡ chặn/), { target: { value: "Quyết định huỷ bỏ biện pháp giả lập" } });
    fireEvent.click(screen.getByRole("button", { name: "Ký số và gỡ chặn" }));
    await vi.waitFor(() => expect(onDone).toHaveBeenCalled(), WAIT);
  });
});

describe("C-09 bước 5: công dân ký số và gửi", () => {
  async function draft() {
    const res = await unwrap(api.transaction.POST("/cases", { params: { header: { "Idempotency-Key": crypto.randomUUID() } }, body: { parcel_code: "032-GL-2025", case_type: "transfer" } }));
    return res.data!;
  }

  it("phải cam đoan; ký xong thì gửi và hiện kết quả", async () => {
    const d = await draft();
    renderWithClient(<CaseSubmitSigning detail={d} onBack={() => undefined} />);
    fireEvent.click(screen.getByRole("button", { name: /Ký số và gửi hồ sơ/ }));
    expect(await screen.findByText("Đánh dấu cam đoan trước khi ký số và gửi.")).toBeInTheDocument();
    fireEvent.click(screen.getByLabelText(/Tôi cam đoan/));
    fireEvent.click(screen.getByRole("button", { name: /Ký số và gửi hồ sơ/ }));
    expect(await screen.findByText(/Đã gửi hồ sơ/, undefined, WAIT)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Xem hồ sơ" })).toHaveAttribute("href", `/ho-so/${d.case_code}`);
  });

  it("chưa có chứng thư: hướng dẫn đăng ký dịch vụ ký số hoặc nộp tại quầy, hồ sơ giữ nháp", async () => {
    setMockSigningOutcome("not_registered");
    const d = await draft();
    renderWithClient(<CaseSubmitSigning detail={d} onBack={() => undefined} />);
    fireEvent.click(screen.getByLabelText(/Tôi cam đoan/));
    fireEvent.click(screen.getByRole("button", { name: /Ký số và gửi hồ sơ/ }));
    expect(await screen.findByText("Chưa có chứng thư số cá nhân dùng được để ký. Vui lòng đăng ký chứng thư số rồi thử lại.")).toBeInTheDocument();
    expect(screen.getByText(/nộp hồ sơ tại quầy/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Ký lại và gửi/ })).toBeInTheDocument();
  });

  it("không có trường tải giấy tờ nhân thân hay ô mật khẩu ở bước ký", async () => {
    const d = await draft();
    const { container } = renderWithClient(<CaseSubmitSigning detail={d} onBack={() => undefined} />);
    expect(container.querySelectorAll('input[type="password"], input[type="file"]')).toHaveLength(0);
  });
});

describe("A-08 chứng thư ký số của tài khoản cán bộ", () => {
  const self = MOCK_USERS[0]!;
  const other = MOCK_USERS[1]!;

  it("không tự khai cho chính mình", async () => {
    setMockScenarioFromSearch("?msw_role=system_admin");
    renderWithClient(<SignerBindingsDialog officer={{ id: self.id!, fullName: self.full_name! }} selfId={self.id} onClose={() => undefined} />);
    expect(await screen.findByText("5a3f0c21e9b7")).toBeInTheDocument();
    expect(screen.getByText(/Không tự khai chứng thư cho tài khoản của mình/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Khai chứng thư" })).toBeNull();
  });

  it("khai cho cán bộ khác: kiểm trường, 422 báo lý do, khai đúng thì thêm dòng đang hiệu lực, thu hồi có lý do", async () => {
    setMockScenarioFromSearch("?msw_role=system_admin");
    renderWithClient(<SignerBindingsDialog officer={{ id: other.id!, fullName: other.full_name! }} selfId={self.id} onClose={() => undefined} />);
    expect(await screen.findByText("Đã thu hồi")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Khai chứng thư" }));
    expect(await screen.findByText(/Nhập mã nhà cung cấp/)).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText(/Mã nhà cung cấp/), { target: { value: "ca_mock" } });
    fireEvent.change(screen.getByLabelText(/Tài khoản ký ở nhà cung cấp/), { target: { value: "khong-ton-tai" } });
    fireEvent.change(screen.getByLabelText(/Căn cứ khai/), { target: { value: "VB giả lập 09" } });
    fireEvent.click(screen.getByRole("button", { name: "Khai chứng thư" }));
    expect(await screen.findByText(/Không khai được: Chứng thư không đạt kiểm tra \(mã lý do: signer_not_found\)/)).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText(/Tài khoản ký ở nhà cung cấp/), { target: { value: "canbo2.moi@ca-gia-lap" } });
    fireEvent.click(screen.getByRole("button", { name: "Khai chứng thư" }));
    expect(await screen.findByText("Đang hiệu lực")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Thu hồi" }));
    fireEvent.click(screen.getByRole("button", { name: "Xác nhận thu hồi" }));
    expect(await screen.findByText("Nêu lý do thu hồi.")).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText(/Lý do thu hồi/), { target: { value: "Cán bộ chuyển công tác (giả lập)" } });
    fireEvent.click(screen.getByRole("button", { name: "Xác nhận thu hồi" }));
    await vi.waitFor(() => expect(screen.queryByText("Đang hiệu lực")).toBeNull());
    expect(screen.getAllByText("Đã thu hồi")).toHaveLength(2);
  });
});

describe("A-08 hộp thoại chứng thư: trạng thái tải, lỗi, rỗng", () => {
  const other = { id: MOCK_USERS[1]!.id!, fullName: MOCK_USERS[1]!.full_name! };

  it("đang tải", async () => {
    setMockScenarioFromSearch("?msw_role=system_admin&msw=loading");
    renderWithClient(<SignerBindingsDialog officer={other} selfId={undefined} onClose={() => undefined} />);
    expect(await screen.findByText("Đang tải chứng thư đã khai")).toBeInTheDocument();
  });

  it("lỗi thì cho thử lại", async () => {
    setMockScenarioFromSearch("?msw_role=system_admin&msw=error");
    renderWithClient(<SignerBindingsDialog officer={other} selfId={undefined} onClose={() => undefined} />);
    expect(await screen.findByRole("button", { name: "Thử lại" })).toBeInTheDocument();
  });

  it("rỗng nêu rõ chưa ký được quyết định", async () => {
    setMockScenarioFromSearch("?msw_role=system_admin&msw=empty");
    renderWithClient(<SignerBindingsDialog officer={other} selfId={undefined} onClose={() => undefined} />);
    expect(await screen.findByText(/chưa được khai chứng thư số nào/)).toBeInTheDocument();
  });

  it("không có quyền: hiện lỗi quyền của máy chủ", async () => {
    setMockScenarioFromSearch("?msw_role=system_admin&msw=forbidden");
    renderWithClient(<SignerBindingsDialog officer={other} selfId={undefined} onClose={() => undefined} />);
    expect(await screen.findByText("Bạn không có quyền xem chứng thư ký số của tài khoản này")).toBeInTheDocument();
  });
});

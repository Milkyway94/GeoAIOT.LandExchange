// T4.7 — màn quản trị còn lại (A-09, A-12..A-21), xử lý khiếu nại và C-14, chạy với MSW.
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import type { ReactElement } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AddressMappingPage } from "@/features/admin/address-mapping/AddressMappingPage";
import { DataQualityPage } from "@/features/admin/data-quality/DataQualityPage";
import { NewsAdminPage } from "@/features/admin/news/NewsAdminPage";
import { PeriodicReportsPage } from "@/features/admin/periodic/PeriodicReportsPage";
import { PrivacyRequestsPage } from "@/features/admin/privacy/PrivacyRequestsPage";
import { ReportsPage } from "@/features/admin/reports/ReportsPage";
import { RetentionPage } from "@/features/admin/retention/RetentionPage";
import { OfficerSessionsPage } from "@/features/admin/sessions/OfficerSessionsPage";
import { SettingsPage } from "@/features/admin/settings/SettingsPage";
import { FormTemplatesPage } from "@/features/admin/templates/FormTemplatesPage";
import { AdminComplaintsPage } from "@/features/complaints/AdminComplaintsPage";
import { CitizenComplaintsPage } from "@/features/complaints/CitizenComplaintsPage";
import { server } from "@/mocks/node";
import { setMockScenarioFromSearch } from "@/mocks/scenario";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
  usePathname: () => "/admin",
  useSearchParams: () => new URLSearchParams(""),
}));

const WAIT = { timeout: 6000 };

beforeEach(() => vi.stubEnv("NEXT_PUBLIC_API_MOCKING", "enabled"));
afterEach(() => server.events.removeAllListeners());

function renderAs(role: string, ui: ReactElement, scenario = "") {
  setMockScenarioFromSearch(`?msw_role=${role}${scenario ? `&msw=${scenario}` : ""}`);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}>{ui}</QueryClientProvider>);
}

function captured(path: string): { url: string; method: string; headers: Headers; body: Promise<unknown> }[] {
  const seen: { url: string; method: string; headers: Headers; body: Promise<unknown> }[] = [];
  server.events.on("request:start", ({ request }) => {
    if (new URL(request.url).pathname.endsWith(path)) {
      seen.push({ url: request.url, method: request.method, headers: request.headers, body: request.method === "GET" ? Promise.resolve(null) : request.clone().json() });
    }
  });
  return seen;
}

describe("A-12 Cài đặt hệ thống", () => {
  it("lớp sổ cái: đúng ba lựa chọn, không có công tắc tắt ghi mốc, NDAChain khoá kèm lý do", async () => {
    renderAs("system_admin", <SettingsPage />);
    const group = await screen.findByRole("radiogroup", { name: "Lớp sổ cái primary" }, WAIT);
    expect(within(group).getAllByRole("radio")).toHaveLength(3);
    expect(within(group).getByRole("radio", { name: "Đang là primary" })).toBeDisabled();
    expect(await screen.findByText("Lớp chưa kết nối.", undefined, WAIT)).toBeInTheDocument();
    expect(screen.getByText("Khoá theo quy chế")).toBeInTheDocument();
    expect(screen.queryByRole("switch")).toBeNull();
    expect(screen.queryByText(/tắt sổ cái/i)).toBeNull();
  });

  it("sửa một khoá gửi If-Match = version và lý do thay đổi", async () => {
    const seen = captured("/admin/settings/sla_step3_verify_days");
    renderAs("system_admin", <SettingsPage />);
    fireEvent.click(await screen.findByRole("button", { name: "Sửa Thời hạn xác thực pháp lý" }, WAIT));
    const dlg = await screen.findByRole("dialog");
    fireEvent.change(within(dlg).getByLabelText(/Giá trị mới/), { target: { value: "4" } });
    fireEvent.change(within(dlg).getByLabelText(/Lý do thay đổi/), { target: { value: "Điều chỉnh thời hạn theo văn bản giả lập" } });
    fireEvent.click(within(dlg).getByRole("button", { name: "Lưu thay đổi" }));
    expect(await screen.findByText(/Đã lưu “Thời hạn xác thực pháp lý”/, undefined, WAIT)).toBeInTheDocument();
    const put = seen.find((r) => r.method === "PUT")!;
    expect(put.headers.get("If-Match")).toBe("1");
    expect(await put.body).toEqual({ value: 4, change_note: "Điều chỉnh thời hạn theo văn bản giả lập" });
  });

  it("đề nghị chờ duyệt: quản trị không có nút duyệt (không phải lãnh đạo)", async () => {
    renderAs("system_admin", <SettingsPage />);
    expect(await screen.findByText(/Chờ lãnh đạo đơn vị phê duyệt: 12/, undefined, WAIT)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Duyệt" })).toBeNull();
  });

  it("cán bộ không có quyền cấu hình thấy trạng thái không có quyền", async () => {
    renderAs("receiving_officer", <SettingsPage />);
    expect(await screen.findByText(/Bạn không có quyền xem cấu hình hệ thống/, undefined, WAIT)).toBeInTheDocument();
  });
});

describe("A-09 Báo cáo và thống kê", () => {
  it("chỉ số tổng hợp, xu hướng 12 tháng, tỷ lệ số hoá chưa có nguồn hiện dấu gạch", async () => {
    renderAs("unit_leader", <ReportsPage />);
    expect(await screen.findByText("48", undefined, WAIT)).toBeInTheDocument();
    expect(await screen.findByRole("list", { name: "Số lượng giao dịch theo tháng" }, WAIT)).toBeInTheDocument();
    const stats = screen.getByLabelText("Chỉ số tổng hợp của kỳ");
    expect(within(stats).getByText("Tỷ lệ số hoá thửa đất").parentElement).toHaveTextContent("—");
  });

  it("rỗng: hiện số 0 kèm kỳ, không ẩn khối", async () => {
    renderAs("unit_leader", <ReportsPage />, "empty");
    const stats = await screen.findByLabelText("Chỉ số tổng hợp của kỳ", undefined, WAIT);
    expect(within(stats).getByText("Tổng giao dịch (kỳ)").parentElement).toHaveTextContent("0");
  });
});

describe("A-20 Báo cáo định kỳ", () => {
  it("cột biểu mẫu chờ Sở; lập kỳ quá hạn gửi If-Match; nút ký nộp vô hiệu vì cách nộp chưa chốt", async () => {
    const seen = captured("/prepare");
    renderAs("unit_leader", <PeriodicReportsPage />);
    expect((await screen.findAllByText("Biểu mẫu — Chờ Sở cung cấp", undefined, WAIT)).length).toBeGreaterThan(0);
    fireEvent.click(screen.getByRole("button", { name: "Lập ngay" }));
    const dlg = await screen.findByRole("dialog");
    fireEvent.click(within(dlg).getByRole("button", { name: "Lập báo cáo" }));
    expect(await screen.findByText(/Đã lập báo cáo/, undefined, WAIT)).toBeInTheDocument();
    expect(seen[0]?.headers.get("If-Match")).toBe("1");
    expect(await screen.findByRole("button", { name: "Ký số và đánh dấu đã nộp" }, WAIT)).toBeDisabled();
  });
});

describe("A-19 Chất lượng dữ liệu", () => {
  it("mọi loại lỗi có dòng kể cả 0; mức chặn giao dịch nêu rõ hệ quả", async () => {
    renderAs("verification_officer", <DataQualityPage />);
    const table = await screen.findByRole("table", { name: "Loại lỗi dữ liệu" }, WAIT);
    expect(within(table).getAllByRole("row")).toHaveLength(7);
    expect(within(table).getByText("Chặn giao dịch")).toBeInTheDocument();
    expect(screen.getByText(/không nộp được hồ sơ mới trên thửa đó/)).toBeInTheDocument();
  });
});

describe("A-13 Bản đồ chuyển đổi địa chỉ", () => {
  it("ca một–nhiều buộc cán bộ quyết định theo tờ bản đồ", async () => {
    renderAs("verification_officer", <AddressMappingPage />);
    expect(await screen.findByText(/Ca ánh xạ một–nhiều — Xã giả lập cũ 3/, undefined, WAIT)).toBeInTheDocument();
    expect(screen.getByText(/Hệ thống không tự gán/)).toBeInTheDocument();
  });
});

describe("A-21 Tin tức", () => {
  it("người viết không phát hành được tin của chính mình; phát hành tin của người khác là bước duyệt", async () => {
    renderAs("unit_leader", <NewsAdminPage />);
    fireEvent.click(await screen.findByRole("button", { name: /Mở tin Dự thảo giả lập/ }, WAIT));
    expect(await screen.findByRole("button", { name: "Duyệt và phát hành" })).toBeDisabled();
    fireEvent.click(screen.getByRole("button", { name: /Mở tin Hướng dẫn giả lập tra cứu/ }));
    fireEvent.click(await screen.findByRole("button", { name: "Duyệt và phát hành" }));
    const dlg = await screen.findByRole("dialog");
    fireEvent.click(within(dlg).getByRole("button", { name: "Duyệt và phát hành" }));
    expect(await screen.findByText(/Đã phát hành “Hướng dẫn giả lập tra cứu/, undefined, WAIT)).toBeInTheDocument();
    expect(screen.queryByRole("option", { name: "Chờ duyệt" })).toBeNull();
  });

  it("thu hồi bắt buộc chọn lý do", async () => {
    renderAs("unit_leader", <NewsAdminPage />);
    fireEvent.click(await screen.findByRole("button", { name: /Mở tin Thông báo giả lập về lịch/ }, WAIT));
    fireEvent.click(await screen.findByRole("button", { name: "Thu hồi" }));
    const dlg = await screen.findByRole("dialog");
    fireEvent.click(within(dlg).getByRole("button", { name: "Thu hồi tin" }));
    expect(await within(dlg).findByText("Chọn lý do thu hồi từ danh mục.")).toBeInTheDocument();
  });
});

describe("A-15 Biểu mẫu và mẫu thông báo", () => {
  it("hai nhóm mẫu; quản trị soạn nháp nhưng không phát hành", async () => {
    renderAs("system_admin", <FormTemplatesPage />);
    expect(await screen.findByRole("table", { name: "Biểu mẫu hành chính" }, WAIT)).toBeInTheDocument();
    expect(await screen.findByRole("table", { name: "Mẫu thông báo gửi công dân" }, WAIT)).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Xem mẫu form_change_registration" }));
    expect(await screen.findByRole("button", { name: "Sửa bản nháp" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Phát hành/ })).toBeNull();
  });

  it("lãnh đạo phát hành bản nháp do người khác soạn", async () => {
    renderAs("unit_leader", <FormTemplatesPage />);
    fireEvent.click(await screen.findByRole("button", { name: "Xem mẫu form_change_registration" }, WAIT));
    fireEvent.click(await screen.findByRole("button", { name: "Phát hành bản nháp" }));
    const dlg = await screen.findByRole("dialog");
    fireEvent.click(within(dlg).getByRole("button", { name: "Phát hành" }));
    expect(await screen.findByText(/Đã phát hành phiên bản mới của mẫu form_change_registration/, undefined, WAIT)).toBeInTheDocument();
  });
});

describe("A-18 Thời hạn lưu trữ", () => {
  it("thời hạn chờ Sở xác định, không có con số mặc định; danh sách đến hạn rỗng nêu rõ", async () => {
    renderAs("unit_leader", <RetentionPage />);
    expect((await screen.findAllByText("Chờ Sở xác định", undefined, WAIT)).length).toBe(4);
    expect(await screen.findByText("Chưa có tài liệu nào đến hạn", undefined, WAIT)).toBeInTheDocument();
    expect(await screen.findByText("GL-HS-2026-0001", undefined, WAIT)).toBeInTheDocument();
  });

  it("gỡ cờ giữ lại bắt buộc lý do", async () => {
    renderAs("unit_leader", <RetentionPage />);
    fireEvent.click(await screen.findByRole("button", { name: "Gỡ cờ" }, WAIT));
    const dlg = await screen.findByRole("dialog");
    fireEvent.click(within(dlg).getByRole("button", { name: "Gỡ cờ giữ lại" }));
    expect(await within(dlg).findByText(/Nhập lý do gỡ cờ/)).toBeInTheDocument();
  });
});

describe("A-17 Yêu cầu của chủ thể dữ liệu", () => {
  it("quản trị hệ thống không vào được và không gọi API (AC-008a)", async () => {
    const seen = captured("/admin/privacy-requests");
    renderAs("system_admin", <PrivacyRequestsPage />);
    expect(await screen.findByText(/Bạn không có quyền xem yêu cầu của chủ thể dữ liệu/, undefined, WAIT)).toBeInTheDocument();
    await new Promise((r) => setTimeout(r, 200));
    expect(seen).toHaveLength(0);
  });

  it("yêu cầu xoá không gửi được khi còn nhóm chưa xác định", async () => {
    renderAs("unit_leader", <PrivacyRequestsPage />);
    fireEvent.click(await screen.findByRole("button", { name: "Mở yêu cầu YC-GL-0004" }, WAIT));
    fireEvent.click(await screen.findByRole("button", { name: "Duyệt phạm vi và gửi trả lời" }));
    const dlg = await screen.findByRole("dialog");
    fireEvent.click(within(dlg).getByRole("button", { name: "Gửi trả lời" }));
    expect(await within(dlg).findByText(/Chưa xác định xoá được hay không với/)).toBeInTheDocument();
  });
});

describe("A-16 Phiên và thiết bị", () => {
  it("phiên của mình; bảng toàn hệ thống chưa có nguồn nên nút buộc đăng xuất toàn hệ thống vô hiệu", async () => {
    renderAs("unit_leader", <OfficerSessionsPage />);
    expect(await screen.findByText("Phiên hiện tại", undefined, WAIT)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Buộc đăng xuất toàn hệ thống" })).toBeDisabled();
    expect(screen.getByText(/Keycloak ngừng thì không cán bộ nào đăng nhập mới được/)).toBeInTheDocument();
  });
});

describe("Xử lý khiếu nại, tố cáo (cán bộ)", () => {
  it("cán bộ xác thực: danh tính người tố cáo bị che", async () => {
    renderAs("verification_officer", <AdminComplaintsPage />);
    expect(await screen.findByText("Danh tính được bảo vệ", undefined, WAIT)).toBeInTheDocument();
  });

  it("lãnh đạo có complaint.view_protected: không che", async () => {
    renderAs("unit_leader", <AdminComplaintsPage />);
    await screen.findByText("TC-GL-0003", undefined, WAIT);
    expect(screen.queryByText("Danh tính được bảo vệ")).toBeNull();
  });
});

describe("C-14 Phản ánh, kiến nghị, khiếu nại", () => {
  it("báo lỗi tại trường, gửi được thì có giấy biên nhận", async () => {
    renderAs("unit_leader", <CitizenComplaintsPage />);
    fireEvent.click(await screen.findByRole("button", { name: "Gửi đi" }, WAIT));
    expect(await screen.findByText("Chọn loại văn bản.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("radio", { name: /Phản ánh, kiến nghị/ }));
    fireEvent.change(screen.getByLabelText(/Tiêu đề/), { target: { value: "Hồ sơ xử lý chậm" } });
    fireEvent.change(screen.getByLabelText(/Nội dung chi tiết/), { target: { value: "Hồ sơ của tôi quá hạn xác thực nhiều ngày (giả lập)." } });
    fireEvent.click(screen.getByRole("checkbox", { name: /Tôi cam đoan/ }));
    fireEvent.click(screen.getByRole("button", { name: "Gửi đi" }));
    expect(await screen.findByText(/Giấy biên nhận số BN-GL-/, undefined, WAIT)).toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole("tab", { name: /Đã gửi/ })).toHaveAttribute("aria-selected", "true"));
  });
});

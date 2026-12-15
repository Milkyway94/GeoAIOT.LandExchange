// Web theo hợp đồng T4.C3: lược đồ bốn báo cáo và tham số kỳ, ẩn kết xuất A-13 và A-19 (CC-235), ghim tin theo phiên bản
// (QT-NW13), luật hai người trả same_as_drafter, màn A-22 /admin/phan-anh vào từ A-01 và A-03 (CC-236).
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, within } from "@testing-library/react";
import type { ReactElement } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { api } from "@/api/client";
import { AddressMappingPage } from "@/features/admin/address-mapping/AddressMappingPage";
import { DataQualityPage } from "@/features/admin/data-quality/DataQualityPage";
import { NewsAdminPage } from "@/features/admin/news/NewsAdminPage";
import { draftPinDefault, pinNote } from "@/features/admin/news/newsModel";
import { periodQuery } from "@/features/admin/reports/reportModel";
import { ReportsPage } from "@/features/admin/reports/ReportsPage";
import { CaseComplaintsNote, OverdueComplaintsEntry } from "@/features/complaints/ComplaintsEntry";
import { ADMIN_NAV, ADMIN_SUB_SCREENS, findAdminScreen } from "@/layout/routes";
import { server } from "@/mocks/node";
import { setMockScenarioFromSearch } from "@/mocks/scenario";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
  usePathname: () => "/admin",
  useSearchParams: () => new URLSearchParams(""),
}));

const WAIT = { timeout: 6000 };

beforeEach(() => vi.stubEnv("NEXT_PUBLIC_API_MOCKING", "enabled"));
afterEach(() => {
  server.events.removeAllListeners();
  vi.unstubAllEnvs();
});

function renderAs(role: string, ui: ReactElement) {
  setMockScenarioFromSearch(`?msw_role=${role}`);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}>{ui}</QueryClientProvider>);
}

function urlsOf(path: string): string[] {
  const seen: string[] = [];
  server.events.on("request:start", ({ request }) => {
    if (new URL(request.url).pathname.endsWith(path)) seen.push(request.url);
  });
  return seen;
}

describe("A-09 báo cáo theo lược đồ T4.C3", () => {
  it("periodQuery: đủ hai ngày mới gửi, kèm case_type khi lọc", () => {
    expect(periodQuery({ from: "", to: "2026-12-31", caseType: "" })).toBeNull();
    expect(periodQuery({ from: "2026-01-01", to: "2026-12-31", caseType: "" })).toEqual({ period_from: "2026-01-01", period_to: "2026-12-31" });
    expect(periodQuery({ from: "2026-01-01", to: "2026-12-31", caseType: "gift" })).toEqual({
      period_from: "2026-01-01",
      period_to: "2026-12-31",
      case_type: ["gift"],
    });
  });

  it("ba báo cáo trên màn đều gửi period_from và period_to", async () => {
    const vol = urlsOf("/admin/reports/case-volume");
    const byType = urlsOf("/admin/reports/by-case-type");
    const a55 = urlsOf("/admin/reports/article55-pass-rate");
    renderAs("unit_leader", <ReportsPage />);
    expect(await screen.findByText("48", undefined, WAIT)).toBeInTheDocument();
    for (const list of [vol, byType, a55]) {
      expect(list.length).toBeGreaterThan(0);
      const q = new URL(list[0] ?? "").searchParams;
      expect(q.get("period_from")).toMatch(/^\d{4}-\d{2}-\d{2}$/);
      expect(q.get("period_to")).toMatch(/^\d{4}-\d{2}-\d{2}$/);
    }
  });

  it("giả lập theo hợp đồng: thiếu kỳ thì 400 issue required; revenue trả RevenueReport", async () => {
    setMockScenarioFromSearch("?msw_role=unit_leader");
    const bad = await api.reporting.GET("/admin/reports/revenue", { params: { query: {} as never } });
    expect(bad.response.status).toBe(400);
    expect(bad.error?.error.details).toEqual([
      { field: "period_from", issue: "required" },
      { field: "period_to", issue: "required" },
    ]);
    const ok = await api.reporting.GET("/admin/reports/revenue", { params: { query: { period_from: "2026-11-01", period_to: "2026-11-30" } } });
    expect(ok.data?.data.total_amount_vnd).toBeTypeOf("number");
    expect(Array.isArray(ok.data?.data.items)).toBe(true);
  });
});

describe("CC-235: ẩn nút kết xuất ở A-13 và A-19", () => {
  it("A-19 không có nút kết xuất danh sách lỗi", async () => {
    renderAs("verification_officer", <DataQualityPage />);
    await screen.findByRole("table", { name: "Loại lỗi dữ liệu" }, WAIT);
    expect(screen.queryByRole("button", { name: /Kết xuất/ })).toBeNull();
  });

  it("A-13 không có nút tải bảng ánh xạ", async () => {
    renderAs("verification_officer", <AddressMappingPage />);
    await screen.findByText(/Ca ánh xạ một–nhiều/, undefined, WAIT);
    expect(screen.queryByRole("button", { name: /Tải bảng ánh xạ|Kết xuất/ })).toBeNull();
  });
});

describe("A-21 ghim theo phiên bản (QT-NW13)", () => {
  it("bản nháp đọc version_is_pinned, tin đã phát hành đọc is_pinned", () => {
    expect(pinNote({ status: "draft", is_pinned: false, version_is_pinned: true })).toMatch(/sẽ được ghim/);
    expect(pinNote({ status: "draft", is_pinned: true, version_is_pinned: false })).toBeNull();
    expect(pinNote({ status: "published", is_pinned: true, version_is_pinned: false })).toMatch(/Đang ghim/);
    expect(draftPinDefault({ status: "draft", is_pinned: false, version_is_pinned: true })).toBe(true);
    expect(draftPinDefault({ status: "published", is_pinned: true, version_is_pinned: false })).toBe(true);
    expect(draftPinDefault(undefined)).toBe(false);
  });

  it("phát hành bản nháp có ghim thì tin đang ghim trên trang công khai", async () => {
    renderAs("unit_leader", <NewsAdminPage />);
    fireEvent.click(await screen.findByRole("button", { name: /Mở tin Hướng dẫn giả lập tra cứu/ }, WAIT));
    expect(await screen.findByText(/sẽ được ghim lên đầu trang tin khi phát hành/)).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Duyệt và phát hành" }));
    const dlg = await screen.findByRole("dialog");
    fireEvent.click(within(dlg).getByRole("button", { name: "Duyệt và phát hành" }));
    expect(await screen.findByText(/Đang ghim lên đầu trang tin công khai/, undefined, WAIT)).toBeInTheDocument();
  });

  it("giả lập luật hai người: 403 PUBLISH_SELF_APPROVAL_FORBIDDEN, details drafted_by same_as_drafter", async () => {
    setMockScenarioFromSearch("?msw_role=unit_leader");
    const list = await api.notification.GET("/admin/news", { params: { query: { page: 1, page_size: 100 } } });
    const own = (list.data?.data ?? []).find((n) => n.slug === "gl-huong-dan-2");
    const res = await api.notification.POST("/admin/news/drafts/{id}/publish", { params: { path: { id: own?.id ?? "" } }, body: { publish_note: null } });
    expect(res.response.status).toBe(403);
    expect(res.error?.error.code).toBe("PUBLISH_SELF_APPROVAL_FORBIDDEN");
    expect(res.error?.error.details).toEqual([{ field: "drafted_by", issue: "same_as_drafter" }]);
  });
});

describe("A-22 /admin/phan-anh (CC-236)", () => {
  it("có mã A-22, không có mục điều hướng", () => {
    expect(findAdminScreen("/admin/phan-anh")?.code).toBe("A-22");
    expect(ADMIN_NAV.some((n) => n.href === "/admin/phan-anh")).toBe(false);
    expect(ADMIN_SUB_SCREENS.find((s) => s.href === "/admin/phan-anh")?.roles).not.toContain("system_admin");
  });

  it("A-01: lối vào kèm số văn bản quá hạn với cán bộ có complaint.handle", async () => {
    renderAs("unit_leader", <OverdueComplaintsEntry />);
    expect(await screen.findByText(/quá hạn trả lời/, undefined, WAIT)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Mở danh sách xử lý" })).toHaveAttribute("href", "/admin/phan-anh");
  });

  it("A-01: quản trị hệ thống không thấy lối vào (AC-010)", () => {
    renderAs("system_admin", <OverdueComplaintsEntry />);
    expect(screen.queryByRole("link", { name: "Mở danh sách xử lý" })).toBeNull();
  });

  it("A-03: hồ sơ có văn bản đang chờ trả lời thì dẫn sang A-22", async () => {
    renderAs("unit_leader", <CaseComplaintsNote caseCode="GL-HS-2026-0001" />);
    expect(await screen.findByRole("link", { name: "Mở xử lý phản ánh, khiếu nại" }, WAIT)).toHaveAttribute("href", "/admin/phan-anh");
  });

  it("A-03: hồ sơ không có văn bản gắn thì không hiện ghi chú", async () => {
    const seen = urlsOf("/admin/complaints");
    renderAs("unit_leader", <CaseComplaintsNote caseCode="GL-HS-2026-9999" />);
    await vi.waitFor(() => expect(seen.length).toBeGreaterThan(0), WAIT);
    expect(screen.queryByRole("link", { name: "Mở xử lý phản ánh, khiếu nại" })).toBeNull();
  });
});

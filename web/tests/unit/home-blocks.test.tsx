import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { render, screen } from "@testing-library/react";
import type { ReactElement } from "react";
import { describe, expect, it } from "vitest";
import { HomeListings } from "@/features/home/HomeListings";
import { HomeNotices } from "@/features/home/HomeNotices";
import { setMockScenarioFromSearch } from "@/mocks/scenario";

function renderWithClient(ui: ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}>{ui}</QueryClientProvider>);
}

// Khối trang chủ gọi client sinh từ OpenAPI; MSW (node) trả theo kịch bản.
describe("Khối tin rao bán trang chủ qua MSW", () => {
  it("bình thường: hiển thị tin, nhãn trạng thái và tổng số", async () => {
    renderWithClient(<HomeListings />);
    expect(await screen.findByText("Đất trồng cây lâu năm, xã Nhơn Ái")).toBeInTheDocument();
    expect(screen.getAllByText("Đã xác minh").length).toBeGreaterThan(0);
    expect(screen.getByText(/Hiển thị 5 \/ 5 tin rao bán/)).toBeInTheDocument();
  });

  it("rỗng: nêu lý do, không hiển thị danh sách trống", async () => {
    setMockScenarioFromSearch("?msw=empty");
    renderWithClient(<HomeListings />);
    expect(await screen.findByText("Chưa có tin rao bán nào được công bố")).toBeInTheDocument();
  });

  it("lỗi: báo đúng khối và có nút thử lại", async () => {
    setMockScenarioFromSearch("?msw=error");
    renderWithClient(<HomeListings />);
    expect(await screen.findByText("Không tải được khối “Thông tin giao dịch công khai”")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Thử lại" })).toBeInTheDocument();
  });

  it("không có quyền: hiển thị trạng thái không có quyền", async () => {
    setMockScenarioFromSearch("?msw=forbidden");
    renderWithClient(<HomeNotices />);
    expect(await screen.findByText(/Bạn không có quyền/)).toBeInTheDocument();
  });

  it("đang tải: có vùng trạng thái cho trình đọc màn hình", () => {
    setMockScenarioFromSearch("?msw=loading");
    renderWithClient(<HomeNotices />);
    expect(screen.getByRole("status")).toHaveTextContent("Đang tải thông báo");
  });
});

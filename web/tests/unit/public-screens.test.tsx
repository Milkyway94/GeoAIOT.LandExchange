import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, within } from "@testing-library/react";
import type { ReactElement } from "react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { CasesPage } from "@/features/cases/CasesPage";
import { HomeCoverage, HomeStats } from "@/features/home/HomeCoverage";
import { GuidePage } from "@/features/public/guide/GuidePage";
import { LandPricePage } from "@/features/public/land-price/LandPricePage";
import { LegalPage } from "@/features/public/legal/LegalPage";
import { ListingDetailPage } from "@/features/public/listing/ListingDetailPage";
import { MapPage } from "@/features/public/map/MapPage";
import { NewsDetailPage } from "@/features/public/news/NewsDetailPage";
import { NewsPage } from "@/features/public/news/NewsPage";
import { SearchPage } from "@/features/public/search/SearchPage";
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
});

function renderWithClient(ui: ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}>{ui}</QueryClientProvider>);
}

const PUBLISHED_ID = "0b6f4c1e-0000-4000-8000-000000000001";
const PENDING_ID = "0b6f4c1e-0000-4000-8000-000000000003";
const EXPIRED_ID = "0b6f4c1e-0000-4000-8000-000000000005";

describe("C-01 số liệu trang chủ từ /digitization-coverage", () => {
  it("tỷ lệ null hiển thị dấu gạch kèm ghi chú, không có số giả", async () => {
    renderWithClient(<HomeStats />);
    expect(await screen.findByText("tỷ lệ số hoá")).toBeInTheDocument();
    expect(screen.getByLabelText("tỷ lệ số hoá: chưa có số liệu")).toHaveTextContent("—");
    expect(screen.getByText(/Dấu gạch là chỉ số chưa có số liệu/)).toBeInTheDocument();
  });
  it("phạm vi triển khai: không vẽ thanh tiến độ khi tỷ lệ null", async () => {
    const { container } = renderWithClient(<HomeCoverage />);
    expect(await screen.findByText("Sóc Trăng (cũ)")).toBeInTheDocument();
    expect(container.querySelectorAll(".pb")).toHaveLength(0);
    expect(screen.getByText(/Tỷ lệ chưa có số liệu/)).toBeInTheDocument();
  });
});

describe("C-02 Tra cứu", () => {
  it("bình thường: số kết quả và dòng tin", async () => {
    renderWithClient(<SearchPage />);
    expect(await screen.findByText("5 kết quả")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^Đất nông nghiệp — / })).toBeInTheDocument();
  });
  it("đổi bộ lọc ghi vào URL", async () => {
    renderWithClient(<SearchPage />);
    await screen.findByText("5 kết quả");
    fireEvent.change(screen.getByLabelText("Khoảng giá"), { target: { value: "tren-5ty" } });
    expect(nav.replace).toHaveBeenCalledWith("/?gia=tren-5ty", { scroll: false });
  });
  it("rỗng có bộ lọc: nêu bộ lọc đang áp và nút xoá", async () => {
    nav.search = "gia=duoi-500tr&dien-tich=duoi-50";
    renderWithClient(<SearchPage />);
    expect(await screen.findByText("Không có tin rao bán nào khớp điều kiện")).toBeInTheDocument();
    expect(screen.getByText(/Đang áp: Dưới 500 triệu, Dưới 50 m²/)).toBeInTheDocument();
  });
  it("lỗi: báo đúng khối, có thử lại", async () => {
    setMockScenarioFromSearch("?msw=error");
    renderWithClient(<SearchPage />);
    expect(await screen.findByText("Không tải được khối “Kết quả tra cứu”")).toBeInTheDocument();
  });
});

describe("C-04 Chi tiết tin", () => {
  it("tin đang chờ: manual_check không hiển thị là đạt, mốc đang chờ, không lộ mã băm hay số khối", async () => {
    const { container } = renderWithClient(<ListingDetailPage id={PENDING_ID} />);
    expect(await screen.findByText("Xác thực pháp lý — Điều 55 Luật KDBĐS 2023 và kiểm bổ sung", { exact: false })).toBeInTheDocument();
    expect(screen.getByText("Chưa xác định, cán bộ kiểm thủ công")).toBeInTheDocument();
    expect(screen.getByText(/Đạt 3\/4 khoản Điều 55/)).toBeInTheDocument();
    expect(screen.getByText("Đang chờ ghi mốc")).toBeInTheDocument();
    expect(screen.getByText("Kiểm bổ sung — không thuộc Điều 55")).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Đăng ký giao dịch" })).toBeNull();
    const text = container.textContent ?? "";
    expect(text).not.toMatch(/0x[0-9a-f]{8}|block_number|validator|Besu|local_hash_chain|NDAChain/i);
  });
  it("tin đã công bố: đã ghi mốc, có nút đăng ký giao dịch", async () => {
    renderWithClient(<ListingDetailPage id={PUBLISHED_ID} />);
    expect(await screen.findByText("Đã ghi mốc")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Đăng ký giao dịch" })).toHaveAttribute("href", "/ho-so/chon-hinh-thuc");
  });
  it("tin hết hạn: nhãn không còn hiệu lực, không có nút đăng ký", async () => {
    renderWithClient(<ListingDetailPage id={EXPIRED_ID} />);
    expect(await screen.findByText("Tin không còn hiệu lực.")).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Đăng ký giao dịch" })).toBeNull();
  });
  it("đường dẫn sai: trạng thái không tìm thấy", () => {
    renderWithClient(<ListingDetailPage id="khong-phai-uuid" />);
    expect(screen.getByText("Không tìm thấy tin rao bán")).toBeInTheDocument();
  });
  it("lưu tin khi chưa đăng nhập: dẫn đăng nhập VNeID", async () => {
    renderWithClient(<ListingDetailPage id={PUBLISHED_ID} />);
    fireEvent.click(await screen.findByRole("button", { name: "Lưu tin" }));
    expect(await screen.findByText(/Cần đăng nhập bằng VNeID để lưu tin/)).toBeInTheDocument();
  });
});

describe("C-03 Bản đồ", () => {
  it("không có WebGL vẫn có danh sách thay thế và lớp chưa cấu hình", async () => {
    renderWithClient(<MapPage />);
    expect(await screen.findByText("Danh sách thửa đất trong khung nhìn")).toBeInTheDocument();
    expect(screen.getByText("chưa cấu hình nguồn lớp")).toBeInTheDocument();
    expect(screen.getByText(/tile giả lập rỗng/)).toBeInTheDocument();
  });
  it("chọn một dòng hiển thị thửa đang chọn", async () => {
    renderWithClient(<MapPage />);
    const row = await screen.findByRole("button", { name: /Đất nông nghiệp — / });
    fireEvent.click(row);
    expect(await screen.findByRole("link", { name: "Xem chi tiết thửa đất" })).toBeInTheDocument();
  });
});

describe("C-12 Giá đất", () => {
  it("bình thường: bảng vị trí và giá sau hệ số K", async () => {
    renderWithClient(<LandPricePage />);
    expect(await screen.findByText("Vị trí 1")).toBeInTheDocument();
    expect(screen.getByText(/Sau hệ số K 1,15/)).toBeInTheDocument();
    expect(await screen.findByText("Trung vị")).toBeInTheDocument();
  });
  it("rỗng: tuyến đường chưa có và chưa có giao dịch trong kỳ", async () => {
    setMockScenarioFromSearch("?msw=empty");
    renderWithClient(<LandPricePage />);
    expect(await screen.findByText("Tuyến đường chưa có trong bảng giá")).toBeInTheDocument();
    expect(await screen.findByText("Chưa có giao dịch hoàn tất trong kỳ")).toBeInTheDocument();
  });
});

describe("C-22 Tin tức, C-13, C-16", () => {
  it("danh sách: tin nổi bật, không có tin đã thu hồi", async () => {
    renderWithClient(<NewsPage />);
    expect(await screen.findByRole("link", { name: "Triển khai Sàn giao dịch đất đai điện tử (tin giả lập)" })).toBeInTheDocument();
    expect(screen.queryByText("Tin đã thu hồi (tin giả lập)")).toBeNull();
    expect(screen.getAllByRole("tab")).toHaveLength(5);
  });
  it("không có quyền", async () => {
    setMockScenarioFromSearch("?msw=forbidden");
    renderWithClient(<NewsPage />);
    expect(await screen.findByText(/Bạn không có quyền/)).toBeInTheDocument();
  });
  it("tin đã thu hồi mở qua đường dẫn: có nhãn và lý do", async () => {
    renderWithClient(<NewsDetailPage slug="gia-lap-tin-da-thu-hoi" />);
    expect(await screen.findByText("Tin đã thu hồi")).toBeInTheDocument();
  });
  it("điều khoản: mục lục từ tiêu đề mục; văn bản chưa công bố là trạng thái rỗng", async () => {
    renderWithClient(<LegalPage />);
    const toc = await screen.findByRole("navigation", { name: "Mục lục" });
    expect(within(toc).getAllByRole("link").length).toBeGreaterThan(0);
    nav.search = "van-ban=chinh-sach-bao-mat";
    renderWithClient(<LegalPage />);
    expect(await screen.findByText("Chính sách bảo mật chưa được công bố")).toBeInTheDocument();
  });
  it("hướng dẫn: tab không có nguồn nêu lý do; tab hướng dẫn lấy tin chuyên mục guide", async () => {
    renderWithClient(<GuidePage />);
    expect(screen.getByText("Danh mục thủ tục hành chính chưa được công bố trên sàn")).toBeInTheDocument();
    expect(screen.queryByText(/1022/)).toBeNull();
    nav.search = "tab=huong-dan";
    renderWithClient(<GuidePage />);
    expect(await screen.findByText(/Hướng dẫn đăng nhập bằng tài khoản định danh điện tử VNeID/)).toBeInTheDocument();
  });
});

describe("/ho-so Hồ sơ của tôi", () => {
  it("bình thường: trạng thái bị từ chối, việc cần làm và bước", async () => {
    renderWithClient(<CasesPage />);
    expect(await screen.findByText("Bị từ chối")).toBeInTheDocument();
    expect(screen.getAllByText("Bước 3/8").length).toBeGreaterThan(0);
    expect(screen.getAllByText(/Hạn /).length).toBeGreaterThan(0);
  });
  it("rỗng: gợi ý lập hồ sơ, không yêu cầu tải giấy tờ nhân thân", async () => {
    setMockScenarioFromSearch("?msw=empty");
    renderWithClient(<CasesPage />);
    expect(await screen.findByText("Bạn chưa có hồ sơ nào")).toBeInTheDocument();
    expect(screen.getByText(/Giấy tờ nhân thân lấy từ VNeID/)).toBeInTheDocument();
  });
});

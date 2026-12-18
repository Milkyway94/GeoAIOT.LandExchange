import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, within } from "@testing-library/react";
import type { ReactElement } from "react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { CasesPage } from "@/features/cases/CasesPage";
import { HomeSearch } from "@/features/home/HomeSearch";
import { HomeCoverage, HomeStats } from "@/features/home/HomeCoverage";
import { GuidePage } from "@/features/public/guide/GuidePage";
import { LandPricePage } from "@/features/public/land-price/LandPricePage";
import { LegalPage } from "@/features/public/legal/LegalPage";
import { ListingDetailPage } from "@/features/public/listing/ListingDetailPage";
import { MapPage } from "@/features/public/map/MapPage";
import { NewsDetailPage } from "@/features/public/news/NewsDetailPage";
import { NewsPage } from "@/features/public/news/NewsPage";
import { SearchPage } from "@/features/public/search/SearchPage";
import { http, HttpResponse } from "msw";
import { mockListingDetail } from "@/mocks/fixtures-public";
import { server } from "@/mocks/node";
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

describe("C-01 bản đồ tương tác khu tra cứu trang chủ", () => {
  it("có vùng bản đồ thửa đất Cô Tô kèm ảnh tĩnh dự phòng và lời nhắc bấm vào thửa", async () => {
    const { container } = renderWithClient(<HomeSearch />);
    const region = container.querySelector(".h-home-map");
    expect(region).not.toBeNull();
    expect(region?.getAttribute("role")).toBe("region");
    const img = container.querySelector<HTMLImageElement>(".h-home-map__poster");
    expect(img?.getAttribute("src")).toBe("/images/trang-chu-ban-do-co-to.png");
    expect(img?.getAttribute("alt")).toBe("");
    expect(container.querySelector(".h-home-map__info")).not.toBeNull();
  });
});

describe("C-02 Tra cứu", () => {
  it("bình thường: số kết quả và dòng tin", async () => {
    renderWithClient(<SearchPage />);
    expect(await screen.findByText("5 kết quả")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^Đất nông nghiệp khác — / })).toBeInTheDocument();
  });
  it("đổi bộ lọc ghi vào URL", async () => {
    renderWithClient(<SearchPage />);
    await screen.findByText("5 kết quả");
    fireEvent.change(screen.getByLabelText("Khoảng giá"), { target: { value: "tren-5ty" } });
    expect(nav.replace).toHaveBeenCalledWith("/?gia=tren-5ty", { scroll: false });
  });
  it("phường xã nhóm theo địa bàn cũ và loại đất lấy từ danh mục công khai", async () => {
    renderWithClient(<SearchPage />);
    const unit = screen.getByLabelText("Phường, xã");
    expect(await within(unit).findByRole("option", { name: "Phường Tân An" })).toBeInTheDocument();
    await vi.waitFor(() => expect(unit.querySelector('optgroup[label="Cần Thơ (cũ)"]')).not.toBeNull());
    expect(await screen.findByRole("option", { name: "Đất ở tại đô thị (ODT)" })).toBeInTheDocument();
    expect(screen.queryByText(/chưa có nguồn dữ liệu/)).toBeNull();
    fireEvent.change(unit, { target: { value: "GL-TA" } });
    expect(nav.replace).toHaveBeenCalledWith("/?phuong-xa=GL-TA", { scroll: false });
  });
  it("lọc theo phường xã: rỗng thì nêu tên phường đang áp", async () => {
    nav.search = "phuong-xa=GL-ST";
    renderWithClient(<SearchPage />);
    expect(await screen.findByText(/Đang áp: Phường Sóc Trăng/)).toBeInTheDocument();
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
  it("tin đang chờ: manual_check không là đạt, kiểm bổ sung chưa kiểm, mốc đang chờ, không lộ mã băm", async () => {
    const { container } = renderWithClient(<ListingDetailPage id={PENDING_ID} />);
    expect(await screen.findByText("Xác thực pháp lý — Điều 55 Luật KDBĐS 2023 và kiểm bổ sung", { exact: false })).toBeInTheDocument();
    expect(screen.getByText("Chưa xác định, cán bộ kiểm thủ công")).toBeInTheDocument();
    expect(screen.getByText(/Đạt 3\/4 khoản Điều 55/)).toBeInTheDocument();
    expect(screen.getByText("Chưa kiểm")).toBeInTheDocument();
    expect(screen.getByText(/Không được hiểu là đã đạt/)).toBeInTheDocument();
    expect(screen.getAllByText("Đang chờ ghi mốc").length).toBeGreaterThan(0);
    expect(screen.getByText("Kiểm bổ sung — không thuộc Điều 55")).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Đăng ký giao dịch" })).toBeNull();
    const text = container.textContent ?? "";
    expect(text).not.toMatch(/0x[0-9a-f]{8}|block_number|validator|Besu|local_hash_chain|NDAChain/i);
  });
  it("tin đã công bố, mốc confirmed nhưng mã xác minh null (CC-103): đang chờ ghi mốc, không dựng mã", async () => {
    renderWithClient(<ListingDetailPage id={PUBLISHED_ID} />);
    expect(await screen.findByText("Đủ 4/4 khoản Điều 55 và kiểm bổ sung")).toBeInTheDocument();
    expect(screen.getAllByText("Đang chờ ghi mốc")).toHaveLength(2);
    expect(screen.queryByText("Đã ghi mốc")).toBeNull();
    expect(screen.queryByText("Thời điểm ghi")).toBeNull();
    expect(screen.getByRole("link", { name: "Đăng ký giao dịch" })).toHaveAttribute("href", "/ho-so/chon-hinh-thuc");
  });
  it("mốc confirmed có mã xác minh: hiện đúng mã máy chủ trả và thời điểm ghi", async () => {
    const base = mockListingDetail(PUBLISHED_ID);
    server.use(
      http.get("*/api/v1/listings/:id", () =>
        HttpResponse.json({
          data: { ...base, blockchain_anchor: { status: "confirmed", verification_code: "MA-KIEM-THU", anchored_at: "2026-12-06T07:32:15Z" } },
        }),
      ),
    );
    renderWithClient(<ListingDetailPage id={PUBLISHED_ID} />);
    expect(await screen.findByText("Đã ghi mốc")).toBeInTheDocument();
    expect(screen.getByText("MA-KIEM-THU")).toBeInTheDocument();
    expect(screen.getByText(/06\/12\/2026 14:32/)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Tra cứu mã xác minh →" })).toHaveAttribute("href", "/tra-cuu-ma-xac-minh?ma=MA-KIEM-THU");
  });
  it("ghi lượt xem: POST views gửi {source}, máy chủ trả 204", async () => {
    const bodies: unknown[] = [];
    server.use(
      http.post("*/api/v1/listings/:id/views", async ({ request }) => {
        bodies.push(await request.json());
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderWithClient(<ListingDetailPage id={PUBLISHED_ID} source="search" />);
    await screen.findByText("Đủ 4/4 khoản Điều 55 và kiểm bổ sung");
    await vi.waitFor(() => expect(bodies).toEqual([{ source: "search" }]));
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
  it("lưu tin: không gửi If-Match, thân theo lược đồ; chưa đăng nhập thì dẫn đăng nhập VNeID", async () => {
    const seen: { ifMatch: string | null; body: unknown }[] = [];
    server.use(
      http.put("*/api/v1/me/saved-listings/:id", async ({ request }) => {
        seen.push({ ifMatch: request.headers.get("If-Match"), body: await request.json() });
        return HttpResponse.json({ error: { code: "AUTH_REQUIRED", message: "Cần đăng nhập bằng VNeID để lưu tin." } }, { status: 401 });
      }),
    );
    renderWithClient(<ListingDetailPage id={PUBLISHED_ID} />);
    fireEvent.click(await screen.findByRole("button", { name: "Lưu tin" }));
    expect(await screen.findByText(/Cần đăng nhập bằng VNeID để lưu tin/)).toBeInTheDocument();
    expect(seen).toEqual([{ ifMatch: null, body: { notify_price_change: true, notify_delisted: true } }]);
  });
});

describe("C-03 Bản đồ", () => {
  it("không có WebGL vẫn có danh sách thay thế và lớp chưa cấu hình", async () => {
    renderWithClient(<MapPage />);
    expect(await screen.findByText("Danh sách thửa đất trong khung nhìn")).toBeInTheDocument();
    expect(screen.getByText("chưa cấu hình nguồn lớp")).toBeInTheDocument();
    expect(screen.getByText(/tile giả lập rỗng/)).toBeInTheDocument();
    expect(screen.getAllByText("lớp chưa tải được: chưa có nguồn dữ liệu")).toHaveLength(2);
    expect(await screen.findByRole("option", { name: "Đất trồng lúa (LUA)" })).toBeInTheDocument();
  });
  it("tìm địa chỉ: geocode trả mảng ứng viên; không thấy thì nói rõ", async () => {
    renderWithClient(<MapPage />);
    const input = screen.getByLabelText("Tìm địa chỉ, số thửa");
    fireEvent.change(input, { target: { value: "Tân An" } });
    fireEvent.click(screen.getByRole("button", { name: "Áp dụng bộ lọc" }));
    expect(await screen.findByRole("button", { name: "Phường Tân An" })).toBeInTheDocument();
    fireEvent.change(input, { target: { value: "khong co dau" } });
    fireEvent.click(screen.getByRole("button", { name: "Áp dụng bộ lọc" }));
    expect(await screen.findByText(/Không tìm thấy địa chỉ hoặc thửa đất khớp/)).toBeInTheDocument();
  });
  it("chọn một dòng hiển thị thửa đang chọn", async () => {
    renderWithClient(<MapPage />);
    const row = await screen.findByRole("button", { name: /Đất nông nghiệp khác — / });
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
    expect(screen.getByRole("heading", { name: "Đường 30/4 — Phường Tân An" })).toBeInTheDocument();
    expect(screen.getByText(/Bảng giá áp dụng từ 01\/01\/2026/)).toBeInTheDocument();
    expect(await screen.findByText("— đang xem", { exact: false })).toBeInTheDocument();
  });
  it("chọn đường rồi tra cứu gọi GET /land-prices với zone_code, land_type_code", async () => {
    const urls: string[] = [];
    const listener = ({ request }: { request: Request }) => {
      if (new URL(request.url).pathname.endsWith("/land-prices")) urls.push(request.url);
    };
    server.events.on("request:start", listener);
    renderWithClient(<LandPricePage />);
    await screen.findByText("Vị trí 1");
    fireEvent.change(screen.getByLabelText(/Đường \/ Khu vực/), { target: { value: "GL-TA-02" } });
    fireEvent.click(within(screen.getByRole("region", { name: "Chọn khu vực tra giá đất" })).getByRole("button", { name: "Tra cứu" }));
    expect(await screen.findByRole("heading", { name: "Đường Nguyễn Văn Cừ — Phường Tân An" })).toBeInTheDocument();
    const last = new URL(urls[urls.length - 1] ?? "http://x");
    expect(last.searchParams.get("zone_code")).toBe("GL-TA-02");
    expect(last.searchParams.get("land_type_code")).toBe("ODT");
    server.events.removeListener("request:start", listener);
  });
  it("PRICE_REFERENCE_UNAVAILABLE khi tra theo thửa: hiện câu của chương 04, không có số thay thế", async () => {
    renderWithClient(<LandPricePage />);
    await screen.findByText("Vị trí 1");
    const input = screen.getByLabelText("Hoặc tra theo thửa đất:");
    fireEvent.change(input, { target: { value: "312-GL-2026" } });
    fireEvent.click(screen.getByRole("button", { name: "Tra giá thửa" }));
    expect(await screen.findByText(/Chưa xác định được giá tham chiếu theo bảng giá đất cho thửa đất này\./)).toBeInTheDocument();
    fireEvent.change(input, { target: { value: "148-GL-2026" } });
    fireEvent.click(screen.getByRole("button", { name: "Tra giá thửa" }));
    expect(await screen.findByText("1.159.200.000 đồng")).toBeInTheDocument();
  });
  it("vùng chưa có hệ số K: bảng giá nêu chưa xác định được giá, không hiển thị số", async () => {
    renderWithClient(<LandPricePage />);
    await screen.findByText("Vị trí 1");
    fireEvent.change(screen.getByLabelText(/Phường \/ Xã/), { target: { value: "GL-NK" } });
    const zone = screen.getByLabelText(/Đường \/ Khu vực/);
    await within(zone).findByRole("option", { name: "Đường Lê Lợi (chưa có hệ số K)" });
    fireEvent.change(zone, { target: { value: "GL-NK-02" } });
    fireEvent.click(within(screen.getByRole("region", { name: "Chọn khu vực tra giá đất" })).getByRole("button", { name: "Tra cứu" }));
    expect(await screen.findByText("Chưa xác định được giá tham chiếu theo bảng giá đất cho thửa đất này.")).toBeInTheDocument();
    expect(screen.queryByText("Vị trí 1")).toBeNull();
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
    expect(await screen.findByRole("link", { name: "Triển khai Sàn giao dịch đất đai điện tử TP. Cần Thơ" })).toBeInTheDocument();
    expect(screen.queryByText("Thông báo thu hồi tin về bảng giá đất")).toBeNull();
    const tabs = screen.getAllByRole("tab");
    expect(tabs).toHaveLength(5);
    await vi.waitFor(() => expect(tabs[0]).toHaveTextContent("Tất cả5"));
    expect(screen.getByRole("tab", { name: /Chính sách/ })).toHaveTextContent("Chính sách2");
  });
  it("không có quyền", async () => {
    setMockScenarioFromSearch("?msw=forbidden");
    renderWithClient(<NewsPage />);
    expect(await screen.findByText(/Bạn không có quyền/)).toBeInTheDocument();
  });
  it("tin đã thu hồi mở qua đường dẫn: có nhãn và lý do", async () => {
    renderWithClient(<NewsDetailPage slug="tin-da-thu-hoi" />);
    expect(await screen.findByText("Tin đã thu hồi")).toBeInTheDocument();
    expect(screen.getByText(/Người quyết định: Trần Quốc Dũng, Sở Nông nghiệp và Môi trường TP. Cần Thơ/)).toBeInTheDocument();
  });
  it("điều khoản: lịch sử phiên bản, ngày hiệu lực chưa công bố, ẩn PDF; mở phiên bản cũ ghi rõ", async () => {
    renderWithClient(<LegalPage />);
    expect(await screen.findByText(/chưa công bố ngày hiệu lực/)).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Tải bản PDF" })).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: /^Phiên bản 1 ·/ }));
    expect(nav.replace).toHaveBeenCalledWith("/?phien-ban=1", { scroll: false });
    nav.search = "phien-ban=1";
    renderWithClient(<LegalPage />);
    expect(await screen.findByText(/Bạn đang xem phiên bản 1, không phải bản hiện hành/)).toBeInTheDocument();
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

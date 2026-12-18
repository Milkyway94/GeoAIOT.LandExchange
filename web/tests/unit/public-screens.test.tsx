import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, within } from "@testing-library/react";
import type { ReactElement } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { CasesPage } from "@/features/cases/CasesPage";
import { VerifyCodePage } from "@/features/citizen/verify/VerifyCodePage";
import { HomeSearch } from "@/features/home/HomeSearch";
import { HomeCoverage, HomeStats } from "@/features/home/HomeCoverage";
import { GuidePage } from "@/features/public/guide/GuidePage";
import { LandPricePage } from "@/features/public/land-price/LandPricePage";
import { LegalPage } from "@/features/public/legal/LegalPage";
import { PublicLedgerPage } from "@/features/public/ledger/PublicLedgerPage";
import { ListingDetailPage } from "@/features/public/listing/ListingDetailPage";
import { MapPage } from "@/features/public/map/MapPage";
import { NewsDetailPage } from "@/features/public/news/NewsDetailPage";
import { NewsPage } from "@/features/public/news/NewsPage";
import { SearchPage } from "@/features/public/search/SearchPage";
import { CitizenFooter } from "@/layout/CitizenFooter";
import { resetRuntimeConfig } from "@/lib/runtimeConfig";
import { http, HttpResponse } from "msw";
import { mockListingDetail } from "@/mocks/fixtures-public";
import { server } from "@/mocks/node";
import { setMockScenarioFromSearch } from "@/mocks/scenario";

const SAMPLE_ROWS = vi.hoisted(() => [
  [["195", "138", "ONT+CLN", 13834.22, "12-5", "4", "Tờ bản đồ số 195, thửa số 138, Đặc khu Cô Tô, TP. Quảng Ninh"], [[[[[107.77, 20.99], [107.78, 20.99], [107.78, 21.0], [107.77, 20.99]]]]]],
  [["12", "5", "ONT", 120.5, "12-5", "TD", "Thôn 1, xã Đồng Tiến, Đặc khu Cô Tô, TP. Quảng Ninh"], [[[[[107.771, 20.991], [107.772, 20.991], [107.772, 20.992], [107.771, 20.991]]]]]],
  [["12", "6", "ODT", 80, "12-6", "TD", "Thôn 2, xã Đồng Tiến, Đặc khu Cô Tô, TP. Quảng Ninh"], [[[[[107.773, 20.993], [107.774, 20.993], [107.774, 20.994], [107.773, 20.993]]]]]],
  [["14", "9", "CLN", 620, "14-9", "CNV", "Thôn 3, xã Thanh Lân, Đặc khu Cô Tô, TP. Quảng Ninh"], [[[[[107.775, 20.995], [107.776, 20.995], [107.776, 20.996], [107.775, 20.995]]]]]],
  [["15", "3", "LUC", 250, "15-3", "TCQ", "Thôn 4, xã Thanh Lân, Đặc khu Cô Tô, TP. Quảng Ninh"], [[[[[107.777, 20.997], [107.778, 20.997], [107.778, 20.998], [107.777, 20.997]]]]]],
  [["15", "8", "ONT", 450, "15-8", "GDC", "Thôn 5, xã Thanh Lân, Đặc khu Cô Tô, TP. Quảng Ninh"], [[[[[107.779, 20.999], [107.78, 20.999], [107.78, 21.0], [107.779, 20.999]]]]]],
]);

vi.mock("@/features/public/map/cotoParcels", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@/features/public/map/cotoParcels")>();
  return {
    ...actual,
    loadCotoParcels: () => Promise.resolve(actual.toParcels(SAMPLE_ROWS as Parameters<typeof actual.toParcels>[0])),
  };
});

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

afterEach(() => {
  vi.unstubAllEnvs();
  resetRuntimeConfig();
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
  it("tải dữ liệu thửa đất, hiện danh sách có phân trang và ảnh bản đồ tĩnh dự phòng", async () => {
    const { container } = renderWithClient(<MapPage />);
    expect(await screen.findByText("6 thửa")).toBeInTheDocument();
    expect(screen.getAllByRole("listitem")).toHaveLength(4);
    expect(screen.getByText("Tờ 195 · Thửa 138")).toBeInTheDocument();
    expect(screen.getByText("1 / 2")).toBeInTheDocument();
    const img = container.querySelector(".mp2-poster");
    expect(img?.getAttribute("src")).toBe("/images/trang-chu-ban-do-co-to.png");
    expect(screen.getByText(/Bản đồ thửa đất/)).toBeInTheDocument();
  });

  it("tìm kiếm không dấu và lọc theo tờ, loại đất, diện tích; đặt lại bộ lọc", async () => {
    renderWithClient(<MapPage />);
    await screen.findByText("6 thửa");
    const search = screen.getByPlaceholderText("Số thửa, mã thửa, tờ/thửa hoặc địa chỉ");
    fireEvent.change(search, { target: { value: "thanh lan" } });
    expect(await screen.findByText("3 thửa khớp")).toBeInTheDocument();
    expect(screen.getAllByRole("listitem")).toHaveLength(3);

    fireEvent.change(screen.getByLabelText("Loại đất"), { target: { value: "ONT" } });
    expect(await screen.findByText("1 thửa khớp")).toBeInTheDocument();
    expect(screen.getByText("Tờ 15 · Thửa 8")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Đặt lại" }));
    expect(await screen.findByText("6 thửa")).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText("Diện tích"), { target: { value: "duoi-100" } });
    expect(await screen.findByText("1 thửa khớp")).toBeInTheDocument();
    expect(screen.getByText("Tờ 12 · Thửa 6")).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText("Tờ bản đồ"), { target: { value: "14" } });
    expect(await screen.findByText("Không có thửa đất khớp bộ lọc.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Đặt lại bộ lọc" }));
    expect(await screen.findByText("6 thửa")).toBeInTheDocument();
  });

  it("chọn kết quả hiển thị thông tin thửa, nạp chi tiết từ API, lưu và phóng tới thửa", async () => {
    const requested: string[] = [];
    server.use(
      http.get("*/api/v1/parcels/:code", ({ params }) => {
        requested.push(String(params.code));
        return HttpResponse.json({
          data: { address_text: "Thôn 1, xã Đồng Tiến, Đặc khu Cô Tô, TP. Quảng Ninh", land_type: { name: "Đất ở tại nông thôn" }, area_m2: 120.5 },
        });
      }),
    );
    renderWithClient(<MapPage />);
    await screen.findByText("6 thửa");
    const row = screen.getByRole("button", { name: /Tờ 12 · Thửa 5/ });
    fireEvent.click(row);
    expect(await screen.findByRole("heading", { name: "Tờ 12 · Thửa 5" })).toBeInTheDocument();
    expect(await screen.findByText("Đất ở tại nông thôn")).toBeInTheDocument();
    expect(requested).toEqual(["CT-12-5"]);
    expect(screen.getByText("Đất ở tại nông thôn")).toBeInTheDocument();
    expect(screen.getByText("12-5")).toBeInTheDocument();
    expect(screen.getByText("TD")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Lưu thửa" }));
    expect(await screen.findByRole("button", { name: "Đã lưu" })).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Phóng tới thửa" }));
    fireEvent.click(screen.getByRole("button", { name: "Đóng thông tin thửa" }));
    expect(screen.queryByRole("heading", { name: "Tờ 12 · Thửa 5" })).toBeNull();
  });

  it("lỗi tải dữ liệu hiện thông báo và nút thử lại", async () => {
    const actual = await import("@/features/public/map/cotoParcels");
    const spy = vi.spyOn(actual, "loadCotoParcels").mockRejectedValueOnce(new Error("500"));
    renderWithClient(<MapPage />);
    expect(await screen.findByText("Không tải được dữ liệu thửa đất Cô Tô.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Thử lại" }));
    expect(await screen.findByText("6 thửa")).toBeInTheDocument();
    spy.mockRestore();
  });
});

describe("lọc thửa đất Cô Tô", () => {
  it("bỏ dấu tiếng Việt, lọc khoảng diện tích và sắp xếp", async () => {
    const { filterParcels, NO_PARCEL_FILTERS, toParcels } = await import("@/features/public/map/cotoParcels");
    const rows = toParcels(SAMPLE_ROWS as Parameters<typeof toParcels>[0]);
    const byAddress = filterParcels(rows, { ...NO_PARCEL_FILTERS, q: "dong tien" });
    expect(byAddress.map((p) => p.parcelCode)).toEqual(["CT-12-5", "CT-12-6"]);
    const big = filterParcels(rows, { ...NO_PARCEL_FILTERS, size: "tren-500" });
    expect(big.map((p) => p.parcelCode)).toEqual(["CT-195-138", "CT-14-9"]);
    const asc = filterParcels(rows, { ...NO_PARCEL_FILTERS, sheet: "15", sort: "area-asc" });
    expect(asc.map((p) => p.area)).toEqual([250, 450]);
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

describe("C-23 Sổ cái minh bạch", () => {
  const TX_HASH = `0x${"ab".repeat(32)}`;
  const MERKLE_ROOT = `0x${"cd".repeat(32)}`;
  const ANCHOR = {
    network: "besu",
    block_number: 42,
    tx_hash: TX_HASH,
    merkle_root: MERKLE_ROOT,
    event_count: 3,
    chain_id: "92612",
    confirmed_at: "2026-12-18T08:00:00Z",
  } as const;
  const PAGE_META = { page: 1, page_size: 20, total_items: 1, total_pages: 1 };

  it("tải danh sách lô Besu và mở chi tiết có liên kết Blockscout", async () => {
    vi.stubEnv("EXPLORER_BASE_URL", "https://explorer.exchange.geoaiot.vn/");
    server.use(http.get("*/api/v1/ledger/anchors", () => HttpResponse.json({ data: [ANCHOR], meta: PAGE_META })));
    renderWithClient(<PublicLedgerPage />);

    expect(await screen.findByText("#42")).toBeInTheDocument();
    expect(within(screen.getByRole("table")).getByText("3")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Mở Blockscout" })).toHaveAttribute(
      "href",
      "https://explorer.exchange.geoaiot.vn",
    );

    const trigger = screen.getByRole("button", { name: /Xem chi tiết lô khối 42/ });
    trigger.focus();
    fireEvent.click(trigger);
    const dialog = await screen.findByRole("dialog", { name: /Chi tiết lô/ });
    expect(document.activeElement).toBe(dialog);
    expect(within(dialog).getByText(TX_HASH)).toBeInTheDocument();
    expect(within(dialog).getByText(MERKLE_ROOT)).toBeInTheDocument();
    expect(within(dialog).getByText("92612")).toBeInTheDocument();
    expect(within(dialog).getByText(/18\/12\/2026 15:00/)).toBeInTheDocument();
    const link = within(dialog).getByRole("link", { name: "Mở trên Blockscout" });
    expect(link).toHaveAttribute("href", `https://explorer.exchange.geoaiot.vn/tx/${TX_HASH}`);
    expect(link).toHaveAttribute("target", "_blank");
    expect(link.getAttribute("rel")).toContain("noopener noreferrer");
    fireEvent.click(within(dialog).getByRole("button", { name: "Đóng chi tiết" }));
    await vi.waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    expect(document.activeElement).toBe(trigger);
  });

  it("mỗi ô bảng mang nhãn cột để bố cục thẻ điện thoại giữ đủ trường", async () => {
    vi.stubEnv("EXPLORER_BASE_URL", "https://explorer.exchange.geoaiot.vn/");
    server.use(http.get("*/api/v1/ledger/anchors", () => HttpResponse.json({ data: [ANCHOR], meta: PAGE_META })));
    renderWithClient(<PublicLedgerPage />);
    await screen.findByText("#42");
    const cells = Array.from(document.querySelectorAll("table.lg-table tbody td"));
    expect(cells.map((cell) => cell.getAttribute("data-label"))).toEqual([
      "Khối",
      "Thời gian",
      "Mã giao dịch",
      "Gốc Merkle",
      "Số bản ghi",
      "Blockscout",
    ]);
  });

  it("tóm tắt lấy từ toàn sổ cái khi ở trang 2 hoặc khi đang lọc", async () => {
    const OLDER = {
      ...ANCHOR,
      block_number: 22,
      tx_hash: `0x${"99".repeat(32)}`,
      merkle_root: `0x${"88".repeat(32)}`,
      event_count: 2,
      confirmed_at: "2026-12-17T08:00:00Z",
    };
    const OLDER_META = { page: 2, page_size: 20, total_items: 25, total_pages: 2 };
    server.use(
      http.get("*/api/v1/ledger/anchors", ({ request }) => {
        const params = new URL(request.url).searchParams;
        const page = Number(params.get("page") ?? "1");
        const block = params.get("block_number");
        if (block !== null) {
          const filtered = block === "22" ? [OLDER] : [];
          return HttpResponse.json({ data: filtered, meta: { page: 1, page_size: 20, total_items: filtered.length, total_pages: filtered.length > 0 ? 1 : 0 } });
        }
        if (page === 2) return HttpResponse.json({ data: [OLDER], meta: OLDER_META });
        return HttpResponse.json({
          data: [ANCHOR],
          meta: { page: 1, page_size: 20, total_items: 25, total_pages: 2 },
        });
      }),
    );
    renderWithClient(<PublicLedgerPage />);
    expect(await screen.findByText("#42")).toBeInTheDocument();
    const stat = (name: string) => {
      const card = screen.getByText(name).closest<HTMLElement>(".lg-stat");
      if (!card) throw new Error(`Không tìm thấy thẻ tổng hợp ${name}`);
      return within(card);
    };
    expect(stat("Số lô đã ghi").getByText("25")).toBeInTheDocument();
    expect(stat("Lô gần nhất").getByText("42")).toBeInTheDocument();
    expect(stat("Thời điểm cập nhật").getByText("18/12/2026 15:00")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "2" }));
    expect(await screen.findByText("#22")).toBeInTheDocument();
    expect(stat("Số lô đã ghi").getByText("25")).toBeInTheDocument();
    expect(stat("Lô gần nhất").getByText("42")).toBeInTheDocument();
    expect(stat("Thời điểm cập nhật").getByText("18/12/2026 15:00")).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText("Mã giao dịch hoặc số khối"), { target: { value: "22" } });
    fireEvent.click(screen.getByRole("button", { name: "Tìm" }));
    expect(await screen.findByText("Hiển thị 1 / 1 lô")).toBeInTheDocument();
    expect(stat("Số lô đã ghi").getByText("25")).toBeInTheDocument();
    expect(stat("Lô gần nhất").getByText("42")).toBeInTheDocument();
    expect(stat("Thời điểm cập nhật").getByText("18/12/2026 15:00")).toBeInTheDocument();
  });

  it("sao chép ở bảng khi không có clipboard: fallback chép toàn bộ mã giao dịch và dọn textarea", async () => {
    server.use(http.get("*/api/v1/ledger/anchors", () => HttpResponse.json({ data: [ANCHOR], meta: PAGE_META })));
    const clipboardDescriptor = Object.getOwnPropertyDescriptor(navigator, "clipboard");
    const execDescriptor = Object.getOwnPropertyDescriptor(document, "execCommand");
    let copiedValue = "";
    Object.defineProperty(navigator, "clipboard", { value: undefined, configurable: true });
    Object.defineProperty(document, "execCommand", {
      configurable: true,
      value: (command: string) => {
        if (command !== "copy") return false;
        copiedValue = document.querySelector<HTMLTextAreaElement>("textarea")?.value ?? "";
        return true;
      },
    });
    try {
      renderWithClient(<PublicLedgerPage />);
      const copy = await screen.findByRole("button", { name: "Sao chép mã giao dịch" });
      fireEvent.click(copy);
      await vi.waitFor(() => expect(copiedValue).toBe(TX_HASH));
      expect(copiedValue).toBe(TX_HASH);
      expect(document.querySelector("textarea")).toBeNull();
    } finally {
      if (clipboardDescriptor) Object.defineProperty(navigator, "clipboard", clipboardDescriptor);
      else Reflect.deleteProperty(navigator, "clipboard");
      if (execDescriptor) Object.defineProperty(document, "execCommand", execDescriptor);
      else Reflect.deleteProperty(document, "execCommand");
    }
  });

  it("tìm theo số khối/tx hash gửi đúng query; rác báo lỗi không gọi API", async () => {
    const urls: URL[] = [];
    server.use(
      http.get("*/api/v1/ledger/anchors", ({ request }) => {
        urls.push(new URL(request.url));
        return HttpResponse.json({ data: [], meta: { page: 1, page_size: 20, total_items: 0, total_pages: 0 } });
      }),
    );
    renderWithClient(<PublicLedgerPage />);
    await screen.findByText("Chưa có bản ghi nào");
    expect(urls).toHaveLength(1);
    urls.length = 0;

    const input = screen.getByLabelText("Mã giao dịch hoặc số khối");
    fireEvent.change(input, { target: { value: "42" } });
    fireEvent.click(screen.getByRole("button", { name: "Tìm" }));
    await vi.waitFor(() => expect(urls).toHaveLength(1));
    expect(urls[0]?.searchParams.get("block_number")).toBe("42");
    expect(urls[0]?.searchParams.get("tx_hash")).toBeNull();
    expect(urls[0]?.searchParams.get("page")).toBe("1");
    expect(urls[0]?.searchParams.get("page_size")).toBe("20");

    urls.length = 0;
    fireEvent.change(input, { target: { value: TX_HASH } });
    fireEvent.click(screen.getByRole("button", { name: "Tìm" }));
    await vi.waitFor(() => expect(urls).toHaveLength(1));
    expect(urls[0]?.searchParams.get("tx_hash")).toBe(TX_HASH);
    expect(urls[0]?.searchParams.get("block_number")).toBeNull();

    urls.length = 0;
    fireEvent.change(input, { target: { value: "khong-hop-le" } });
    fireEvent.click(screen.getByRole("button", { name: "Tìm" }));
    expect(await screen.findByRole("alert")).toHaveTextContent(/Nhập số khối/);
    await Promise.resolve();
    expect(urls).toHaveLength(0);
  });

  it("rỗng hiển thị thông báo chưa có bản ghi, ẩn liên kết Blockscout khi chưa cấu hình", async () => {
    vi.stubEnv("EXPLORER_BASE_URL", "");
    server.use(
      http.get("*/api/v1/ledger/anchors", () =>
        HttpResponse.json({ data: [], meta: { page: 1, page_size: 20, total_items: 0, total_pages: 0 } }),
      ),
    );
    renderWithClient(<PublicLedgerPage />);
    expect(await screen.findByText("Chưa có bản ghi nào")).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /Blockscout/ })).toBeNull();
    expect(screen.queryByRole("button", { name: /Blockscout/ })).toBeNull();
  });

  it("lỗi máy chủ hiển thị thông báo và nút thử lại gọi lại API", async () => {
    let calls = 0;
    server.use(
      http.get("*/api/v1/ledger/anchors", () => {
        calls += 1;
        return HttpResponse.json(
          { error: { code: "INTERNAL_ERROR", message: "Máy chủ chưa trả về dữ liệu." } },
          { status: 500 },
        );
      }),
    );
    renderWithClient(<PublicLedgerPage />);
    expect(await screen.findByText(/Không tải được khối/)).toBeInTheDocument();
    const retry = screen.getByRole("button", { name: "Thử lại" });
    expect(calls).toBe(1);
    fireEvent.click(retry);
    await vi.waitFor(() => expect(calls).toBe(2));
  });
});

describe("Lối vào Sổ cái minh bạch", () => {
  it("C-21 có liên kết /so-cai", () => {
    renderWithClient(<VerifyCodePage />);
    const links = screen.getAllByRole("link", { name: /Sổ cái minh bạch/ });
    expect(links.some((a) => a.getAttribute("href") === "/so-cai")).toBe(true);
  });

  it("chân trang công dân có liên kết /so-cai", () => {
    render(<CitizenFooter />);
    expect(screen.getByRole("link", { name: "Sổ cái minh bạch" })).toHaveAttribute("href", "/so-cai");
  });
});

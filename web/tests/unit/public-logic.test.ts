import { describe, expect, it } from "vitest";
import { pageWindow } from "@/design/components/Pagination";
import { article55ResultView, countPassed } from "@/design/status/article55";
import { displayStep, progressSteps } from "@/design/status/caseStep";
import { groupStates, renumberStep, totalSteps } from "@/features/cases/caseListView";
import { formatK, monthLabel, periodLabel, positionLabel } from "@/features/public/land-price/landPriceView";
import { safeImageUrl } from "@/features/public/listing/ListingCard";
import { anchorView, detailSteps, isListingInactive } from "@/features/public/listing/listingView";
import { samePoint, tileConfig, toBboxParam } from "@/features/public/map/mapConfig";
import { categoryView, parseArticle } from "@/features/public/news/newsView";
import { activeFilterLabels, readSearchState, toListingsQuery, writeSearchState } from "@/features/public/search/searchFilters";
import {
  changeRatio,
  datePartsVn,
  formatArea,
  formatDate,
  formatDateTime,
  formatPercent,
  formatPricePerM2,
  formatPriceShort,
  formatVnd,
} from "@/lib/format";
import { lastMonths, periodOf, vnDate } from "@/lib/period";
import { MOCK_LISTINGS } from "@/mocks/fixtures-public";
import { filterListings } from "@/mocks/handlers-public";

describe("định dạng tiền, diện tích, giờ Việt Nam", () => {
  it("tiền đồng: số nguyên, dấu chấm nghìn", () => {
    expect(formatVnd(8_400_000)).toBe("8.400.000");
    expect(formatVnd(null)).toBe("—");
  });
  it("giá rút gọn tỷ, triệu và đơn giá triệu/m²", () => {
    expect(formatPriceShort(2_800_000_000)).toBe("2,80 tỷ");
    expect(formatPriceShort(980_000_000)).toBe("980 triệu");
    expect(formatPricePerM2(23_750_000)).toBe("23,75 tr/m²");
  });
  it("diện tích m² hai chữ số thập phân", () => {
    expect(formatArea(85.5)).toBe("85,5 m²");
    expect(formatArea(120.456)).toBe("120,46 m²");
    expect(formatArea(undefined)).toBe("—");
  });
  it("ngày giờ hiển thị theo Asia/Ho_Chi_Minh dù mốc lưu UTC", () => {
    expect(formatDate("2026-06-30T18:30:00Z")).toBe("01/07/2026");
    expect(formatDateTime("2026-06-30T18:30:00Z")).toContain("01:30");
    expect(datePartsVn("2026-12-31T17:00:00Z")).toEqual({ day: "01", monthYear: "01/2027" });
  });
  it("phần trăm null là dấu gạch, không phải 0", () => {
    expect(formatPercent(null)).toBe("—");
    expect(formatPercent(12.5)).toBe("12,50%");
  });
  it("tỷ lệ thay đổi: thiếu kỳ trước hoặc kỳ trước bằng 0 thì không tính", () => {
    expect(changeRatio(40, 32)).toBe("+25,0%");
    expect(changeRatio(30, 40)?.startsWith("−")).toBe(true);
    expect(changeRatio(40, 0)).toBeNull();
    expect(changeRatio(40, null)).toBeNull();
  });
});

describe("kỳ báo cáo theo lịch Việt Nam", () => {
  it("ngày lịch tính theo giờ Việt Nam", () => {
    expect(vnDate(new Date("2026-12-09T18:00:00Z"))).toBe("2026-12-10");
  });
  it("tháng này và sáu tháng gần nhất", () => {
    const now = new Date("2026-12-10T03:00:00Z");
    expect(periodOf("this_month", now)).toEqual({ from: "2026-12-01", to: "2026-12-10" });
    expect(lastMonths(6, now)).toEqual({ from: "2026-07-01", to: "2026-12-10" });
    expect(lastMonths(13, now).from).toBe("2025-12-01");
  });
});

describe("ánh xạ case_state → bước hiển thị (docs/07 mục 2)", () => {
  it("luồng chính", () => {
    expect(displayStep("draft")).toBe(1);
    expect(displayStep("received")).toBe(2);
    expect(displayStep("pending_leader_approval")).toBe(3);
    expect(displayStep("deposit_held")).toBe(5);
    expect(displayStep("completed")).toBe(8);
  });
  it("trạng thái dừng không tự suy bước; step_no từ API thắng", () => {
    expect(displayStep("awaiting_supplement")).toBeNull();
    expect(displayStep("rejected")).toBeNull();
    expect(displayStep("returned", 3)).toBe(3);
  });
  it("hình thức không phải chuyển nhượng còn 6 bước, đánh số lại", () => {
    expect(progressSteps("mortgage", 6)).toHaveLength(6);
    expect(progressSteps("transfer", 3).map((s) => s.status).slice(0, 4)).toEqual(["done", "done", "current", "todo"]);
    expect(totalSteps("gift")).toBe(6);
    expect(renumberStep("gift", 7)).toBe(5);
    expect(renumberStep("gift", 4)).toBeNull();
    expect(renumberStep("transfer", 4)).toBe(4);
  });
  it("tiến trình sáu nhãn của PropertyDetail ứng bước 2..7", () => {
    const s = detailSteps("published", 4);
    expect(s.map((x) => x.status)).toEqual(["done", "done", "current", "todo", "todo", "todo"]);
    expect(detailSteps("completed", 8).every((x) => x.status === "done")).toBe(true);
    expect(detailSteps(undefined, undefined).every((x) => x.status === "todo")).toBe(true);
  });
  it("nhóm lọc: rejected và returned cùng nhóm đã đóng nhưng là hai giá trị riêng", () => {
    const closed = groupStates("closed");
    expect(closed).toContain("rejected");
    expect(closed).toContain("returned");
    expect(groupStates("all")).toEqual([]);
  });
});

describe("Điều 55 và mốc sổ cái ở cổng công dân", () => {
  it("manual_check không bao giờ tính là đạt", () => {
    expect(countPassed(["pass", "pass", "manual_check", "pass"])).toBe(3);
    expect(article55ResultView("manual_check").label).not.toBe("Đạt");
  });
  it("chỉ confirmed mới là đã ghi mốc; còn lại là đang chờ", () => {
    expect(anchorView({ status: "confirmed" } as never).anchored).toBe(true);
    expect(anchorView({ status: "pending" } as never).label).toBe("Đang chờ ghi mốc");
    expect(anchorView(undefined).anchored).toBe(false);
  });
  it("tin đã gỡ hoặc hết hạn là không còn hiệu lực", () => {
    expect(isListingInactive("expired")).toBe(true);
    expect(isListingInactive("delisted")).toBe(true);
    expect(isListingInactive("published")).toBe(false);
  });
});

describe("bộ lọc tra cứu ↔ URL ↔ GET /listings", () => {
  it("đọc URL, bỏ giá trị lạ", () => {
    const s = readSearchState(new URLSearchParams("q=Ninh&gia=1-3ty&dien-tich=xyz&trang=-2"));
    expect(s).toMatchObject({ q: "Ninh", price: "1-3ty", area: "", sort: "moi-nhat", page: 1 });
  });
  it("ghi URL gọn và chuyển sang tham số API bằng đồng, m²", () => {
    const s = readSearchState(new URLSearchParams("gia=tren-5ty&dien-tich=50-100&trang-thai=cong-bo&sap-xep=gia-tang&trang=2"));
    expect(writeSearchState(s)).toBe("gia=tren-5ty&dien-tich=50-100&trang-thai=cong-bo&sap-xep=gia-tang&trang=2");
    expect(toListingsQuery(s)).toEqual({
      price_min: 5_000_000_000,
      area_min: 50,
      area_max: 100,
      status: ["published"],
      sort: "price_vnd",
      page: 2,
      page_size: 10,
    });
    expect(activeFilterLabels(s)).toEqual(["Trên 5 tỷ", "50 — 100 m²", "Đang công bố"]);
  });
  it("MSW lọc theo khoảng giá, trạng thái, bbox và sắp xếp", () => {
    const p = new URLSearchParams("price_max=1000000000&sort=price_vnd");
    const rows = filterListings(MOCK_LISTINGS, p);
    expect(rows.every((l) => l.price_vnd <= 1_000_000_000)).toBe(true);
    expect(rows.map((l) => l.price_vnd)).toEqual([...rows.map((l) => l.price_vnd)].sort((a, b) => a - b));
    const st = new URLSearchParams();
    st.append("status", "deposited");
    expect(filterListings(MOCK_LISTINGS, st).every((l) => l.status === "deposited")).toBe(true);
    const far = filterListings(MOCK_LISTINGS, new URLSearchParams("bbox=100,0,100.1,0.1"));
    expect(far).toHaveLength(0);
  });
  it("phân trang chèn dấu cách quãng", () => {
    expect(pageWindow(1, 3)).toEqual([1, 2, 3]);
    expect(pageWindow(6, 12)).toEqual([1, "gap", 5, 6, 7, "gap", 12]);
  });
});

describe("bản đồ, giá đất, tin", () => {
  it("nguồn tile: chưa đặt biến môi trường thì dùng tile giả lập", () => {
    expect(tileConfig(undefined).isMock).toBe(true);
    const t = tileConfig("https://tiles.example/");
    expect(t.isMock).toBe(false);
    expect(t.urlFor("listings")).toBe("https://tiles.example/listings/{z}/{x}/{y}");
  });
  it("bbox theo thứ tự minLon,minLat,maxLon,maxLat", () => {
    expect(toBboxParam({ west: 105.123456, south: 9.9, east: 106, north: 10.2 })).toBe("105.12346,9.9,106,10.2");
    expect(samePoint({ lon: 105.78, lat: 10.03 }, { lon: 105.78001, lat: 10.03 })).toBe(true);
    expect(samePoint(undefined, { lon: 1, lat: 1 })).toBe(false);
  });
  it("kỳ bảng giá không xác định thì trả null để chặn hiển thị số", () => {
    expect(periodLabel({ name: "Bảng giá 2026", effective_from: "2026-01-01" })).toEqual({ name: "Bảng giá 2026", effectiveFrom: "01/01/2026" });
    expect(periodLabel({ name: "x" })).toBeNull();
    expect(periodLabel(null)).toBeNull();
    expect(positionLabel("position_2")).toBe("Vị trí 2");
    expect(formatK(1.15)).toBe("1,15");
    expect(monthLabel("2026-07")).toEqual({ full: "07/2026", short: "T7" });
  });
  it("thân bài tách mục theo dòng ## và không giữ thẻ HTML thành phần tử", () => {
    const s = parseArticle("Mở đầu.\n\n## Điều 1\nDòng một\ndòng hai\n\nĐoạn hai <b>x</b>\n## Điều 2\nHết.");
    expect(s.map((x) => x.heading)).toEqual([null, "Điều 1", "Điều 2"]);
    expect(s[1]?.paragraphs).toEqual(["Dòng một dòng hai", "Đoạn hai <b>x</b>"]);
    expect(parseArticle(null)).toEqual([]);
    expect(categoryView("price_notice").label).toBe("Giá đất");
  });
  it("ảnh chỉ nhận http(s) hoặc đường dẫn nội bộ", () => {
    expect(safeImageUrl("javascript:alert(1)")).toBeNull();
    expect(safeImageUrl("data:image/png;base64,AA")).toBeNull();
    expect(safeImageUrl("//evil.example/x.png")).toBeNull();
    expect(safeImageUrl("/anh/1.jpg")).toBe("/anh/1.jpg");
    expect(safeImageUrl("https://kho.example/a.jpg")).toBe("https://kho.example/a.jpg");
  });
});

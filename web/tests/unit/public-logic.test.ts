import { describe, expect, it } from "vitest";
import { pageWindow } from "@/design/components/Pagination";
import { article55ResultView, countPassed } from "@/design/status/article55";
import { displayStep, progressSteps } from "@/design/status/caseStep";
import { groupStates, renumberStep, totalSteps } from "@/features/cases/caseListView";
import { groupAdminUnits, landTypeLabel } from "@/features/public/catalog/catalogs";
import { planningVerdict } from "@/features/public/land-price/PlanningLookup";
import { ALL_ZONES, barPercent, formatK, monthLabel, periodLabel, positionLabel, resolveSelection, zoneName } from "@/features/public/land-price/landPriceView";
import { safeImageUrl } from "@/features/public/listing/ListingCard";
import { anchorView, detailSteps, isListingInactive, legalSummary, listingHref, restrictionCheck, viewSource } from "@/features/public/listing/listingView";
import { explorerTxUrl, parseLedgerQuery, shortHash } from "@/features/public/ledger/ledgerView";
import { boundsAround, pinTone, samePoint, tileConfig, toBboxParam } from "@/features/public/map/mapConfig";
import { categoryTabs } from "@/features/public/news/NewsPage";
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
  it("PublicAnchorRef: chỉ confirmed kèm mã xác minh mới là đã ghi mốc; mã null thì đang chờ, không dựng mã", () => {
    const ok = anchorView({ status: "confirmed", verification_code: "MA-THU", anchored_at: "2026-12-06T07:32:15Z" });
    expect(ok).toMatchObject({ anchored: true, label: "Đã ghi mốc", verificationCode: "MA-THU" });
    // CC-103: máy chủ trả null tới khi chốt nguồn mã — không bao giờ hiển thị mã giả.
    const noCode = anchorView({ status: "confirmed", verification_code: null, anchored_at: "2026-12-06T07:32:15Z" });
    expect(noCode).toMatchObject({ anchored: false, label: "Đang chờ ghi mốc", verificationCode: null, anchoredAt: null });
    expect(anchorView({ status: "pending", verification_code: null, anchored_at: null }).label).toBe("Đang chờ ghi mốc");
    expect(anchorView({ status: "failed", verification_code: "X", anchored_at: null }).anchored).toBe(false);
    expect(anchorView(undefined).anchored).toBe(false);
  });
  it("kiểm bổ sung thứ năm tách khỏi Điều 55; mảng rỗng là chưa kiểm, không phải đạt", () => {
    expect(restrictionCheck([])).toBeNull();
    expect(restrictionCheck(undefined)).toBeNull();
    const pass = restrictionCheck([{ check_code: "no_right_restriction", result: "pass" }]);
    expect(legalSummary(4, pass)).toBe("Đủ 4/4 khoản Điều 55 và kiểm bổ sung");
    expect(legalSummary(4, null)).toMatch(/chưa kiểm/);
    expect(legalSummary(3, pass)).toBe("Đạt 3/4 khoản Điều 55 — chưa đủ điều kiện công bố");
  });
  it("nguồn lượt xem theo chk_view_source; đường dẫn /tin/:id", () => {
    expect(viewSource("tra-cuu")).toBe("search");
    expect(viewSource("ban-do")).toBe("map");
    expect(viewSource("da-luu")).toBe("saved");
    expect(viewSource("la")).toBe("direct");
    expect(viewSource(undefined)).toBe("direct");
    expect(listingHref("abc", "ban-do")).toBe("/tin/abc?nguon=ban-do");
    expect(listingHref("abc")).toBe("/tin/abc");
  });
  it("tin đã gỡ hoặc hết hạn là không còn hiệu lực", () => {
    expect(isListingInactive("expired")).toBe(true);
    expect(isListingInactive("delisted")).toBe(true);
    expect(isListingInactive("published")).toBe(false);
  });
});

describe("bộ lọc tra cứu ↔ URL ↔ GET /listings", () => {
  it("đọc URL, bỏ giá trị lạ", () => {
    const s = readSearchState(new URLSearchParams("q=Ninh&gia=1-3ty&dien-tich=xyz&trang=-2&phuong-xa=<x>&loai-dat=ODT"));
    expect(s).toMatchObject({ q: "Ninh", unit: "", landType: "ODT", price: "1-3ty", area: "", sort: "moi-nhat", page: 1 });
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
  it("phường xã và loại đất từ danh mục: ghi URL, tham số mảng của GET /listings, nhãn theo tên", () => {
    const s = readSearchState(new URLSearchParams("phuong-xa=GL-TA&loai-dat=ODT"));
    expect(writeSearchState(s)).toBe("phuong-xa=GL-TA&loai-dat=ODT");
    expect(toListingsQuery(s)).toMatchObject({ admin_unit_code: ["GL-TA"], land_type_code: ["ODT"] });
    expect(activeFilterLabels(s, { unit: () => "Phường Tân An", landType: () => "Đất ở tại đô thị" })).toEqual(["Phường Tân An", "Đất ở tại đô thị"]);
    const p = new URLSearchParams();
    p.append("admin_unit_code", "GL-TA");
    expect(filterListings(MOCK_LISTINGS, p).every((l) => l.admin_unit?.code === "GL-TA")).toBe(true);
  });
  it("nhóm phường xã theo địa bàn cũ, bỏ cấp thành phố, giữ thứ tự", () => {
    const groups = groupAdminUnits(
      [
        { code: "A", name: "Phường A", level: "ward", legacy_province_code: "CT" },
        { code: "T", name: "Thành phố", level: "city", legacy_province_code: null },
        { code: "B", name: "Xã B", level: "commune", legacy_province_code: "ST" },
        { code: "C", name: "Phường C", level: "ward", legacy_province_code: "CT" },
      ],
      { CT: "Cần Thơ (cũ)" },
    );
    expect(groups.map((g) => [g.label, g.units.map((u) => u.code)])).toEqual([
      ["Cần Thơ (cũ)", ["A", "C"]],
      ["Địa bàn cũ ST", ["B"]],
    ]);
    expect(landTypeLabel({ code: "ODT", name: "Đất ở tại đô thị" })).toBe("Đất ở tại đô thị (ODT)");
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
    expect(t.urlFor("listings")).toBe("https://tiles.example/listings/{z}/{x}/{y}.mvt");
  });
  it("bbox theo thứ tự minLon,minLat,maxLon,maxLat", () => {
    expect(toBboxParam({ west: 105.123456, south: 9.9, east: 106, north: 10.2 })).toBe("105.12346,9.9,106,10.2");
    expect(samePoint({ lon: 105.78, lat: 10.03 }, { lon: 105.78001, lat: 10.03 })).toBe(true);
    expect(samePoint(undefined, { lon: 1, lat: 1 })).toBe(false);
  });
  it("kỳ bảng giá không xác định thì trả null để chặn hiển thị số", () => {
    expect(periodLabel({ period_name: "Bảng giá 2026", valid_from: "2026-01-01" })).toEqual({ name: "Bảng giá 2026", effectiveFrom: "01/01/2026" });
    expect(periodLabel({ period_name: "x" })).toBeNull();
    expect(zoneName({ zone_code: "Z", name: "Đường A", admin_unit: { code: "X", name: "Phường X" } })).toBe("Đường A — Phường X");
    expect(periodLabel(null)).toBeNull();
    expect(positionLabel("position_2")).toBe("Vị trí 2");
    expect(formatK(1.15)).toBe("1,15");
    expect(monthLabel("2026-07")).toEqual({ full: "07/2026", short: "T7" });
  });
  it("lựa chọn tra giá: mặc định mục đầu, ưu tiên ODT; đường không thuộc phường đã chọn thì về mục đầu", () => {
    const units = [{ code: "U1" }, { code: "U2" }];
    const zones = [{ zone_code: "Z1" }, { zone_code: "Z2" }];
    const types = [{ code: "CLN" }, { code: "ODT" }];
    expect(resolveSelection({ unit: "", zone: "", landType: "" }, units, zones, types)).toEqual({ unit: "U1", zone: "Z1", landType: "ODT" });
    expect(resolveSelection({ unit: "U2", zone: "KHAC", landType: "CLN" }, units, zones, types)).toEqual({ unit: "U2", zone: "Z1", landType: "CLN" });
    expect(resolveSelection({ unit: "", zone: ALL_ZONES, landType: "" }, units, zones, types)?.zone).toBe(ALL_ZONES);
    expect(resolveSelection({ unit: "", zone: "", landType: "" }, units, [], types)).toBeNull();
    expect(barPercent(5, 10)).toBe(50);
    expect(barPercent(0, 10)).toBe(0);
  });
  it("quy hoạch: is_affected null là chưa có dữ liệu, không thành không vướng", () => {
    expect(planningVerdict({ is_affected: null })).toBe("Chưa có dữ liệu quy hoạch");
    expect(planningVerdict(undefined)).toBe("Chưa có dữ liệu quy hoạch");
    expect(planningVerdict({ is_affected: false })).toBe("Không vướng quy hoạch");
    expect(planningVerdict({ is_affected: true, planning_affected_area_m2: 24.5 })).toMatch(/^Vướng quy hoạch, diện tích ảnh hưởng 24,5/);
  });
  it("màu ghim theo status, cụm theo status_counts; khung nhìn quanh kết quả geocode", () => {
    expect(pinTone("published", null)).toBe("ok");
    expect(pinTone("pending_verification", null)).toBe("w");
    expect(pinTone("restricted", null)).toBe("e");
    expect(pinTone(null, { published: 10, pending_verification: 1, restricted: 1 })).toBe("e");
    expect(pinTone(null, { published: 2, pending_verification: 5 })).toBe("w");
    expect(pinTone(null, {})).toBe("m");
    expect(boundsAround({ lon: 105, lat: 10 }, 14, "1,2,3,4")).toEqual({ west: 1, south: 2, east: 3, north: 4 });
    const b = boundsAround({ lon: 105, lat: 10 }, 14, null);
    expect(b.west).toBeLessThan(105);
    expect(b.east).toBeGreaterThan(105);
  });
  it("chip chuyên mục: số từ category_counts, Tất cả là tổng; chưa có số thì không hiển thị", () => {
    const tabs = categoryTabs({ announcement: 1, policy: 2 });
    expect(tabs[0]).toEqual({ key: "all", label: "Tất cả", count: 3 });
    expect(tabs.find((t) => t.key === "guide")?.count).toBe(0);
    expect(categoryTabs(undefined).every((t) => t.count === undefined)).toBe(true);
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

describe("C-23 Sổ cái minh bạch — logic hiển thị", () => {
  const TX = `0x${"ab".repeat(32)}`;
  const ROOT = `0x${"cd".repeat(32)}`;

  it("ghép URL Blockscout, bỏ dấu / cuối; base rỗng hoặc không hợp lệ thì null", () => {
    expect(explorerTxUrl("https://explorer.exchange.geoaiot.vn", TX)).toBe(
      `https://explorer.exchange.geoaiot.vn/tx/${TX}`,
    );
    expect(explorerTxUrl("https://explorer.exchange.geoaiot.vn///", TX)).toBe(
      `https://explorer.exchange.geoaiot.vn/tx/${TX}`,
    );
    expect(explorerTxUrl("  https://explorer.exchange.geoaiot.vn/  ", TX)).toBe(
      `https://explorer.exchange.geoaiot.vn/tx/${TX}`,
    );
    expect(explorerTxUrl("", TX)).toBeNull();
    expect(explorerTxUrl("   ", TX)).toBeNull();
    expect(explorerTxUrl(undefined, TX)).toBeNull();
    expect(explorerTxUrl("javascript:alert(1)", TX)).toBeNull();
  });

  it("rút gọn mã băm còn 6 ký tự đầu, dấu lửng và 4 ký tự cuối", () => {
    expect(shortHash(TX)).toBe("0xabab…abab");
    expect(shortHash(ROOT)).toBe("0xcdcd…cdcd");
    expect(shortHash("ngan")).toBe("ngan");
  });

  it("đọc ô tìm: số khối, mã giao dịch, rỗng; chuỗi rác không hợp lệ", () => {
    expect(parseLedgerQuery("42")).toEqual({ blockNumber: 42 });
    expect(parseLedgerQuery("0")).toEqual({ blockNumber: 0 });
    expect(parseLedgerQuery(` ${TX} `)).toEqual({ txHash: TX });
    const upper = `0x${"AB".repeat(32)}`;
    expect(parseLedgerQuery(upper)).toEqual({ txHash: upper });
    expect(parseLedgerQuery("")).toBeNull();
    expect(parseLedgerQuery("   ")).toBeNull();
    expect(parseLedgerQuery("-1")).toBeNull();
    expect(parseLedgerQuery("1.5")).toBeNull();
    expect(parseLedgerQuery("0x123")).toBeNull();
    expect(parseLedgerQuery("khong-hop-le")).toBeNull();
  });
});

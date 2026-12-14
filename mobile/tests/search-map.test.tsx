import { screen } from "@testing-library/react-native";
import { MapScreen } from "@/features/map/MapScreen";
import { DEFAULT_BBOX, MAX_SPAN_DEG, MIN_SPAN_DEG, project, zoomBbox } from "@/features/map/mapView";
import { activeFilterCount, EMPTY_FILTER, toListingQuery } from "@/features/search/filters";
import { SearchScreen } from "@/features/search/SearchScreen";
import { renderScreen } from "./render";
import { setParams } from "./router-mock";

jest.mock("expo-router", () => require("./router-mock"));

beforeEach(() => setParams({}));

describe("bộ lọc tin rao bán", () => {
  test("chỉ lấy tin đang rao bán, bỏ trường rỗng", () => {
    expect(toListingQuery(EMPTY_FILTER)).toEqual({ status: ["published"], page_size: 20, sort: "-published_at" });
  });
  test("lọc theo phường, xã dùng mã đơn vị hành chính", () => {
    const q = toListingQuery({ ...EMPTY_FILTER, q: "  Hưng Phú ", unit: "31150" });
    expect(q.q).toBe("Hưng Phú");
    expect(q.admin_unit_code).toEqual(["31150"]);
    expect(activeFilterCount({ ...EMPTY_FILTER, unit: "31150", landType: "ODT" })).toBe(2);
  });
});

describe("khung nhìn bản đồ", () => {
  test("thu phóng trong giới hạn", () => {
    const tight = zoomBbox(DEFAULT_BBOX, 0.0001);
    expect(tight.e - tight.w).toBeCloseTo(MIN_SPAN_DEG);
    const wide = zoomBbox(DEFAULT_BBOX, 100);
    expect(wide.e - wide.w).toBeCloseTo(MAX_SPAN_DEG);
  });
  test("điểm ngoài khung không vẽ", () => {
    expect(project(DEFAULT_BBOX, 0, 0, 100, 100)).toBeNull();
    expect(project(DEFAULT_BBOX, DEFAULT_BBOX.w, DEFAULT_BBOX.n, 100, 100)).toEqual({ x: 0, y: 0 });
  });
});

test("tra cứu hiện kết quả từ API giả lập", async () => {
  await renderScreen(<SearchScreen />);
  expect(await screen.findByTestId("result-count")).toBeTruthy();
  expect(await screen.findByText("Đất ở, KDC Hưng Phú, phường Hưng Phú")).toBeTruthy();
  expect(screen.queryByText(/[Qq]uận|[Hh]uyện/)).toBeNull();
});

test("bản đồ hiện khung vẽ và chú giải, không có lớp quy hoạch chưa có nguồn", async () => {
  await renderScreen(<MapScreen />);
  expect(await screen.findByTestId("map-canvas")).toBeTruthy();
  expect(screen.queryByText("Vùng quy hoạch")).toBeNull();
});

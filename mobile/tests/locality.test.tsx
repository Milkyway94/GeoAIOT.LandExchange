// T4.28 (V4 lần 1, L4, M-22): giá trị riêng địa phương đọc từ cấu hình bản build, chưa đặt thì hiển thị trung tính.
import { screen } from "@testing-library/react-native";
import appConfig, { DEFAULT_APP_SCHEME as CONFIG_DEFAULT_SCHEME, parseScheme as configParseScheme } from "../app.config";
import { ComplaintsScreen } from "@/features/complaints/ComplaintsScreen";
import { HomeScreen } from "@/features/home/HomeScreen";
import { NEUTRAL_BBOX, parseMapBounds, parseMapView } from "@/features/map/mapView";
import {
  contactLine,
  DEFAULT_APP_SCHEME,
  operatorName,
  parseLegacyProvinces,
  parseScheme,
  platformName,
  readLocality,
  registryOfficeName,
  telHref,
} from "@/lib/locality";
import { renderScreen } from "./render";
import { renderSignedIn } from "./signed-in";

jest.mock("expo-router", () => require("./router-mock"));

const SAMPLE = {
  LOCALITY_NAME: "Tỉnh Giả Lập",
  REGISTRY_OFFICE_NAME: "Văn phòng Đăng ký đất đai Tỉnh Giả Lập",
  SUPPORT_HOTLINE: "1900 0000 (giả lập)",
  SUPPORT_ADDRESS: "Số 01 Đường Giả Lập",
  LEGACY_PROVINCES: "GL-A:Tỉnh Giả Lập A, GL-B ,,GL-A:Trùng",
  APP_SCHEME: "SangddMau",
};

const LOCALITY_KEYS = [
  "EXPO_PUBLIC_LOCALITY_NAME",
  "EXPO_PUBLIC_REGISTRY_OFFICE_NAME",
  "EXPO_PUBLIC_SUPPORT_HOTLINE",
  "EXPO_PUBLIC_SUPPORT_ADDRESS",
  "EXPO_PUBLIC_LEGACY_PROVINCES",
  "EXPO_PUBLIC_MAP_INITIAL_VIEW",
  "EXPO_PUBLIC_MAP_INITIAL_BOUNDS",
  "EXPO_PUBLIC_APP_SCHEME",
] as const;

describe("đọc cấu hình địa phương", () => {
  test("bộ biến mẫu: tên ghép theo địa phương, tỉnh cũ dạng mã:tên bỏ rỗng và trùng, lược đồ chữ thường", () => {
    const cfg = readLocality(SAMPLE);
    expect(platformName(cfg)).toBe("Sàn giao dịch đất đai Tỉnh Giả Lập");
    expect(operatorName(cfg)).toBe("Sở Nông nghiệp và Môi trường Tỉnh Giả Lập");
    expect(registryOfficeName(cfg)).toBe("Văn phòng Đăng ký đất đai Tỉnh Giả Lập");
    expect(contactLine(cfg)).toBe("Số 01 Đường Giả Lập · Tổng đài 1900 0000 (giả lập)");
    expect(cfg.legacyProvinces).toEqual([
      { code: "GL-A", name: "Tỉnh Giả Lập A" },
      { code: "GL-B", name: "Mã GL-B" },
    ]);
    expect(cfg.appScheme).toBe("sangddmau");
  });

  test("chưa đặt hoặc toàn khoảng trắng: tên trung tính, không có dòng liên hệ, lược đồ mặc định", () => {
    const cfg = readLocality({ LOCALITY_NAME: "  ", SUPPORT_HOTLINE: "" });
    expect(platformName(cfg)).toBe("Sàn giao dịch đất đai");
    expect(operatorName(cfg)).toBe("Sở Nông nghiệp và Môi trường");
    expect(registryOfficeName(cfg)).toBe("Văn phòng Đăng ký đất đai");
    expect(contactLine(cfg)).toBeNull();
    expect(cfg.legacyProvinces).toEqual([]);
    expect(cfg.appScheme).toBe(DEFAULT_APP_SCHEME);
  });

  test("lược đồ sai mẫu dùng mặc định thay vì sinh liên kết hỏng", () => {
    expect(parseScheme("1abc")).toBe(DEFAULT_APP_SCHEME);
    expect(parseScheme("có dấu")).toBe(DEFAULT_APP_SCHEME);
    expect(parseScheme(" sangddmau ")).toBe("sangddmau");
  });

  test("liên kết gọi điện lấy phần số đầu chuỗi tổng đài", () => {
    expect(telHref("1022 (nhánh 4)")).toBe("tel:1022");
    expect(telHref("1900 0000 (giả lập)")).toBe("tel:19000000");
    expect(telHref("+84 292.3820.000")).toBe("tel:+842923820000");
    expect(telHref("Đường dây nóng")).toBeNull();
    expect(telHref(null)).toBeNull();
  });

  test("có tên địa phương mà chưa đặt tên Văn phòng: ghép tên địa phương như web", () => {
    expect(registryOfficeName(readLocality({ LOCALITY_NAME: "Tỉnh Giả Lập" }))).toBe("Văn phòng Đăng ký đất đai Tỉnh Giả Lập");
  });

  test("tỉnh cũ: rỗng khi chưa đặt, tên có dấu hai chấm giữ nguyên", () => {
    expect(parseLegacyProvinces(undefined)).toEqual([]);
    expect(parseLegacyProvinces("M1:Tỉnh: Mẫu")).toEqual([{ code: "M1", name: "Tỉnh: Mẫu" }]);
  });

  test("khung nhìn bản đồ: MAP_INITIAL_VIEW kinh độ,vĩ độ,mức thu phóng; sai thì toàn quốc", () => {
    expect(parseMapView("105.78, 10.03, 11")).toEqual({ center: [105.78, 10.03], zoom: 11 });
    expect(parseMapView("200,10,11")).toEqual({ center: [106.0, 16.0], zoom: 5 });
    expect(parseMapView(undefined)).toEqual({ center: [106.0, 16.0], zoom: 5 });
  });

  test("khung tải ban đầu: MAP_INITIAL_BOUNDS tây,nam,đông,bắc; chưa đặt thì suy từ khung nhìn; không có cả hai thì toàn quốc", () => {
    expect(parseMapBounds("105.1, 9.2, 106, 10", undefined)).toEqual({ w: 105.1, s: 9.2, e: 106, n: 10 });
    expect(parseMapBounds("106,9,105,10", undefined)).toEqual(NEUTRAL_BBOX);
    expect(parseMapBounds("a,b,c,d", "")).toEqual(NEUTRAL_BBOX);
    expect(parseMapBounds(undefined, undefined)).toEqual(NEUTRAL_BBOX);
    const derived = parseMapBounds("", "100,10,8");
    expect(derived.w).toBeCloseTo(100 - 180 / 256);
    expect(derived.e).toBeCloseTo(100 + 180 / 256);
    expect(derived.s).toBeCloseTo(10 - 90 / 256);
    expect(derived.n).toBeCloseTo(10 + 90 / 256);
  });
});

describe("app.config.ts theo bản triển khai", () => {
  const saved = { ...process.env };
  afterEach(() => {
    process.env = { ...saved };
  });

  test("mặc định lược đồ và cách đọc lược đồ khớp src/lib/locality.ts", () => {
    expect(CONFIG_DEFAULT_SCHEME).toBe(DEFAULT_APP_SCHEME);
    // Mặc định trung tính, không mang tên địa phương (docs/10 mục 10.8.5).
    expect(DEFAULT_APP_SCHEME).toBe("sangdd");
    for (const v of [undefined, "", "SangddMau", "1abc", "a+b.c-d"]) expect(configParseScheme(v)).toBe(parseScheme(v));
  });

  test("chưa đặt biến: tên ứng dụng và định danh trung tính", () => {
    for (const k of [...LOCALITY_KEYS, "APP_SLUG", "APP_BUNDLE_ID"]) delete process.env[k];
    const cfg = appConfig({ config: {} } as Parameters<typeof appConfig>[0]);
    expect(cfg.name).toBe("Sàn GDĐĐ");
    expect(cfg.scheme).toBe(DEFAULT_APP_SCHEME);
    expect(JSON.stringify({ n: cfg.name, s: cfg.slug, sc: cfg.scheme, i: cfg.ios, a: cfg.android?.package })).not.toMatch(/Cần Thơ|cantho|can-tho/);
  });

  test("bộ biến mẫu: tên, lược đồ, định danh đổi theo biến", () => {
    process.env.EXPO_PUBLIC_LOCALITY_NAME = "Tỉnh Giả Lập";
    process.env.EXPO_PUBLIC_APP_SCHEME = "sangddmau";
    process.env.APP_SLUG = "san-gddd-mau";
    process.env.APP_BUNDLE_ID = "vn.gov.sangddmau";
    const cfg = appConfig({ config: {} } as Parameters<typeof appConfig>[0]);
    expect(cfg.name).toBe("Sàn GDĐĐ Tỉnh Giả Lập");
    expect(cfg.scheme).toBe("sangddmau");
    expect(cfg.slug).toBe("san-gddd-mau");
    expect(cfg.ios?.bundleIdentifier).toBe("vn.gov.sangddmau");
    expect(cfg.android?.package).toBe("vn.gov.sangddmau");
  });
});

test("chưa đặt biến: trang chủ không có tên địa phương, địa chỉ hay tổng đài", async () => {
  await renderScreen(<HomeScreen />);
  expect((await screen.findAllByText("Sở Nông nghiệp và Môi trường")).length).toBe(2);
  expect(screen.getByText("Sàn giao dịch đất đai")).toBeTruthy();
  expect(screen.queryByText(/Cần Thơ|Tổng đài|Lý Tự Trọng/)).toBeNull();
});

test("chưa đặt tổng đài: màn phản ánh không hiện dòng tổng đài (như web)", async () => {
  await renderSignedIn(<ComplaintsScreen />);
  expect(await screen.findByText("Kênh khác")).toBeTruthy();
  expect(screen.queryByText(/Tổng đài/)).toBeNull();
});

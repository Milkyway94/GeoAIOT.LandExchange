// T4.28 (V4 lần 1, L4, M-22): giá trị riêng địa phương đọc từ cấu hình bản build, chưa đặt thì hiển thị trung tính.
import { screen } from "@testing-library/react-native";
import appConfig, { DEFAULT_APP_SCHEME as CONFIG_DEFAULT_SCHEME, parseScheme as configParseScheme } from "../app.config";
import { HomeScreen } from "@/features/home/HomeScreen";
import { parseBbox } from "@/features/map/mapView";
import {
  contactLine,
  DEFAULT_APP_SCHEME,
  operatorName,
  parseLegacyCodes,
  parseScheme,
  platformName,
  readLocality,
  registryOfficeName,
  telHref,
} from "@/lib/locality";
import { renderScreen } from "./render";

jest.mock("expo-router", () => require("./router-mock"));

const SAMPLE = {
  LOCALITY_NAME: "Tỉnh Giả Lập",
  REGISTRY_OFFICE_NAME: "Văn phòng Đăng ký đất đai Tỉnh Giả Lập",
  SUPPORT_HOTLINE: "1900 0000 (giả lập)",
  SUPPORT_ADDRESS: "Số 01 Đường Giả Lập",
  LEGACY_PROVINCE_CODES: "GL-A, GL-B,,GL-A, sai mẫu!",
  APP_SCHEME: "SangddMau",
};

const LOCALITY_KEYS = [
  "EXPO_PUBLIC_LOCALITY_NAME",
  "EXPO_PUBLIC_REGISTRY_OFFICE_NAME",
  "EXPO_PUBLIC_SUPPORT_HOTLINE",
  "EXPO_PUBLIC_SUPPORT_ADDRESS",
  "EXPO_PUBLIC_APP_SCHEME",
] as const;

describe("đọc cấu hình địa phương", () => {
  test("bộ biến mẫu: tên ghép theo địa phương, mã tỉnh cũ lọc trùng và sai mẫu, lược đồ chữ thường", () => {
    const cfg = readLocality(SAMPLE);
    expect(platformName(cfg)).toBe("Sàn giao dịch đất đai Tỉnh Giả Lập");
    expect(operatorName(cfg)).toBe("Sở Nông nghiệp và Môi trường Tỉnh Giả Lập");
    expect(registryOfficeName(cfg)).toBe("Văn phòng Đăng ký đất đai Tỉnh Giả Lập");
    expect(contactLine(cfg)).toBe("Số 01 Đường Giả Lập · Tổng đài 1900 0000 (giả lập)");
    expect(cfg.legacyProvinceCodes).toEqual(["GL-A", "GL-B"]);
    expect(cfg.appScheme).toBe("sangddmau");
  });

  test("chưa đặt hoặc toàn khoảng trắng: tên trung tính, không có dòng liên hệ, lược đồ mặc định", () => {
    const cfg = readLocality({ LOCALITY_NAME: "  ", SUPPORT_HOTLINE: "" });
    expect(platformName(cfg)).toBe("Sàn giao dịch đất đai");
    expect(operatorName(cfg)).toBe("Sở Nông nghiệp và Môi trường");
    expect(registryOfficeName(cfg)).toBe("Văn phòng Đăng ký đất đai");
    expect(contactLine(cfg)).toBeNull();
    expect(cfg.legacyProvinceCodes).toEqual([]);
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

  test("mã tỉnh cũ rỗng khi chưa đặt", () => {
    expect(parseLegacyCodes(undefined)).toEqual([]);
  });

  test("khung bản đồ: đọc đúng mẫu, bỏ giá trị sai", () => {
    expect(parseBbox("105.1, 9.2, 106, 10")).toEqual({ w: 105.1, s: 9.2, e: 106, n: 10 });
    expect(parseBbox("106,9,105,10")).toBeNull();
    expect(parseBbox("a,b,c,d")).toBeNull();
    expect(parseBbox(undefined)).toBeNull();
  });
});

describe("app.config.ts theo bản triển khai", () => {
  const saved = { ...process.env };
  afterEach(() => {
    process.env = { ...saved };
  });

  test("mặc định lược đồ và cách đọc lược đồ khớp src/lib/locality.ts", () => {
    expect(CONFIG_DEFAULT_SCHEME).toBe(DEFAULT_APP_SCHEME);
    for (const v of [undefined, "", "SangddMau", "1abc", "a+b.c-d"]) expect(configParseScheme(v)).toBe(parseScheme(v));
  });

  test("chưa đặt biến: tên ứng dụng và định danh trung tính", () => {
    for (const k of [...LOCALITY_KEYS, "APP_SLUG", "APP_BUNDLE_ID"]) delete process.env[k];
    const cfg = appConfig({ config: {} } as Parameters<typeof appConfig>[0]);
    expect(cfg.name).toBe("Sàn GDĐĐ");
    expect(cfg.scheme).toBe(DEFAULT_APP_SCHEME);
    expect(JSON.stringify({ n: cfg.name, s: cfg.slug, i: cfg.ios, a: cfg.android?.package })).not.toMatch(/Cần Thơ|cantho|can-tho/);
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

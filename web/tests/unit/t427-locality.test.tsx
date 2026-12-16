import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { render, screen } from "@testing-library/react";
import type { ReactNode } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { RuntimeConfigProvider } from "@/app/RuntimeConfigProvider";
import { generateMetadata } from "@/app/layout";
import { legacyProvinceName, legacyProvinceOptions } from "@/features/admin/address-mapping/mappingModel";
import { LoginPage } from "@/features/login/LoginPage";
import { CitizenFooter } from "@/layout/CitizenFooter";
import {
  NEUTRAL_MAP_BOUNDS,
  NEUTRAL_MAP_VIEW,
  localityText,
  parseLegacyProvinces,
  parseMapBounds,
  parseMapView,
  withLocality,
} from "@/lib/locality";
import { readRuntimeConfig, resetRuntimeConfig, setRuntimeConfig, type RuntimeConfig } from "@/lib/runtimeConfig";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn(), prefetch: vi.fn() }),
  useSearchParams: () => new URLSearchParams(),
  usePathname: () => "/dang-nhap",
}));

afterEach(() => {
  vi.unstubAllEnvs();
  resetRuntimeConfig();
});

const EMPTY: RuntimeConfig = readRuntimeConfig({});

function withConfig(config: RuntimeConfig, ui: ReactNode) {
  return (
    <QueryClientProvider client={new QueryClient()}>
      <RuntimeConfigProvider config={config}>{ui}</RuntimeConfigProvider>
    </QueryClientProvider>
  );
}

/** Bộ biến của bản triển khai mẫu (giả lập), như values infra/helm/deployments/trien-khai-mau. */
const SAMPLE: RuntimeConfig = {
  ...EMPTY,
  localityName: "Tỉnh Mẫu (giả lập)",
  registryOfficeName: "Văn phòng Đăng ký đất đai Tỉnh Mẫu (giả lập)",
  supportHotline: "0000 (giả lập)",
  supportAddress: "Số 1 đường Mẫu (giả lập)",
  legacyProvinces: "M1:Tỉnh Mẫu Một (giả lập),M2:Tỉnh Mẫu Hai (giả lập)",
};

const CAN_THO: RuntimeConfig = {
  ...EMPTY,
  localityName: "TP. Cần Thơ",
  legacyProvinces: "92:TP Cần Thơ,93:Tỉnh Hậu Giang,94:Tỉnh Sóc Trăng",
};

describe("readRuntimeConfig — khoá địa phương (T4.27)", () => {
  it("đọc đúng tên biến môi trường của từng khoá", () => {
    const cfg = readRuntimeConfig({
      LOCALITY_NAME: " TP. Cần Thơ ",
      REGISTRY_OFFICE_NAME: "VPĐK",
      SUPPORT_HOTLINE: "1022",
      SUPPORT_ADDRESS: "Địa chỉ",
      LEGACY_PROVINCES: "92:A",
      MAP_INITIAL_VIEW: "1,2,3",
      MAP_INITIAL_BOUNDS: "0,0,1,1",
    });
    expect(cfg).toMatchObject({
      localityName: "TP. Cần Thơ",
      registryOfficeName: "VPĐK",
      supportHotline: "1022",
      supportAddress: "Địa chỉ",
      legacyProvinces: "92:A",
      mapInitialView: "1,2,3",
      mapInitialBounds: "0,0,1,1",
    });
  });
});

describe("localityText", () => {
  it("chưa cấu hình thì trung tính: bỏ tên địa phương, không tổng đài, không địa chỉ", () => {
    const t = localityText(EMPTY);
    expect(t).toEqual({
      locality: "",
      localityUpper: "",
      siteName: "Sàn giao dịch đất đai",
      agencyName: "Sở Nông nghiệp và Môi trường",
      agencyShort: "Sở NN&MT",
      registryOffice: "Văn phòng Đăng ký đất đai",
      hotline: "",
      address: "",
    });
  });

  it("có tên địa phương thì nối vào sau cụm từ chung, viết hoa tiếng Việt cho dòng thương hiệu", () => {
    const t = localityText(CAN_THO);
    expect(t.siteName).toBe("Sàn giao dịch đất đai TP. Cần Thơ");
    expect(t.agencyShort).toBe("Sở NN&MT TP. Cần Thơ");
    expect(t.localityUpper).toBe("TP. CẦN THƠ");
    expect(t.registryOffice).toBe("Văn phòng Đăng ký đất đai TP. Cần Thơ");
    expect(withLocality("phường, xã", EMPTY)).toBe("phường, xã");
  });

  it("REGISTRY_OFFICE_NAME đặt rõ thì dùng nguyên văn", () => {
    expect(localityText(SAMPLE).registryOffice).toBe("Văn phòng Đăng ký đất đai Tỉnh Mẫu (giả lập)");
  });
});

describe("parseLegacyProvinces", () => {
  it("đọc mã:tên, bỏ mục rỗng và mã trùng, mục chỉ có mã không tự suy tên", () => {
    expect(parseLegacyProvinces(" 92:TP Cần Thơ, ,93: Tỉnh Hậu Giang ,92:Trùng,95")).toEqual([
      { code: "92", name: "TP Cần Thơ" },
      { code: "93", name: "Tỉnh Hậu Giang" },
      { code: "95", name: "Mã 95" },
    ]);
    expect(parseLegacyProvinces("")).toEqual([]);
  });

  it("bộ lọc màn A-13 và báo cáo lấy danh sách từ cấu hình", () => {
    setRuntimeConfig(SAMPLE);
    expect(legacyProvinceOptions().map((p) => p.code)).toEqual(["M1", "M2"]);
    expect(legacyProvinceName("M2")).toBe("Tỉnh Mẫu Hai (giả lập) (cũ)");
    expect(legacyProvinceName("92")).toBe("92");
  });
});

describe("khung nhìn bản đồ", () => {
  it("sai dạng hoặc chưa đặt thì khung trung tính toàn quốc", () => {
    expect(parseMapView("")).toEqual(NEUTRAL_MAP_VIEW);
    expect(parseMapView("200,10,5")).toEqual(NEUTRAL_MAP_VIEW);
    expect(parseMapView("a,b,c")).toEqual(NEUTRAL_MAP_VIEW);
    expect(parseMapBounds("", "")).toEqual(NEUTRAL_MAP_BOUNDS);
  });

  it("đọc tâm, mức thu phóng và khung; thiếu khung thì suy quanh tâm", () => {
    expect(parseMapView("105.78,10.03,11")).toEqual({ center: [105.78, 10.03], zoom: 11 });
    expect(parseMapBounds("105.3,9.5,106.2,10.35", "")).toEqual({ west: 105.3, south: 9.5, east: 106.2, north: 10.35 });
    const b = parseMapBounds("", "100,10,8");
    expect(b.west).toBeLessThan(100);
    expect(b.east).toBeGreaterThan(100);
    expect(b.south).toBeLessThan(10);
    expect(b.north).toBeGreaterThan(10);
  });
});

describe("màn hình theo bộ biến (một ảnh cho mọi bản triển khai)", () => {
  it("/dang-nhap với bộ mẫu không còn chữ Cần Thơ", () => {
    const { container } = render(
      withConfig(SAMPLE, <LoginPage />),
    );
    expect(container.textContent).not.toMatch(/Cần Thơ|CẦN THƠ/);
    expect(screen.getByText("TỈNH MẪU (GIẢ LẬP)")).toBeInTheDocument();
    expect(container.textContent).toContain("Sở Nông nghiệp và Môi trường Tỉnh Mẫu (giả lập)");
  });

  it("/dang-nhap với bộ Cần Thơ hiện tên thành phố", () => {
    render(
      withConfig(CAN_THO, <LoginPage />),
    );
    expect(screen.getByText("TP. CẦN THƠ")).toBeInTheDocument();
    expect(screen.getByText("© 2026 Sở NN&MT TP. Cần Thơ")).toBeInTheDocument();
  });

  it("/dang-nhap chưa cấu hình thì ẩn dòng tên địa phương, không bịa tên", () => {
    const { container } = render(
      withConfig(EMPTY, <LoginPage />),
    );
    expect(container.querySelector(".l-brand__city")).toBeNull();
    expect(container.textContent).toContain("© 2026 Sở NN&MT");
  });

  it("chân trang hiện địa chỉ khi có SUPPORT_ADDRESS, ẩn khi chưa đặt", () => {
    const sample = render(
      withConfig(SAMPLE, <CitizenFooter />),
    );
    expect(sample.container.textContent).toContain("Số 1 đường Mẫu (giả lập)");
    sample.unmount();
    const empty = render(
      withConfig(EMPTY, <CitizenFooter />),
    );
    expect(empty.container.querySelector(".c-footer__agency")?.textContent).toBe("Sở Nông nghiệp và Môi trường");
  });

  it("tiêu đề trang đọc LOCALITY_NAME lúc gọi, không nhúng lúc build", () => {
    vi.stubEnv("LOCALITY_NAME", "Tỉnh Mẫu (giả lập)");
    expect(generateMetadata().title).toEqual({
      default: "Sàn giao dịch đất đai Tỉnh Mẫu (giả lập)",
      template: "%s — Sàn giao dịch đất đai Tỉnh Mẫu (giả lập)",
    });
    vi.stubEnv("LOCALITY_NAME", "");
    expect(generateMetadata().description).toBe("Sàn giao dịch quyền sử dụng đất do Sở Nông nghiệp và Môi trường vận hành.");
  });
});

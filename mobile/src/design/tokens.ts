// Token màu, chữ, khoảng cách theo docs/08 (mục 8.1–8.4). Không viết mã màu trực tiếp trong thành phần.
// Chế độ sáng là mặc định (8.2); chế độ tối chỉ bật khi người dùng chọn.

export interface Palette {
  bg: string;
  bg2: string;
  sf: string;
  tx: string;
  tx2: string;
  tx3: string;
  bd: string;
  bd2: string;
  pri: string;
  prih: string;
  pril: string;
  pri15: string;
  acc: string;
  accl: string;
  ok: string;
  okl: string;
  warn: string;
  warnl: string;
  err: string;
  errl: string;
  info: string;
  infol: string;
  /** Chữ trên nền --pri: trắng ở chế độ sáng, màu nền tối ở chế độ tối (8.2). */
  onPri: string;
}

export const LIGHT: Palette = {
  bg: "#F5F7F8",
  bg2: "#EDF0F3",
  sf: "#FFFFFF",
  tx: "#17212B",
  tx2: "#52606D",
  tx3: "#64748B",
  bd: "#DDE3E8",
  bd2: "#E8ECF0",
  pri: "#164E63",
  prih: "#123D4D",
  pril: "#EAF3F5",
  pri15: "rgba(22,78,99,.06)",
  acc: "#B58A42",
  accl: "#FDF8EE",
  ok: "#18794E",
  okl: "#ECFDF5",
  warn: "#A16207",
  warnl: "#FFFBEB",
  err: "#B42318",
  errl: "#FEF2F2",
  info: "#175CD3",
  infol: "#EFF6FF",
  onPri: "#FFFFFF",
};

export const DARK: Palette = {
  bg: "#0f172a",
  bg2: "#0c1322",
  sf: "#1e293b",
  tx: "#f1f5f9",
  tx2: "#94a3b8",
  tx3: "#64748b",
  bd: "#334155",
  bd2: "#293548",
  pri: "#2dd4bf",
  prih: "#5eead4",
  pril: "rgba(45,212,191,.08)",
  pri15: "rgba(45,212,191,.04)",
  acc: "#d4a853",
  accl: "rgba(212,168,83,.08)",
  ok: "#34d399",
  okl: "rgba(52,211,153,.1)",
  warn: "#fbbf24",
  warnl: "rgba(251,191,36,.1)",
  err: "#f87171",
  errl: "rgba(248,113,113,.1)",
  info: "#60a5fa",
  infol: "rgba(96,165,250,.1)",
  onPri: "#0f172a",
};

/** Thang khoảng cách 8.4: 4, 8, 12, 16, 20, 24, 32, 40, 48, 64. */
export const SPACE = { s4: 4, s8: 8, s12: 12, s16: 16, s20: 20, s24: 24, s32: 32, s40: 40, s48: 48, s64: 64 } as const;

/** Bán kính 8.4: thẻ và nút trên điện thoại 10px; nhãn 6px; .chip 20px và .tabi 16px là hai ngoại lệ bo tròn. */
export const RADIUS = { tiny: 3, badge: 6, card: 10, chip: 20, tabi: 16 } as const;

/** Cỡ chữ trên điện thoại (8.3, 8.7): tiêu đề 15–17px, nội dung 13–16px, không dưới 13px. */
export const FONT_SIZE = { cap: 13, body: 14, field: 15, input: 16, sec: 17, title: 20, big: 25, hero: 22 } as const;

/** Họ chữ Be Vietnam Pro theo cân nặng (React Native cần tên họ riêng cho từng cân nặng). */
export const FONT_FAMILY = {
  400: "BeVietnamPro_400Regular",
  500: "BeVietnamPro_500Medium",
  600: "BeVietnamPro_600SemiBold",
  700: "BeVietnamPro_700Bold",
} as const;

export type FontWeight = keyof typeof FONT_FAMILY;

/** Font đơn cách chỉ cho mã hồ sơ, mã băm, số tài khoản (8.3). */
export const MONO_FAMILY = "monospace";

/** Vùng chạm tối thiểu 44px (8.8). */
export const TOUCH_MIN = 44;

/** Chiều cao nút trên điện thoại (.btn): 50px. */
export const BUTTON_HEIGHT = 50;

export type Tone = "ok" | "w" | "e" | "i" | "n" | "m";

export function toneColors(p: Palette, tone: Tone): { fg: string; bg: string } {
  switch (tone) {
    case "ok":
      return { fg: p.ok, bg: p.okl };
    case "w":
      return { fg: p.warn, bg: p.warnl };
    case "e":
      return { fg: p.err, bg: p.errl };
    case "i":
      return { fg: p.info, bg: p.infol };
    default:
      return { fg: p.tx3, bg: p.bg2 };
  }
}

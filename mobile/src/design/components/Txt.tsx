import { Text, type TextProps, type TextStyle } from "react-native";
import { useTheme } from "../theme";
import { FONT_FAMILY, FONT_SIZE, MONO_FAMILY, type FontWeight, type Palette } from "../tokens";

/** Biến thể chữ theo thang 8.3 cho điện thoại. */
export type TxtVariant = "hero" | "title" | "sec" | "body" | "field" | "lb" | "vl" | "cap" | "big";
type ColorKey = keyof Pick<Palette, "tx" | "tx2" | "tx3" | "pri" | "ok" | "warn" | "err" | "info" | "acc" | "onPri">;

const VARIANT: Readonly<Record<TxtVariant, { size: number; weight: FontWeight; color: ColorKey; lh: number }>> = {
  hero: { size: FONT_SIZE.hero, weight: 700, color: "tx", lh: 30 },
  title: { size: FONT_SIZE.title, weight: 700, color: "tx", lh: 27 },
  sec: { size: FONT_SIZE.sec, weight: 600, color: "tx", lh: 24 },
  field: { size: FONT_SIZE.field, weight: 600, color: "tx", lh: 21 },
  body: { size: FONT_SIZE.body, weight: 400, color: "tx2", lh: 21 },
  lb: { size: FONT_SIZE.cap, weight: 400, color: "tx3", lh: 18 },
  vl: { size: FONT_SIZE.field, weight: 500, color: "tx", lh: 21 },
  cap: { size: FONT_SIZE.cap, weight: 400, color: "tx3", lh: 19 },
  big: { size: FONT_SIZE.big, weight: 700, color: "tx", lh: 31 },
};

export interface TxtProps extends TextProps {
  v?: TxtVariant;
  w?: FontWeight;
  c?: ColorKey;
  /** Số thẳng cột (.tn) — bắt buộc cho tiền, diện tích, ngày dạng số. */
  tn?: boolean;
  /** Font đơn cách (.mono) — chỉ cho mã hồ sơ, mã băm, số tài khoản. */
  mono?: boolean;
  align?: TextStyle["textAlign"];
}

export function Txt({ v = "body", w, c, tn, mono, align, style, ...rest }: TxtProps) {
  const { c: p } = useTheme();
  const spec = VARIANT[v];
  const weight = w ?? spec.weight;
  const base: TextStyle = {
    fontSize: spec.size,
    lineHeight: spec.lh,
    color: p[c ?? spec.color],
    fontFamily: mono ? MONO_FAMILY : FONT_FAMILY[weight],
    fontWeight: mono ? (String(weight) as TextStyle["fontWeight"]) : undefined,
    fontVariant: tn ? ["tabular-nums"] : undefined,
    textAlign: align,
  };
  return <Text {...rest} style={[base, style]} />;
}

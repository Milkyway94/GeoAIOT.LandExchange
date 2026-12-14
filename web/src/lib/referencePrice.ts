// Giá tham chiếu nhà nước (bảng giá đất × hệ số K) và tỉ lệ lệch của giá khai (V2 lần 5, G-REFPRICE).
// Hai giá trị phải nhất quán: chưa xác định được giá tham chiếu thì không hiện tỉ lệ lệch (không hiện "0%").

/** Giá tham chiếu dùng được: số nguyên đồng dương. 0, null, undefined đều là "chưa xác định". */
export function knownReference(...candidates: readonly (number | null | undefined)[]): number | null {
  for (const v of candidates) {
    if (typeof v === "number" && Number.isFinite(v) && v > 0) return v;
  }
  return null;
}

/**
 * Tỉ lệ lệch chỉ có nghĩa khi có cả giá tham chiếu lẫn số liệu lệch. Thiếu một vế thì null để giao diện hiện
 * dấu gạch hoặc bỏ câu, không hiện 0%.
 */
export function deviationOrNull(reference: number | null, pct: number | null | undefined): number | null {
  if (reference === null) return null;
  if (typeof pct !== "number" || !Number.isFinite(pct)) return null;
  return pct;
}

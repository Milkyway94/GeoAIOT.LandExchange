import { formatAreaUnits, formatPctUnits, shareMessage, type ShareTotal } from "./typeView";

interface ShareTotalBlockProps {
  total: ShareTotal;
  parcelAreaUnits: number;
  compact?: boolean;
}

/** UI-20 Khối kiểm tổng phần trăm: tổng theo phần trăm và diện tích; thiếu hoặc vượt thì nêu lệch bao nhiêu. */
export function ShareTotalBlock({ total, parcelAreaUnits, compact }: ShareTotalBlockProps) {
  const tone = total.ok ? "is-ok" : total.count === 0 ? "is-empty" : "is-err";
  return (
    <div className={`st-total ${tone}`} role="status" aria-live="polite">
      <div className="st-total__nums">
        <span className="st-total__pct tn">{formatPctUnits(total.pctUnits)}</span>
        <span className="st-total__area tn">
          {formatAreaUnits(total.areaUnits)} / {formatAreaUnits(parcelAreaUnits)}
          {total.ok ? " — khớp" : ""}
        </span>
      </div>
      <p className="st-total__msg">{shareMessage(total)}</p>
      {compact ? null : (
        <p className="cc-sub">
          Ràng buộc tổng bằng 100% được thực thi ở cơ sở dữ liệu, không chỉ trên trình duyệt, nên không gửi được hồ sơ lệch tổng bằng
          bất kỳ cách nào.
        </p>
      )}
    </div>
  );
}

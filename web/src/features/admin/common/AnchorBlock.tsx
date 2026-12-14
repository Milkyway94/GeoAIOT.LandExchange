import { formatDateTime, formatInt } from "@/lib/format";
import { anchorDisplay, type AnchorRef } from "./anchor";

/**
 * Khối mốc trên sổ cái (UI-13) ở cổng quản trị. Không có thao tác nào: không nút ghi lại, không nút
 * bỏ qua, không công tắc. Chờ ghi mốc thì nói rõ "đang chờ ghi mốc", không hiển thị mã nào.
 */
export function AnchorBlock({ anchor }: { anchor: AnchorRef | null | undefined }) {
  const v = anchorDisplay(anchor);
  return (
    <div className="a-anchor">
      {v.kind === "none" ? <p className="a-anchor__note">{v.text}</p> : null}
      {v.kind === "unknown" ? (
        <p className="a-anchor__note">{v.text}. Quyết định đã ghi nhật ký kiểm toán; mã chỉ hiển thị khi đọc được lô đã xác nhận.</p>
      ) : null}
      {v.kind === "pending" ? (
        <>
          <p className="a-anchor__status a-anchor__status--pending">
            <span className="bd bd-w">{v.text}</span>
          </p>
          <p className="a-anchor__note">
            {v.networkLabel ? `Lớp sổ cái: ${v.networkLabel}. ` : ""}
            Quyết định đã ghi nhật ký kiểm toán; mã sẽ hiển thị khi lớp sổ cái xác nhận lô.
            {v.retrying ? " Lần ghi trước chưa thành công, hệ thống tự thử lại." : ""}
          </p>
        </>
      ) : null}
      {v.kind === "confirmed" ? (
        <dl className="a-kv a-kv--stack">
          <div>
            <dt>{v.codeLabel}</dt>
            <dd className="mono a-anchor__code">{v.code}</dd>
          </div>
          <div>
            <dt>Lớp sổ cái ghi mốc</dt>
            <dd>
              {v.networkLabel} <span className="bd bd-ok">{v.text}</span>
            </dd>
          </div>
          <div>
            <dt>Số khối</dt>
            <dd className="tn">{v.blockNumber === null ? "—" : `#${formatInt(v.blockNumber)}`}</dd>
          </div>
          <div>
            <dt>Số sự kiện</dt>
            <dd className="tn">{formatInt(v.eventCount)}</dd>
          </div>
          <div>
            <dt>Xác nhận lúc</dt>
            <dd className="tn">{formatDateTime(v.confirmedAt)}</dd>
          </div>
        </dl>
      ) : null}
      <p className="a-anchor__rule">
        Mọi thao tác duyệt, từ chối và sửa dữ liệu pháp lý đều ghi mốc, không thể tắt và không thể chỉnh sửa về sau.
      </p>
    </div>
  );
}

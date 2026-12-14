"use client";

import type { components } from "@/api/generated/transaction-service";
import { CASE_TYPE_LABEL } from "@/features/cases/caseListView";
import { CitizenBlock } from "../shared/CitizenBlock";
import { useCompatibility } from "./queries";
import { COMPAT_LABEL, TYPE_ORDER, compatCell, findCompat } from "./typeView";

type CaseType = components["schemas"]["CaseType"];

interface CompatibilityMatrixProps {
  /** Hàng muốn đánh dấu (hình thức đang khai ở C-18..C-20); không có thì không đánh dấu. */
  highlight?: CaseType;
}

/** UI-24 Bảng ma trận tương thích 5x5: ba trạng thái ô, ô chờ duyệt không giống ô mở được. */
export function CompatibilityMatrix({ highlight }: CompatibilityMatrixProps) {
  const q = useCompatibility();
  return (
    <CitizenBlock
      query={q}
      blockName="Ma trận tương thích"
      forbiddenWhat="xem ma trận tương thích"
      isEmpty={(d) => (d.data ?? []).length === 0}
      empty={{ title: "Ma trận tương thích chưa được nạp", reason: "Hệ thống tạm chặn mọi cặp hình thức chưa có quy tắc cho tới khi nạp đủ." }}
    >
      {(d) => {
        const rows = d.data ?? [];
        const incomplete = (d.meta?.loaded_pairs ?? rows.length) < 25;
        return (
          <>
            {incomplete ? (
              <p className="cd cd--alert-warn sb-note" role="status">
                Ma trận chưa nạp đủ 25 cặp; cặp còn thiếu bị chặn cho tới khi được nạp.
              </p>
            ) : null}
            <div className="table-wrap st-matrix-wrap">
              <table className="table st-matrix">
                <caption className="sr-only">Ma trận tương thích giữa các hình thức giao dịch trên cùng một thửa đất</caption>
                <thead>
                  <tr>
                    <th scope="col">Hồ sơ đang mở ↓ · Hồ sơ muốn mở →</th>
                    {TYPE_ORDER.map((t) => (
                      <th key={t} scope="col">
                        {CASE_TYPE_LABEL[t]}
                      </th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {TYPE_ORDER.map((open) => (
                    <tr key={open} className={highlight === open ? "is-hl" : undefined}>
                      <th scope="row">{CASE_TYPE_LABEL[open]}</th>
                      {TYPE_ORDER.map((wanted) => {
                        const cell = findCompat(rows, open, wanted);
                        const state = compatCell(cell);
                        return (
                          <td key={wanted} className={`st-cell st-cell--${state}`} title={cell?.reason}>
                            {COMPAT_LABEL[state]}
                            {state !== "blocked" && cell?.requires_disjoint_area ? <span className="st-cell__sub">phần không chồng lấn</span> : null}
                          </td>
                        );
                      })}
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <ul className="st-legend" aria-label="Chú giải">
              <li>
                <span className="st-cell st-cell--allowed st-legend__sw" aria-hidden="true" /> Mở được cùng lúc
              </li>
              <li>
                <span className="st-cell st-cell--blocked st-legend__sw" aria-hidden="true" /> Không mở được cùng lúc
              </li>
              <li>
                <span className="st-cell st-cell--pending st-legend__sw" aria-hidden="true" /> Chờ Văn phòng Đăng ký đất đai duyệt quy tắc
              </li>
            </ul>
            <p className="cc-sub">
              Ô chờ duyệt là quy tắc chưa có xác nhận duyệt của Văn phòng Đăng ký đất đai thành phố. Kết luận mở được hay không trên
              thửa đang chọn là kết quả kiểm của hệ thống ở từng thẻ; hệ thống kiểm lại ràng buộc này khi tạo và khi gửi hồ sơ.
            </p>
          </>
        );
      }}
    </CitizenBlock>
  );
}

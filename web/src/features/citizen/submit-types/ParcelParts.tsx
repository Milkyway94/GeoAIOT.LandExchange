"use client";

import type { components } from "@/api/generated/transaction-service";
import { CASE_TYPE_LABEL } from "@/features/cases/caseListView";
import { formatArea, formatDate } from "@/lib/format";
import { CitizenBlock } from "../shared/CitizenBlock";
import { useAllowedCaseTypes, useCompatibility } from "./queries";
import { COMPAT_LABEL, compatCell, findCompat } from "./typeView";

type CaseType = components["schemas"]["CaseType"];

interface ParcelPartsProps {
  parcelCode: string;
  caseType: CaseType;
  /** Mã hồ sơ đang khai: không liệt kê chính nó trong các hồ sơ khác. */
  ownCaseCode?: string | null;
}

/**
 * UI-25 Khối phần đất: diện tích thửa, phần đang bị ràng buộc bởi hồ sơ một phần, phần còn trống, và từng hồ sơ đang mở
 * trên thửa kèm kết luận tương thích với hình thức đang khai (GET allowed-case-types, GET transaction-type-compatibility).
 */
export function ParcelParts({ parcelCode, caseType, ownCaseCode }: ParcelPartsProps) {
  const q = useAllowedCaseTypes(parcelCode);
  const compat = useCompatibility();
  return (
    <CitizenBlock query={q} blockName="Tình trạng phần đất" forbiddenWhat="xem tình trạng thửa đất">
      {(d) => {
        const a = d.data;
        if (!a) return null;
        const others = (a.open_cases ?? []).filter((c) => c.case_code !== ownCaseCode);
        return (
          <div className="st-parts">
            <dl className="st-parts__nums">
              <div>
                <dt className="lb">Tổng diện tích thửa</dt>
                <dd className="tn">{formatArea(a.area_m2)}</dd>
              </div>
              <div>
                <dt className="lb">Đang thuộc hồ sơ một phần khác</dt>
                <dd className="tn">{formatArea(a.committed_partial_area_m2 ?? 0)}</dd>
              </div>
              <div>
                <dt className="lb">Còn trống</dt>
                <dd className="tn">{formatArea(a.remaining_partial_area_m2 ?? a.area_m2)}</dd>
              </div>
            </dl>
            {others.length === 0 ? (
              <p className="cc-sub">Thửa {a.parcel_code} hiện không có hồ sơ nào khác đang mở.</p>
            ) : (
              <ul className="st-parts__list">
                {others.map((c) => {
                  const cell = compatCell(findCompat(compat.data?.data ?? [], c.case_type ?? "transfer", caseType));
                  return (
                    <li key={c.case_code}>
                      <span>
                        <strong>{c.case_type ? CASE_TYPE_LABEL[c.case_type] : "Hồ sơ"}</strong> <span className="mono">{c.case_code}</span>
                        {c.is_partial ? ` · ${formatArea(c.partial_area_m2)}${c.partial_description ? ` · ${c.partial_description}` : ""}` : " · toàn bộ thửa"}
                        {c.lease_to ? ` · Hợp đồng đến ${formatDate(c.lease_to)}` : null}
                      </span>
                      {compat.isSuccess ? (
                        <span className={`st-cell st-cell--${cell} st-parts__verdict`}>{COMPAT_LABEL[cell]}</span>
                      ) : null}
                    </li>
                  );
                })}
              </ul>
            )}
            <p className="cc-sub">
              Hệ thống so phần đất của hồ sơ mới với từng hồ sơ đang mở. Chồng lấn dù một mét vuông thì hồ sơ bị chặn ngay ở bước
              khai, không chờ cán bộ xét.
            </p>
          </div>
        );
      }}
    </CitizenBlock>
  );
}

"use client";

import { useQuery } from "@tanstack/react-query";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { formatInt, unitName } from "@/lib/format";
import type { Period } from "@/lib/period";

const TOP_UNITS = 4;

/**
 * Khối "Giao dịch theo địa bàn" (A-01): GET /admin/reports/by-admin-unit hai lần —
 * group_by=legacy_province (ba địa bàn trước sắp xếp) và group_by=admin_unit, sort=-case_count (top phường, xã).
 * Số liệu đã lọc theo phạm vi dữ liệu của cán bộ ở tầng truy vấn (ràng buộc 10).
 */
export function AreaBreakdown({ period }: { period: Period }) {
  const base = { period_from: period.from, period_to: period.to };
  const legacy = useQuery({
    queryKey: ["admin", "by-admin-unit", "legacy_province", period],
    queryFn: () =>
      unwrap(api.reporting.GET("/admin/reports/by-admin-unit", { params: { query: { ...base, group_by: "legacy_province" } } })),
  });
  const units = useQuery({
    queryKey: ["admin", "by-admin-unit", "admin_unit", period],
    queryFn: () =>
      unwrap(
        api.reporting.GET("/admin/reports/by-admin-unit", {
          params: { query: { ...base, group_by: "admin_unit", sort: "-case_count", page_size: TOP_UNITS } },
        }),
      ),
  });
  const empty = {
    title: "Chưa có giao dịch trong kỳ",
    reason: "Không có hồ sơ nào trong phạm vi dữ liệu của bạn trong kỳ đã chọn.",
  };
  return (
    <div className="a-block__body a-area">
      <div>
        <div className="a-area__head">
          <h3 className="lb">Theo địa bàn trước sắp xếp</h3>
          <MockNote />
        </div>
        <QueryBlock query={legacy} blockName="Theo địa bàn trước sắp xếp" isEmpty={(d) => d.data.length === 0} empty={empty}>
          {(d) => (
            <ul className="a-area__list">
              {d.data.map((r) => {
                const units = (r.ward_count ?? 0) + (r.commune_count ?? 0);
                return (
                  <li key={r.legacy_province_code ?? r.legacy_province_name} className="a-area__row">
                    <span>
                      {r.legacy_province_name ?? r.legacy_province_code}
                      {units > 0 ? <span className="a-area__sub tn"> — {formatInt(units)} phường, xã</span> : null}
                    </span>
                    <span className="tn a-area__num">{formatInt(r.case_count)}</span>
                  </li>
                );
              })}
            </ul>
          )}
        </QueryBlock>
      </div>
      <div>
        <h3 className="lb">Top phường, xã</h3>
        <QueryBlock query={units} blockName="Top phường, xã" isEmpty={(d) => d.data.length === 0} empty={empty}>
          {(d) => (
            <ol className="a-area__list">
              {d.data.map((r) => (
                <li key={r.admin_unit?.code ?? r.registry_branch?.name} className="a-area__row">
                  <span>{unitName(r.admin_unit)}</span>
                  <span className="tn a-area__num">{formatInt(r.case_count)}</span>
                </li>
              ))}
            </ol>
          )}
        </QueryBlock>
      </div>
    </div>
  );
}

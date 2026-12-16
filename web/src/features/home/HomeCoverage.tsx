"use client";

import { useQuery } from "@tanstack/react-query";
import Link from "next/link";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { formatDate, formatInt, formatPercent, unitName } from "@/lib/format";
import { withLocality } from "@/lib/locality";

const TOP_UNITS = 4;
const RATE_PENDING_NOTE = "Tỷ lệ chưa có số liệu: tổng số thửa của thành phố chưa được chốt nguồn.";

/** Một nguồn cho khối số liệu tổng hợp và khối Phạm vi triển khai: GET /digitization-coverage (T1.C2). */
export function useCoverage() {
  return useQuery({
    queryKey: ["digitization-coverage"],
    queryFn: () => unwrap(api.reporting.GET("/digitization-coverage")),
  });
}

/** Phần trăm dạng chữ kèm thanh tiến độ; null thì dấu gạch và không vẽ thanh (8.5 .pb phải kèm số). */
function Rate({ pct, label }: { pct: number | null; label: string }) {
  if (pct === null) {
    return (
      <span className="tn h-cov__rate" aria-label={`${label}: chưa có số liệu`}>
        —
      </span>
    );
  }
  return <span className="tn h-cov__rate">{formatPercent(pct)}</span>;
}

function Bar({ pct }: { pct: number | null }) {
  if (pct === null) return null;
  return (
    <div className="pb h-cov__bar" aria-hidden="true">
      <i style={{ width: `${Math.min(100, Math.max(0, pct))}%` }} />
    </div>
  );
}

/**
 * Bốn chỉ số trang chủ (C-01). Ba chỉ số lấy từ /digitization-coverage; "giao dịch trên sàn" chưa có
 * định nghĩa và endpoint (docs/07 mục 2, bảng endpoint còn thiếu, mục 2) nên luôn là dấu gạch.
 */
export function HomeStats() {
  const query = useCoverage();
  return (
    <section className="c-section" aria-label="Số liệu tổng hợp">
      <QueryBlock query={query} blockName="Số liệu tổng hợp">
        {({ data }) => {
          const t = data.totals;
          const stats = [
            { label: "thửa đất đã số hoá", value: formatInt(t.digitized_parcel_count) },
            // CẦN CHỐT: docs/07 mục 2 (bảng endpoint còn thiếu, mục 2) — chỉ số "giao dịch trên sàn" chưa có nguồn.
            { label: "giao dịch trên sàn", value: "—" },
            { label: "phường, xã triển khai", value: formatInt(t.admin_unit_count) },
            // CẦN CHỐT: D-07, CC-39 — mẫu số tỷ lệ số hoá; hợp đồng trả null tới khi chốt.
            { label: "tỷ lệ số hoá", value: formatPercent(t.digitized_rate_pct) },
          ];
          return (
            <>
              <dl className="h-stats">
                {stats.map((s) => (
                  <div key={s.label} className="cd h-stat">
                    <dt className="h-stat__label">{s.label}</dt>
                    <dd className="tn h-stat__value" aria-label={s.value === "—" ? `${s.label}: chưa có số liệu` : undefined}>
                      {s.value}
                    </dd>
                  </div>
                ))}
              </dl>
              <p className="h-stats__note">
                Dấu gạch là chỉ số chưa có số liệu, không phải số 0. <MockNote />
              </p>
            </>
          );
        }}
      </QueryBlock>
    </section>
  );
}

/** Khối "Phạm vi triển khai" (Main.dc.html): ba địa bàn trước sắp xếp và phường, xã số hoá cao nhất. */
export function HomeCoverage() {
  const query = useCoverage();
  return (
    <section className="c-section--band" aria-labelledby="h-cov-title">
      <div className="h-block-head">
        <div>
          <h2 id="h-cov-title" className="c-h2">
            Phạm vi triển khai
          </h2>
          {query.data ? (
            <p className="c-lead tn">
              {formatInt(query.data.data.totals.admin_unit_count)} {withLocality("phường, xã")} · Cập nhật{" "}
              {formatDate(query.data.meta.aggregated_at)}
            </p>
          ) : null}
        </div>
        <div className="h-block-head__aside">
          <MockNote />
          <Link href="/ban-do" className="h-more">
            Xem bản đồ →
          </Link>
        </div>
      </div>
      <QueryBlock
        query={query}
        blockName="Phạm vi triển khai"
        isEmpty={(d) => d.data.by_legacy_province.length === 0}
        empty={{ title: "Chưa có số liệu phạm vi triển khai", reason: "Hệ thống báo cáo chưa tổng hợp số liệu số hoá theo địa bàn." }}
      >
        {({ data }) => {
          const ratePending = data.by_legacy_province.some((p) => p.digitized_rate_pct === null);
          return (
            <>
              <ul className="h-cov h-cov--3">
                {data.by_legacy_province.map((p) => (
                  <li key={p.legacy_province_code} className="cd h-cov__item">
                    <div className="h-cov__head">
                      <span className="h-cov__name">{p.legacy_province_name}</span>
                      <Rate pct={p.digitized_rate_pct} label={`Tỷ lệ số hoá ${p.legacy_province_name}`} />
                    </div>
                    <span className="tn h-cov__sub">
                      {formatInt(p.ward_count)} phường, {formatInt(p.commune_count)} xã
                    </span>
                    <Bar pct={p.digitized_rate_pct} />
                    <span className="tn h-cov__count">{formatInt(p.digitized_parcel_count)} thửa đã số hoá</span>
                  </li>
                ))}
              </ul>
              <ul className="h-cov h-cov--4">
                {data.by_admin_unit.slice(0, TOP_UNITS).map((u) => (
                  <li key={u.admin_unit.code} className="cd h-cov__item">
                    <div className="h-cov__head">
                      <span className="h-cov__name">{unitName(u.admin_unit)}</span>
                      <Rate pct={u.digitized_rate_pct} label={`Tỷ lệ số hoá ${unitName(u.admin_unit)}`} />
                    </div>
                    {u.registry_branch?.name ? <span className="h-cov__sub">{u.registry_branch.name}</span> : null}
                    <Bar pct={u.digitized_rate_pct} />
                    <span className="tn h-cov__count">{formatInt(u.digitized_parcel_count)} thửa đã số hoá</span>
                  </li>
                ))}
              </ul>
              {ratePending ? <p className="h-stats__note">{RATE_PENDING_NOTE}</p> : null}
            </>
          );
        }}
      </QueryBlock>
    </section>
  );
}

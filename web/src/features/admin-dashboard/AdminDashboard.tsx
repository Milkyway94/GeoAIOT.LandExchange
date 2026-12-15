"use client";

import { useQuery } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { Tabs, WipBadge, WIP_SCOPE_TEXT } from "@/design";
import { changeRatio, formatDateTime, formatInt, formatPercent } from "@/lib/format";
import { PERIOD_LABELS, periodOf, type Period, type PeriodKind } from "@/lib/period";
import { LedgerHealthRows, NoSourceRow } from "@/features/admin/audit/LedgerStatus";
import { OverdueComplaintsEntry } from "@/features/complaints/ComplaintsEntry";
import { AreaBreakdown } from "./AreaBreakdown";
import { RecentActivity } from "./RecentActivity";
import { SystemHealthList } from "./SystemHealthList";

const BILLION = 1_000_000_000;
const tyFmt = new Intl.NumberFormat("vi-VN", { minimumFractionDigits: 1, maximumFractionDigits: 1 });
const oneDecFmt = new Intl.NumberFormat("vi-VN", { maximumFractionDigits: 1 });

function DashboardStats({ period }: { period: Period }) {
  const query = useQuery({
    queryKey: ["admin", "dashboard", period],
    queryFn: () =>
      unwrap(api.reporting.GET("/admin/dashboard", { params: { query: { period_from: period.from, period_to: period.to } } })),
  });
  return (
    <QueryBlock query={query} blockName="Số liệu tổng quan" forbiddenWhat="xem số liệu tổng quan">
      {({ data: d, meta }) => {
        // Giá trị null là chưa tính được hoặc chưa chốt định nghĩa: dấu gạch, không số 0 (hợp đồng AdminDashboard).
        const cards = [
          { label: "Giao dịch trong kỳ", value: formatInt(d.case_count), note: changeRatio(d.case_count, d.previous_case_count), suffix: "so với kỳ trước" },
          {
            label: "Chờ xác thực",
            value: formatInt(d.awaiting_verification_count),
            note: d.avg_processing_days === null ? null : `TB: ${oneDecFmt.format(d.avg_processing_days)} ngày`,
            suffix: "thời gian xử lý",
          },
          { label: "Người dùng", value: formatInt(d.user_count), note: d.new_user_count === null ? null : `+${formatInt(d.new_user_count)}`, suffix: "trong kỳ" },
          {
            label: "Tổng giá trị (tỷ đồng)",
            value: d.total_value_vnd === null ? "—" : tyFmt.format(d.total_value_vnd / BILLION),
            note: changeRatio(d.total_value_vnd, d.previous_total_value_vnd),
            suffix: "so với kỳ trước",
          },
        ];
        const dg = d.digitization;
        return (
          <>
            <div className="a-block__meta">
              <span className="tn">Cập nhật: {formatDateTime(meta.aggregated_at)}</span>
              <MockNote />
            </div>
            <dl className="a-stats">
              {cards.map((c) => (
                <div key={c.label} className="cd a-stat">
                  <dt className="a-stat__label">{c.label}</dt>
                  <dd className="tn a-stat__value">{c.value}</dd>
                  <dd className="a-stat__note">{c.note ? `${c.note} ${c.suffix}` : "Chưa có số liệu so sánh"}</dd>
                </div>
              ))}
            </dl>
            <p className="a-digitization tn">
              Số hoá đất đai: {formatInt(dg?.digitized_parcel_count)} / {formatInt(dg?.total_parcel_count)} thửa (
              {formatPercent(dg?.digitized_rate_pct)})
              {dg?.total_parcel_count === null ? (
                // CẦN CHỐT: D-07, CC-39 — mẫu số tỷ lệ số hoá chưa có nguồn.
                <span className="a-digitization__note"> · Tổng số thửa chưa chốt nguồn, tỷ lệ chưa tính.</span>
              ) : null}
            </p>
          </>
        );
      }}
    </QueryBlock>
  );
}

function SystemHealth() {
  const query = useQuery({
    queryKey: ["admin", "integrations"],
    queryFn: () => unwrap(api.integration.GET("/admin/integrations")),
  });
  return (
    <section className="cd a-block" aria-labelledby="a-health-title">
      <div className="a-block__head">
        <h2 id="a-health-title" className="sec">
          Trạng thái hệ thống
        </h2>
        <MockNote />
      </div>
      <QueryBlock
        query={query}
        blockName="Trạng thái hệ thống"
        forbiddenWhat="xem trạng thái đầu nối"
        isEmpty={(d) => (d.data ?? []).length === 0}
        empty={{
          title: "Chưa có đầu nối nào được khai báo",
          reason: "Danh sách đầu nối hệ thống ngoài do quản trị hệ thống cấu hình ở màn Tích hợp hệ thống.",
        }}
      >
        {(d) => (
          <div className="a-block__body a-health-wrap">
            {/* V1 G8: API Gateway và CSDL chưa có endpoint trạng thái trong hợp đồng; sổ cái từ GET /admin/ledger/status. */}
            <SystemHealthList
              items={d.data ?? []}
              before={
                <>
                  <NoSourceRow name="API Gateway" />
                  <LedgerHealthRows />
                </>
              }
              after={<NoSourceRow name="Cơ sở dữ liệu" />}
            />
            {/* Khối AI — đang phát triển (QĐ-2, 8.7a) */}
            <div className="wip a-wip-row" aria-disabled="true">
              <div>
                <div className="a-wip-row__title">Khối AI — định giá, xác thực hồ sơ, gợi ý tìm kiếm</div>
                <div className="wip-sc">{WIP_SCOPE_TEXT}</div>
              </div>
              <WipBadge />
            </div>
          </div>
        )}
      </QueryBlock>
    </section>
  );
}

const PERIOD_TABS = (Object.keys(PERIOD_LABELS) as PeriodKind[]).map((k) => ({ key: k, label: PERIOD_LABELS[k] }));

/** A-01 Tổng quan hệ thống — theo AdminDashboard.dc.html, nối trường AdminDashboard (T1.C2). */
export function AdminDashboard() {
  const [kind, setKind] = useState<PeriodKind>("this_month");
  const period = periodOf(kind, new Date());
  return (
    <>
      <DashboardStats period={period} />
      <div className="a-grid-2">
        <section className="cd a-block" aria-labelledby="a-area-title">
          <div className="a-block__head">
            <h2 id="a-area-title" className="sec">
              Giao dịch theo địa bàn
            </h2>
            <Tabs items={PERIOD_TABS} value={kind} onChange={setKind} label="Kỳ thống kê" idPrefix="a-area" />
          </div>
          <div id="a-area-panel" role="tabpanel" aria-labelledby={`a-area-tab-${kind}`}>
            <AreaBreakdown period={period} />
          </div>
        </section>
        <SystemHealth />
      </div>
      {/* Lối vào A-22 (docs/07, đề xuất T4.C3, CẦN CHỐT: CC-236): chỉ tài khoản có complaint.handle. */}
      <OverdueComplaintsEntry />
      <RecentActivity />
    </>
  );
}

"use client";

import { useQuery } from "@tanstack/react-query";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { EmptyState, WipBadge, WIP_SCOPE_TEXT } from "@/design";
import { SystemHealthList } from "./SystemHealthList";

// CẦN CHỐT: DASH-SCHEMA — GET /admin/dashboard trả `data: object` không có trường; khi hợp đồng định
// nghĩa trường thì nối vào. Chưa có số liệu thì hiển thị dấu gạch, không suy đoán (docs/07 A-01).
const STAT_LABELS: readonly string[] = ["Giao dịch trong kỳ", "Chờ xác thực", "Người dùng", "Tổng giá trị"];

function DashboardStats() {
  const query = useQuery({
    queryKey: ["admin", "dashboard"],
    queryFn: () => unwrap(api.reporting.GET("/admin/dashboard")),
  });
  return (
    <QueryBlock query={query} blockName="Số liệu tổng quan" forbiddenWhat="xem số liệu tổng quan">
      {() => (
        <dl className="a-stats">
          {STAT_LABELS.map((label) => (
            <div key={label} className="cd a-stat">
              <dt className="a-stat__label">{label}</dt>
              <dd className="tn a-stat__value">—</dd>
              <dd className="a-stat__note">Chưa có số liệu từ hệ thống báo cáo</dd>
            </div>
          ))}
        </dl>
      )}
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
            <SystemHealthList items={d.data ?? []} />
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

/** A-01 Tổng quan hệ thống — khung theo AdminDashboard.dc.html. */
export function AdminDashboard() {
  return (
    <>
      <DashboardStats />
      <div className="a-grid-2">
        <section className="cd a-block" aria-labelledby="a-area-title">
          <div className="a-block__head">
            <h2 id="a-area-title" className="sec">
              Giao dịch theo địa bàn
            </h2>
          </div>
          {/* CẦN CHỐT: DASH-SCHEMA — GET /admin/reports/by-admin-unit trả `data: object` chưa có trường. */}
          <EmptyState
            title="Chưa có số liệu theo địa bàn"
            reason="Số liệu theo 103 phường, xã và theo địa bàn trước sáp nhập sẽ hiển thị khi hệ thống báo cáo trả dữ liệu."
          />
        </section>
        <SystemHealth />
      </div>
      <section className="cd a-block" aria-labelledby="a-activity-title">
        <div className="a-block__head">
          <h2 id="a-activity-title" className="sec">
            Hoạt động gần đây
          </h2>
        </div>
        <EmptyState
          title="Chưa có hoạt động để hiển thị"
          reason="Hoạt động lấy từ nhật ký kiểm toán; khối này nối dữ liệu khi dựng màn Nhật ký kiểm toán."
        />
      </section>
    </>
  );
}

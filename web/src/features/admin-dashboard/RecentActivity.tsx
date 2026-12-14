"use client";

import { useQuery } from "@tanstack/react-query";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { formatDateTime } from "@/lib/format";
import { actorDisplay } from "@/features/admin/common/actor";

const LIMIT = 5;

/** Hoạt động gần đây (A-01) lấy từ GET /admin/audit-logs, không từ /admin/audit-logs/summary (hợp đồng T1.C2). */
export function RecentActivity() {
  const query = useQuery({
    queryKey: ["admin", "audit-logs", "recent"],
    queryFn: () => unwrap(api.blockchain.GET("/admin/audit-logs", { params: { query: { limit: LIMIT } } })),
  });
  return (
    <section className="cd a-block" aria-labelledby="a-activity-title">
      <div className="a-block__head">
        <h2 id="a-activity-title" className="sec">
          Hoạt động gần đây
        </h2>
        <MockNote />
      </div>
      <QueryBlock
        query={query}
        blockName="Hoạt động gần đây"
        forbiddenWhat="xem nhật ký kiểm toán"
        isEmpty={(d) => (d.data ?? []).length === 0}
        empty={{ title: "Chưa có hoạt động", reason: "Nhật ký kiểm toán chưa có bản ghi nào trong phạm vi dữ liệu của bạn." }}
      >
        {(d) => (
          <ul className="a-activity">
            {(d.data ?? []).map((e) => (
              <li key={e.id} className="a-activity__row">
                <span>
                  <strong className="a-activity__actor">{actorDisplay(e)}</strong> {e.action_label ?? e.action_code}
                  {e.target_label ? <span className="mono"> {e.target_label}</span> : null}
                  {e.result === "failure" ? <span className="a-activity__fail"> — không thành công</span> : null}
                </span>
                <time className="tn a-activity__time" dateTime={e.occurred_at}>
                  {formatDateTime(e.occurred_at)}
                </time>
              </li>
            ))}
          </ul>
        )}
      </QueryBlock>
    </section>
  );
}

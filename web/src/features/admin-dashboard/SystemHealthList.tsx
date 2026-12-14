import type { ReactNode } from "react";
import type { components } from "@/api/generated/integration-gateway";

type IntegrationEndpoint = components["schemas"]["IntegrationEndpoint"];
type IntegrationStatus = NonNullable<IntegrationEndpoint["status"]>;

// Nhãn chữ luôn đi kèm chấm màu (8.5, 8.8). Trạng thái không rõ hiển thị "Không xác định",
// không bao giờ hiển thị "hoạt động" khi nguồn lỗi (docs/07 A-01).
const STATUS_VIEW: Record<IntegrationStatus, { label: string; tone: "ok" | "w" | "e" | "none" }> = {
  healthy: { label: "Ổn định", tone: "ok" },
  degraded: { label: "Chậm", tone: "w" },
  down: { label: "Mất kết nối", tone: "e" },
  not_connected: { label: "Chưa kết nối", tone: "none" },
};

export function integrationStatusView(status: IntegrationStatus | undefined) {
  return status ? STATUS_VIEW[status] : { label: "Không xác định", tone: "none" as const };
}

export function SystemHealthList({ items, before, after }: { items: readonly IntegrationEndpoint[]; before?: ReactNode; after?: ReactNode }) {
  return (
    <ul className="a-health">
      {before}
      {items.map((it) => {
        const v = integrationStatusView(it.status);
        return (
          <li key={it.code ?? it.name} className="a-health__row">
            <span className="a-health__name">
              <span className={`a-dot a-dot--${v.tone}`} aria-hidden="true" />
              {it.name ?? it.code}
            </span>
            <span className={`a-health__status a-health__status--${v.tone}`}>{v.label}</span>
          </li>
        );
      })}
      {after}
    </ul>
  );
}

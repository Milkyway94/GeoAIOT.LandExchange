"use client";

import { useQuery } from "@tanstack/react-query";
import Link from "next/link";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, DataTable } from "@/design";
import { formatDate, formatDateTime, formatInt } from "@/lib/format";
import { useOfficerAdminUnits } from "../common/adminUnits";
import { DisabledAction, Panel } from "../common/ui";
import { useSettingHistory } from "./queries";
import { findSetting, formatSettingValue, type SettingHistoryItem, type SystemSetting } from "./settingsModel";

/** Kỳ bảng giá (GET /admin/land-prices/periods; hợp đồng để `items: object`, trường theo pricing-service PeriodDto). */
export interface PricePeriod {
  period_id: string;
  period_name: string;
  valid_from: string;
  valid_to?: string | null;
  legal_basis?: string | null;
  price_row_count?: number;
}

/** Hệ số K (GET /admin/k-coefficients; trường theo pricing-service KCoefficientDto). */
export interface KCoefficient {
  id: string;
  land_type_code: string;
  admin_unit_code?: string | null;
  coefficient: number;
  valid_from: string;
  valid_to?: string | null;
  legal_basis?: string | null;
}

export function usePricePeriods() {
  return useQuery({
    queryKey: ["admin", "land-prices", "periods"],
    queryFn: async () => {
      const b = await unwrap(api.pricing.GET("/admin/land-prices/periods", { params: { query: { page: 1, page_size: 20 } } }));
      return (b.data ?? []) as unknown as PricePeriod[];
    },
  });
}

export function useKCoefficients() {
  return useQuery({
    queryKey: ["admin", "k-coefficients"],
    queryFn: async () => {
      const b = await unwrap(api.pricing.GET("/admin/k-coefficients", { params: { query: { page: 1, page_size: 100 } } }));
      return (b.data ?? []) as unknown as KCoefficient[];
    },
  });
}

/** Khối "Danh mục hành chính": phiên bản đang áp dụng và số phường, xã đếm từ danh mục (không cấp huyện). */
export function AdminCatalogCard({ settings }: { settings: readonly SystemSetting[] }) {
  const units = useOfficerAdminUnits();
  const branches = useQuery({ queryKey: ["admin", "registry-branches"], queryFn: () => unwrap(api.identity.GET("/admin/registry-branches")) });
  const version = findSetting(settings, "admin_catalog_version");
  return (
    <Panel title="Danh mục hành chính" id="st-catalog">
      <div className="a-pad a-stack">
        <p className="lb">Phiên bản đang áp dụng</p>
        <p className="a-setting__name">{version ? formatSettingValue(version) : "—"}</p>
        {version?.description ? <p className="a-sub">{version.description}</p> : null}
        <QueryBlock query={units} blockName="Danh mục phường, xã">
          {(d) => (
            <dl className="a-kv a-kv--grid3">
              <div><dt>Phường</dt><dd className="tn a-kv__big">{formatInt(d.data.filter((u) => u.level === "ward").length)}</dd></div>
              <div><dt>Xã</dt><dd className="tn a-kv__big">{formatInt(d.data.filter((u) => u.level === "commune").length)}</dd></div>
              <div>
                <dt>Chi nhánh VPĐKĐĐ</dt>
                <dd className="tn a-kv__big">{branches.data?.data ? formatInt(branches.data.data.length) : "—"}</dd>
              </div>
            </dl>
          )}
        </QueryBlock>
        <p className="a-hint">Danh mục lưu theo phiên bản để tra cứu được địa chỉ cũ trên Giấy chứng nhận cấp trước sáp nhập.</p>
        <Link className="a-link" href="/admin/ban-do-dia-chi">
          Quản lý bản đồ chuyển đổi địa chỉ →
        </Link>
      </div>
    </Panel>
  );
}

/** Khối "Bảng giá đất": kỳ đang áp dụng và hệ số K đọc từ pricing-service. */
export function LandPriceCard({ canImport }: { canImport: boolean }) {
  const periods = usePricePeriods();
  const ks = useKCoefficients();
  return (
    <Panel title="Bảng giá đất" id="st-price">
      <div className="a-pad a-stack">
        <QueryBlock
          query={periods}
          blockName="Kỳ bảng giá"
          isEmpty={(d) => d.length === 0}
          empty={{ title: "Chưa có kỳ bảng giá nào", reason: "Cần nhập bảng giá kỳ đầu tiên để tra cứu giá tham chiếu." }}
        >
          {(d) => {
            const current = d.find((p) => !p.valid_to) ?? d[0];
            const next = d.find((p) => p.valid_from > (current?.valid_from ?? "") && p !== current);
            return (
              <>
                <p className="lb">Bảng giá hiện hành</p>
                <p className="a-setting__name">{current?.period_name ?? "—"}</p>
                <p className="a-sub">Áp dụng từ {formatDate(current?.valid_from)}</p>
                <p className="a-sub tn">Số dòng giá: {formatInt(current?.price_row_count ?? null)}</p>
                {next ? null : <p className="a-hint">Chưa có kỳ bảng giá kế tiếp.</p>}
              </>
            );
          }}
        </QueryBlock>
        <QueryBlock query={ks} blockName="Hệ số K" isEmpty={(d) => d.length === 0} empty={{ title: "Chưa có hệ số K", reason: "Hệ số K ban hành cùng kỳ bảng giá." }}>
          {(d) => (
            <ul className="a-list">
              {d.filter((k) => !k.valid_to).slice(0, 6).map((k) => (
                <li key={k.id} className="a-row-between">
                  <span>Hệ số K — {k.land_type_code}{k.admin_unit_code ? ` · ${k.admin_unit_code}` : " · toàn thành phố"}</span>
                  <strong className="tn">{new Intl.NumberFormat("vi-VN", { maximumFractionDigits: 4 }).format(k.coefficient)}</strong>
                </li>
              ))}
            </ul>
          )}
        </QueryBlock>
        {canImport ? (
          <DisabledAction
            label="Nhập bảng giá kỳ mới"
            reason="Định dạng tệp bảng giá và quy trình nhập chưa chốt; hợp đồng chỉ nhận toàn bộ vùng giá dạng JSON."
          />
        ) : null}
      </div>
    </Panel>
  );
}

function historyLine(h: SettingHistoryItem, settings: readonly SystemSetting[]): string {
  const s = findSetting(settings, h.setting_key ?? "");
  const name = s?.name ?? h.setting_key ?? "—";
  const after = s ? formatSettingValue({ ...s, value: h.new_value }) : String(h.new_value ?? "—");
  const before = s && h.old_value !== undefined && h.old_value !== null ? formatSettingValue({ ...s, value: h.old_value }) : null;
  return `${name}: ${before ? `${before} → ` : ""}${after}`;
}

const KIND_VIEW = {
  applied: { label: "Đã áp dụng", tone: "ok" },
  proposed: { label: "Đề nghị", tone: "m" },
  approved: { label: "Lãnh đạo đã duyệt", tone: "ok" },
  rejected: { label: "Lãnh đạo không duyệt", tone: "e" },
} as const;

function HistoryBadge({ h }: { h: SettingHistoryItem }) {
  if (h.pending) return <Badge tone="w">Chờ lãnh đạo duyệt</Badge>;
  const v = KIND_VIEW[h.change_kind ?? "applied"];
  return (
    <Badge tone={v.tone}>
      {v.label}
      {h.effective_from ? ` · hiệu lực ${formatDate(h.effective_from)}` : ""}
    </Badge>
  );
}

/** "Thay đổi gần đây" (GET /admin/settings/history). */
export function RecentChanges({ settings, pageSize = 3, full = false }: { settings: readonly SystemSetting[]; pageSize?: number; full?: boolean }) {
  const q = useSettingHistory(pageSize);
  return (
    <Panel title={full ? "Lịch sử thay đổi cấu hình" : "Thay đổi gần đây"} id={full ? "lich-su" : "st-recent"}>
      <div className="a-pad">
        <QueryBlock
          query={q}
          blockName="Lịch sử thay đổi cấu hình"
          isEmpty={(d) => d.items.length === 0}
          empty={{ title: "Chưa có thay đổi cấu hình nào", reason: "Mỗi lần sửa cấu hình sẽ hiện ở đây kèm người thực hiện." }}
        >
          {(d) =>
            full ? (
              <DataTable
                caption="Lịch sử thay đổi cấu hình"
                rows={d.items}
                rowKey={(h) => h.id ?? `${h.setting_key}-${h.created_at}`}
                totalItems={d.total ?? undefined}
                unitLabel="lần thay đổi"
                empty={{ title: "Chưa có thay đổi", reason: "" }}
                columns={[
                  { key: "at", header: "Thời điểm", render: (h) => <span className="tn">{formatDateTime(h.created_at)}</span> },
                  { key: "by", header: "Người thực hiện", render: (h) => h.changed_by_label ?? "—" },
                  { key: "what", header: "Thay đổi", render: (h) => historyLine(h, settings) },
                  { key: "note", header: "Lý do", render: (h) => h.change_note ?? "—" },
                  {
                    key: "st",
                    header: "Trạng thái",
                    render: (h) => <HistoryBadge h={h} />,
                  },
                ]}
              />
            ) : (
              <ul className="a-list">
                {d.items.map((h) => (
                  <li key={h.id ?? h.created_at}>
                    <p className="a-sub tn">
                      {h.changed_by_label ?? "—"} · {formatDateTime(h.created_at)}
                      {h.pending ? " · chờ lãnh đạo duyệt" : ""}
                    </p>
                    <p>{historyLine(h, settings)}</p>
                  </li>
                ))}
              </ul>
            )
          }
        </QueryBlock>
      </div>
    </Panel>
  );
}

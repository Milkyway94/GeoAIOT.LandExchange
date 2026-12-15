"use client";

import { useQuery } from "@tanstack/react-query";
import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useState, type FormEvent } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { QueryBlock } from "@/components/QueryBlock";
import { Button, DataTable, type CaseType } from "@/design";
import { ARTICLE55_LABELS } from "@/design/status/article55";
import { formatDate, formatDateTime, formatInt, formatPercent } from "@/lib/format";
import { lastMonths, periodOf } from "@/lib/period";
import { UnitName } from "../common/UnitName";
import { Flash } from "../common/FormDialog";
import { CASE_TYPE_LABEL, CASE_TYPES } from "../common/labels";
import { useCan } from "../common/useCan";
import { PageBar, Panel, StatRow } from "../common/ui";
import { ExportDialog } from "../exports/ExportDialog";
import type { ExportFormat } from "../exports/exportRequest";
import { useArticle55, useByArea, useByCaseType, useCaseVolume, useProcessingTime } from "./queries";
import { growth, monthLabel, previousPeriod, toBillion, type ReportFilters } from "./reportModel";

const LEGACY: readonly { code: string; name: string }[] = [
  // CẦN CHỐT: T4.7-LEGACY-PROVINCE-CODE — mã ba địa bàn trước sắp xếp lấy theo mã tỉnh cũ (92, 93, 94); danh mục chưa có endpoint liệt kê.
  { code: "92", name: "Cần Thơ (cũ)" },
  { code: "93", name: "Hậu Giang (cũ)" },
  { code: "94", name: "Sóc Trăng (cũ)" },
];

function useReportFilters(): { f: ReportFilters; apply: (n: ReportFilters) => void } {
  const p = useSearchParams();
  const router = useRouter();
  const pathname = usePathname();
  const def = periodOf("this_month", new Date());
  const ct = p?.get("loai") ?? "";
  const f: ReportFilters = {
    from: p?.get("tu") || def.from,
    to: p?.get("den") || def.to,
    area: p?.get("dia_ban") ?? "",
    caseType: (CASE_TYPES as readonly string[]).includes(ct) ? (ct as CaseType) : "",
  };
  const apply = (n: ReportFilters) => {
    const q = new URLSearchParams();
    if (n.from) q.set("tu", n.from);
    if (n.to) q.set("den", n.to);
    if (n.area) q.set("dia_ban", n.area);
    if (n.caseType) q.set("loai", n.caseType);
    const s = q.toString();
    router.replace(`${pathname}${s ? `?${s}` : ""}`, { scroll: false });
  };
  return { f, apply };
}

function Filters({ f, apply }: { f: ReportFilters; apply: (n: ReportFilters) => void }) {
  const [draft, setDraft] = useState(f);
  const branches = useQuery({ queryKey: ["admin", "registry-branches"], queryFn: () => unwrap(api.identity.GET("/admin/registry-branches")) });
  function submit(e: FormEvent) {
    e.preventDefault();
    apply(draft);
  }
  return (
    <form className="cd a-filters a-block" onSubmit={submit} aria-label="Bộ lọc báo cáo">
      <label className="a-filters__field">
        <span className="field__label">Từ ngày</span>
        <input type="date" className="field__control" value={draft.from} onChange={(e) => setDraft({ ...draft, from: e.target.value })} />
      </label>
      <label className="a-filters__field">
        <span className="field__label">Đến ngày</span>
        <input type="date" className="field__control" value={draft.to} onChange={(e) => setDraft({ ...draft, to: e.target.value })} />
      </label>
      <label className="a-filters__field">
        <span className="field__label">Địa bàn</span>
        <select className="field__control" value={draft.area} onChange={(e) => setDraft({ ...draft, area: e.target.value })}>
          <option value="">Tất cả địa bàn</option>
          <optgroup label="Khu vực đăng ký">
            {(branches.data?.data ?? []).map((b) => (
              <option key={b.id} value={`b:${b.id}`}>
                {b.name}
              </option>
            ))}
          </optgroup>
          <optgroup label="Địa bàn trước sáp nhập">
            {LEGACY.map((l) => (
              <option key={l.code} value={`l:${l.code}`}>
                {l.name}
              </option>
            ))}
          </optgroup>
        </select>
      </label>
      <label className="a-filters__field">
        <span className="field__label">Loại giao dịch</span>
        <select className="field__control" value={draft.caseType} onChange={(e) => setDraft({ ...draft, caseType: e.target.value as CaseType | "" })}>
          <option value="">Tất cả loại giao dịch</option>
          {CASE_TYPES.map((t) => (
            <option key={t} value={t}>
              {CASE_TYPE_LABEL[t]}
            </option>
          ))}
        </select>
      </label>
      <div className="a-filters__actions">
        <Button type="submit" size="sm">
          Áp dụng
        </Button>
        <Button
          variant="secondary"
          size="sm"
          onClick={() => {
            const d = periodOf("this_month", new Date());
            const reset = { from: d.from, to: d.to, area: "", caseType: "" as const };
            setDraft(reset);
            apply(reset);
          }}
        >
          Đặt lại bộ lọc
        </Button>
      </div>
    </form>
  );
}

function Summary({ f }: { f: ReportFilters }) {
  const vol = useCaseVolume(f);
  const prev = previousPeriod(f.from, f.to);
  const prevVol = useCaseVolume({ from: prev?.from ?? f.from, to: prev?.to ?? f.to, caseType: f.caseType }, "previous");
  const pt = useProcessingTime(f);
  const dash = useQuery({ queryKey: ["admin", "dashboard"], queryFn: () => unwrap(api.reporting.GET("/admin/dashboard")) });
  return (
    <QueryBlock query={vol} blockName="Chỉ số tổng hợp">
      {(d) => {
        const cur = d.data;
        const pv = prev ? prevVol.data?.data : undefined;
        const steps = pt.data?.data?.steps ?? [];
        const timed = steps.filter((s) => s.avg_days !== null && s.avg_days !== undefined && s.case_count > 0);
        const avg = timed.length
          ? timed.reduce((a, s) => a + (s.avg_days ?? 0) * s.case_count, 0) / timed.reduce((a, s) => a + s.case_count, 0)
          : null;
        const rate = dash.data?.data?.digitization?.digitized_rate_pct ?? null;
        const cg = growth(cur?.case_count, pv?.case_count);
        const vg = growth(cur?.total_value_vnd, pv?.total_value_vnd);
        return (
          <StatRow
            label="Chỉ số tổng hợp của kỳ"
            items={[
              { label: "Tổng giao dịch (kỳ)", value: formatInt(cur?.case_count ?? 0), note: cg ? `${cg} so với kỳ trước` : `Kỳ ${formatDate(f.from)} – ${formatDate(f.to)}` },
              { label: "Tổng giá trị (tỷ đồng)", value: toBillion(cur?.total_value_vnd ?? 0), note: vg ? `${vg} so với kỳ trước` : undefined },
              {
                label: "Thời gian xử lý trung bình",
                value: avg === null ? "—" : `${new Intl.NumberFormat("vi-VN", { maximumFractionDigits: 1 }).format(avg)} ngày`,
                note: avg === null ? "Chưa có nguồn số liệu" : undefined,
              },
              { label: "Tỷ lệ số hoá thửa đất", value: rate === null ? "—" : formatPercent(rate), note: rate === null ? "Mẫu số chưa chốt" : undefined },
            ]}
          />
        );
      }}
    </QueryBlock>
  );
}

function Trend({ caseType }: { caseType: CaseType | "" }) {
  const p = lastMonths(12, new Date());
  const q = useCaseVolume({ from: p.from, to: p.to, caseType }, "trend");
  return (
    <Panel title="Xu hướng giao dịch 12 tháng gần nhất" id="rp-trend">
      <div className="a-pad">
        <QueryBlock query={q} blockName="Xu hướng 12 tháng">
          {(d) => {
            const months = d.data?.monthly ?? [];
            const max = Math.max(1, ...months.map((m) => m.case_count));
            if (months.length === 0) return <p className="a-hint">Chưa có giao dịch nào trong 12 tháng gần nhất.</p>;
            return (
              <ol className="a-trend" aria-label="Số lượng giao dịch theo tháng">
                {months.map((m) => (
                  <li key={m.month} className="a-trend__col">
                    <span className="a-trend__bar" style={{ blockSize: `${Math.round((m.case_count / max) * 100)}%` }} aria-hidden="true" />
                    <span className="tn a-trend__n">{formatInt(m.case_count)}</span>
                    <span className="a-trend__m">{monthLabel(m.month)}</span>
                  </li>
                ))}
              </ol>
            );
          }}
        </QueryBlock>
      </div>
    </Panel>
  );
}

function LegacyCards({ f }: { f: ReportFilters }) {
  const q = useByArea(f, "legacy_province", 10);
  return (
    <QueryBlock query={q} blockName="Theo địa bàn trước sáp nhập">
      {(d) => (
        <ul className="a-legacy" aria-label="Theo địa bàn trước sáp nhập">
          {(d.data ?? []).map((r) => (
            <li key={r.legacy_province_code ?? "x"} className="cd a-legacy__card">
              <p className="a-setting__name">{r.legacy_province_name ?? r.legacy_province_code ?? "—"}</p>
              <p className="tn a-kv__big">{formatInt(r.case_count)} giao dịch</p>
              <p className="a-sub tn">
                {toBillion(r.total_value_vnd)} tỷ · {formatInt(r.ward_count ?? null)} phường, {formatInt(r.commune_count ?? null)} xã
              </p>
            </li>
          ))}
        </ul>
      )}
    </QueryBlock>
  );
}

function TopUnits({ f }: { f: ReportFilters }) {
  const q = useByArea(f, "admin_unit", 8);
  return (
    <Panel title="Top phường, xã theo số giao dịch" id="rp-top">
      <QueryBlock query={q} blockName="Top phường, xã">
        {(d) => (
          <DataTable
            caption="Top phường, xã theo số giao dịch"
            rows={d.data}
            rowKey={(r) => r.admin_unit?.code ?? String(r.case_count)}
            totalItems={d.meta.total_items}
            unitLabel="phường, xã"
            empty={{ title: "Kỳ này chưa có giao dịch", reason: `Kỳ ${formatDate(f.from)} – ${formatDate(f.to)}: 0 giao dịch.` }}
            columns={[
              { key: "u", header: "Phường, xã", render: (r) => <UnitName unit={r.admin_unit} /> },
              { key: "n", header: "Số giao dịch", numeric: true, render: (r) => formatInt(r.case_count) },
              { key: "v", header: "Giá trị (tỷ)", numeric: true, render: (r) => toBillion(r.total_value_vnd) },
              { key: "g", header: "Tăng trưởng", numeric: true, render: (r) => growth(r.case_count, r.previous_case_count) ?? "—" },
            ]}
          />
        )}
      </QueryBlock>
    </Panel>
  );
}

function ByType({ f }: { f: ReportFilters }) {
  const q = useByCaseType(f);
  return (
    <Panel title="Thống kê theo loại giao dịch" id="rp-type">
      <div className="a-pad">
        <QueryBlock query={q} blockName="Theo loại giao dịch">
          {(rows) => (
            <ul className="a-list">
              {CASE_TYPES.map((t) => {
                const r = rows.find((x) => x.case_type === t);
                return (
                  <li key={t} className="a-row-between">
                    <span>{CASE_TYPE_LABEL[t]}</span>
                    <span className="tn">
                      {formatInt(r?.case_count ?? 0)} giao dịch · {toBillion(r?.total_value_vnd ?? 0)} tỷ
                    </span>
                  </li>
                );
              })}
            </ul>
          )}
        </QueryBlock>
      </div>
    </Panel>
  );
}

function Article55({ f }: { f: ReportFilters }) {
  const q = useArticle55(f);
  return (
    <Panel title="Tỷ lệ đạt từng khoản Điều 55" id="rp-a55">
      <div className="a-pad">
        <QueryBlock query={q} blockName="Tỷ lệ đạt Điều 55">
          {(rows) => (
            <>
              <ul className="a-list">
                {rows.map((r) => (
                  <li key={r.condition_code} className="a-row-between">
                    <span>{ARTICLE55_LABELS[r.condition_code as keyof typeof ARTICLE55_LABELS] ?? r.condition_code}</span>
                    <strong className="tn">{r.pass_rate_pct === null ? "—" : formatPercent(r.pass_rate_pct)}</strong>
                  </li>
                ))}
              </ul>
              <p className="a-hint">Không tính hồ sơ dừng vì kiểm bổ sung về hạn chế quyền; kiểm bổ sung không phải khoản của Điều 55.</p>
            </>
          )}
        </QueryBlock>
      </div>
    </Panel>
  );
}

/** A-09 Báo cáo và thống kê — theo Reports.dc.html. Báo cáo quản trị, không có kỳ nộp (khác A-20). */
export function ReportsPage() {
  const { f, apply } = useReportFilters();
  const can = useCan();
  const [exporting, setExporting] = useState<ExportFormat | null>(null);
  const [flash, setFlash] = useState<string | null>(null);
  const vol = useCaseVolume(f);
  const canExport = can("export.small") || can("export.large");
  return (
    <>
      <PageBar
        lead={<Link className="a-link" href="/admin/bao-cao-dinh-ky">Báo cáo định kỳ theo biểu mẫu →</Link>}
        actions={
          canExport ? (
            <>
              <Button variant="secondary" size="sm" onClick={() => setExporting("xlsx")}>
                Xuất Excel
              </Button>
              <Button variant="secondary" size="sm" onClick={() => setExporting("pdf")}>
                Xuất PDF
              </Button>
            </>
          ) : null
        }
      />
      <Flash text={flash} onClose={() => setFlash(null)} />
      <Filters key={`${f.from}|${f.to}|${f.area}|${f.caseType}`} f={f} apply={apply} />
      <Summary f={f} />
      <div className="a-cases">
        <div className="a-stack">
          <Trend caseType={f.caseType} />
          <LegacyCards f={f} />
          <TopUnits f={f} />
        </div>
        <aside className="a-cases__side">
          <ByType f={f} />
          <Article55 f={f} />
        </aside>
      </div>
      <p className="a-sub tn">
        Báo cáo tổng hợp tự động từ hệ thống lúc {formatDateTime(vol.data?.meta?.aggregated_at)} · Căn cứ Điều 55 Luật Kinh doanh bất động sản 2023 ·
        Dữ liệu đồng bộ VNPT iLIS
      </p>
      {exporting ? (
        <ExportDialog
          title={exporting === "xlsx" ? "Xuất báo cáo ra Excel" : "Xuất báo cáo ra PDF"}
          reportCode="case_volume"
          format={exporting}
          filters={{ period_from: f.from, period_to: f.to, ...(f.caseType ? { case_type: [f.caseType] } : {}) }}
          scopeText={`Kỳ ${formatDate(f.from)} – ${formatDate(f.to)}. Vượt 500 bản ghi thì yêu cầu chờ lãnh đạo phê duyệt.`}
          onClose={() => setExporting(null)}
          onDone={(m) => {
            setExporting(null);
            setFlash(m);
          }}
        />
      ) : null}
    </>
  );
}

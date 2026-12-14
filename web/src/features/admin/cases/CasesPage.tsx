"use client";

import { keepPreviousData, useQuery } from "@tanstack/react-query";
import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useState, type FormEvent } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button, CaseStateBadge, DataTable, Pagination, Tabs, type Column } from "@/design";
import { STEP_LABELS } from "@/design/status/caseStep";
import { useOfficerAdminUnits } from "../common/adminUnits";
import { formatArea, formatDate, formatInt, formatPriceShort } from "@/lib/format";
import { UnitName } from "../common/UnitName";
import { CASE_TYPE_LABEL, CASE_TYPES } from "../common/labels";
import { useCan } from "../common/useCan";
import { DisabledAction, PageBar, Panel } from "../common/ui";
import {
  CASE_TABS,
  activeFilterText,
  readFilters,
  stepCounts,
  toApiQuery,
  writeFilters,
  type CaseFilters,
  type CaseTab,
  type Facets,
} from "./casesFilters";
import { BulkAssignDialog, RebalanceDialog } from "./AssignDialogs";
import { slaLabel, type OfficerCaseSummary } from "./queries";
import { OutcomeNote, type DecisionOutcome } from "../verify/DecisionDialogs";

const dayFmt = new Intl.NumberFormat("vi-VN", { maximumFractionDigits: 1 });

function useCaseFilters() {
  const params = useSearchParams();
  const router = useRouter();
  const pathname = usePathname();
  const filters = readFilters(new URLSearchParams(params?.toString() ?? ""));
  const update = (patch: Partial<CaseFilters>) => {
    router.replace(`${pathname}${writeFilters({ ...filters, page: 1, ...patch })}`, { scroll: false });
  };
  return { filters, update };
}

interface Selection {
  ids: readonly string[];
  toggle: (id: string) => void;
}

function selectColumn(sel: Selection): Column<OfficerCaseSummary> {
  return {
    key: "pick",
    header: "Chọn",
    render: (c) =>
      c.id ? (
        <input
          type="checkbox"
          className="a-pick"
          aria-label={`Chọn hồ sơ ${c.case_code ?? ""}`}
          checked={sel.ids.includes(c.id)}
          onChange={() => sel.toggle(c.id as string)}
        />
      ) : null,
  };
}

function columns(now: Date, sel: Selection | null): Column<OfficerCaseSummary>[] {
  return [
    ...(sel ? [selectColumn(sel)] : []),
    {
      key: "code",
      header: "Mã hồ sơ",
      render: (c) => (
        <span className="a-cell2">
          <Link className="mono a-link" href={`/admin/ho-so/${encodeURIComponent(c.case_code ?? "")}`}>
            {c.case_code}
          </Link>
          <span className="a-cell2__sub tn">Nộp {formatDate(c.submitted_at)}</span>
        </span>
      ),
    },
    {
      key: "parcel",
      header: "Thửa đất / địa bàn",
      render: (c) => (
        <span className="a-cell2">
          <span className="tn">
            {c.parcel?.parcel_code ?? "—"} · {formatArea(c.parcel?.area_m2)}
          </span>
          <span className="a-cell2__sub"><UnitName unit={c.parcel?.admin_unit} /></span>
        </span>
      ),
    },
    { key: "type", header: "Loại GD", render: (c) => (c.case_type ? CASE_TYPE_LABEL[c.case_type] : "—") },
    {
      key: "value",
      header: "Giá trị",
      numeric: true,
      render: (c) => (
        <span className="a-cell2">
          <span>{formatPriceShort(c.declared_price_vnd)}</span>
          {(c.risk_flags ?? []).some((f) => f.flag_code === "low_price") && c.price_deviation_pct !== null && c.price_deviation_pct !== undefined ? (
            <span className="a-cell2__sub a-text-e">thấp hơn bảng giá {dayFmt.format(Math.abs(c.price_deviation_pct))}%</span>
          ) : null}
        </span>
      ),
    },
    {
      key: "step",
      header: "Bước hiện tại",
      render: (c) =>
        c.state && c.case_type ? (
          <span className="a-cell2">
            {c.step_no ? <span className="tn">{`${c.step_no}. ${STEP_LABELS.main[c.step_no - 1] ?? ""}`}</span> : null}
            <CaseStateBadge state={c.state} caseType={c.case_type} />
          </span>
        ) : (
          "—"
        ),
    },
    { key: "officer", header: "Cán bộ", render: (c) => c.assigned_officer?.full_name ?? <span className="a-text-w">Chưa phân công</span> },
    {
      key: "sla",
      header: "SLA",
      render: (c) => {
        const s = slaLabel(c, now);
        return <Badge tone={s.tone}>{s.text}</Badge>;
      },
    },
    {
      key: "act",
      header: "Hành động",
      render: (c) =>
        c.state === "verifying" ? (
          <Link className="a-link" href={`/admin/xac-thuc/${encodeURIComponent(c.case_code ?? "")}`}>
            Xác thực
          </Link>
        ) : (
          <Link className="a-link" href={`/admin/ho-so/${encodeURIComponent(c.case_code ?? "")}`}>
            Xem
          </Link>
        ),
    },
  ];
}

function Pipeline({ facets, total, current, onPick }: { facets: Facets | undefined; total: number | undefined; current: number | null; onPick: (s: number | null) => void }) {
  const counts = stepCounts(facets?.by_state);
  return (
    <section className="cd a-block a-pipeline" aria-labelledby="a-pipe-title">
      <div className="a-block__head">
        <h2 id="a-pipe-title" className="sec">
          Phân bố hồ sơ theo bước quy trình
        </h2>
        <span className="a-sub tn">Tổng {formatInt(total)} hồ sơ · chọn một bước để lọc</span>
      </div>
      <ol className="a-pipeline__steps">
        {STEP_LABELS.main.map((label, i) => {
          const step = i + 1;
          const on = current === step;
          return (
            <li key={label}>
              <button type="button" className={on ? "a-pipeline__step on" : "a-pipeline__step"} aria-pressed={on} onClick={() => onPick(on ? null : step)}>
                <span className="tn a-pipeline__n">{formatInt(counts[i])}</span>
                <span className="a-pipeline__label">
                  {step}. {label}
                </span>
              </button>
            </li>
          );
        })}
      </ol>
    </section>
  );
}

function Workload({ onDone }: { onDone: (o: DecisionOutcome) => void }) {
  const [rebalancing, setRebalancing] = useState(false);
  const query = useQuery({ queryKey: ["admin", "workload"], queryFn: () => unwrap(api.transaction.GET("/admin/workload")) });
  return (
    <Panel
      title="Khối lượng công việc theo cán bộ"
      id="a-workload-title"
      aside={
        <Button variant="secondary" size="sm" onClick={() => setRebalancing(true)}>
          Cân đối lại
        </Button>
      }
    >
      <QueryBlock
        query={query}
        blockName="Khối lượng công việc"
        forbiddenWhat="xem khối lượng công việc theo cán bộ"
        isEmpty={(d) => (d.data?.officers ?? []).length === 0}
        empty={{ title: "Đơn vị chưa có cán bộ nào đang giữ hồ sơ", reason: "Nếu đơn vị có hồ sơ mở mà không có cán bộ, đây là thiếu sót cần phân công." }}
      >
        {(d) => (
          <table className="table table--dense">
            <caption className="sr-only">Khối lượng công việc theo cán bộ</caption>
            <thead>
              <tr>
                <th scope="col">Cán bộ</th>
                <th scope="col" className="num">Đang xử lý</th>
                <th scope="col" className="num">Quá hạn</th>
                <th scope="col" className="num">TG TB</th>
              </tr>
            </thead>
            <tbody>
              {(d.data?.officers ?? []).map((r) => (
                <tr key={`${r.officer.id ?? r.officer.full_name}-${r.role_code ?? ""}`}>
                  <td>{r.officer.full_name ?? "—"}</td>
                  <td className="num">
                    {formatInt(r.open_case_count)}
                    {r.case_load_limit ? <span className="a-sub">/{formatInt(r.case_load_limit)}</span> : null}
                  </td>
                  <td className={r.breached_case_count ? "num a-text-e" : "num"}>{formatInt(r.breached_case_count)}</td>
                  <td className="num">{r.avg_processing_days === null || r.avg_processing_days === undefined ? "—" : `${dayFmt.format(r.avg_processing_days)} ng`}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </QueryBlock>
      {rebalancing ? (
        <RebalanceDialog
          onClose={() => setRebalancing(false)}
          onDone={(o) => {
            setRebalancing(false);
            onDone(o);
          }}
        />
      ) : null}
    </Panel>
  );
}

function StepTimes() {
  const query = useQuery({ queryKey: ["admin", "processing-time"], queryFn: () => unwrap(api.reporting.GET("/admin/reports/processing-time")) });
  return (
    <Panel title="Thời gian xử lý trung bình theo bước" id="a-steptime-title">
      <QueryBlock
        query={query}
        blockName="Thời gian xử lý theo bước"
        forbiddenWhat="xem thời gian xử lý theo bước"
        isEmpty={(d) => d.data.steps.length === 0}
        empty={{ title: "Chưa có số liệu thời gian xử lý", reason: "Chưa có hồ sơ nào hoàn tất một bước trong phạm vi dữ liệu của bạn." }}
      >
        {(d) => (
          <ul className="a-steptime">
            {d.data.steps
              .filter((r) => r.step_no >= 1 && r.step_no <= 8)
              .map((r) => {
                const avg = r.avg_days ?? null;
                const limit = r.limit_days ?? null;
                const over = avg !== null && limit !== null && avg > limit;
                const pct = avg !== null && limit ? Math.min(100, (avg / limit) * 100) : 0;
                return (
                  <li key={r.step_no} className="a-steptime__row">
                    <span className="a-steptime__label">
                      {r.step_no}. {STEP_LABELS.main[r.step_no - 1]}
                    </span>
                    <span className={over ? "tn a-text-e" : "tn"}>
                      {avg === null ? "—" : dayFmt.format(avg)} / {limit === null ? "—" : dayFmt.format(limit)} ngày
                    </span>
                    <span className="a-bar" aria-hidden="true">
                      <span className={over ? "a-bar__fill a-bar__fill--e" : "a-bar__fill"} style={{ width: `${pct}%` }} />
                    </span>
                  </li>
                );
              })}
          </ul>
        )}
      </QueryBlock>
    </Panel>
  );
}

/** A-02 Danh sách hồ sơ giao dịch — theo TransactionCases.dc.html. */
export function CasesPage() {
  const { filters, update } = useCaseFilters();
  const can = useCan();
  const units = useOfficerAdminUnits();
  const [draftQ, setDraftQ] = useState(filters.q);
  const [picked, setPicked] = useState<string[]>([]);
  const [bulkOpen, setBulkOpen] = useState(false);
  const [outcome, setOutcome] = useState<DecisionOutcome | null>(null);
  const canBulk = can("case.bulk_assign");
  const selection: Selection | null = canBulk
    ? { ids: picked, toggle: (id) => setPicked((cur) => (cur.includes(id) ? cur.filter((x) => x !== id) : [...cur, id])) }
    : null;
  const done = (o: DecisionOutcome) => {
    setBulkOpen(false);
    setPicked([]);
    setOutcome(o);
  };
  const query = useQuery({
    queryKey: ["admin", "cases", filters],
    queryFn: () => unwrap(api.transaction.GET("/admin/cases", { params: { query: toApiQuery(filters) } })),
    placeholderData: keepPreviousData,
  });
  const meta = query.data?.meta;
  const facets = meta?.facets as Facets | undefined;
  const breached = facets?.sla_breached ?? 0;
  const tabs = CASE_TABS.filter((t) => t.key !== "unassigned" || (facets?.unassigned ?? 0) > 0 || filters.tab === "unassigned").map((t) => ({
    key: t.key,
    label: t.label,
    count: t.facet === "total" ? undefined : (facets?.[t.facet] as number | undefined),
  }));
  const unitName = (code: string) => units.data?.data?.find((u) => u.code === code)?.name ?? undefined;
  const applied = activeFilterText(filters, unitName, (t) => CASE_TYPE_LABEL[t]);

  function submitSearch(e: FormEvent): void {
    e.preventDefault();
    update({ q: draftQ });
  }

  const now = new Date();
  return (
    <>
      <PageBar
        lead={breached > 0 ? <Badge tone="e">{`${formatInt(breached)} quá hạn SLA`}</Badge> : null}
        actions={
          <>
            {/* CẦN CHỐT: T2.13-CASE-LIST-EXPORT — POST /admin/exports chỉ nhận report_code của báo cáo /admin/reports/*; chưa có mã báo cáo cho danh sách hồ sơ. */}
            <DisabledAction label="Xuất danh sách" reason="Đặc tả kết xuất chưa có mã báo cáo cho danh sách hồ sơ." />
            {canBulk ? (
              <span className="a-disabled">
                <Button size="sm" disabled={picked.length === 0} onClick={() => setBulkOpen(true)} aria-describedby={picked.length === 0 ? "bulk-why" : undefined}>
                  {picked.length > 0 ? `Phân công hàng loạt (${formatInt(picked.length)})` : "Phân công hàng loạt"}
                </Button>
                {picked.length === 0 ? (
                  <span id="bulk-why" className="a-disabled__why">
                    Chọn hồ sơ ở cột Chọn trước.
                  </span>
                ) : null}
              </span>
            ) : null}
          </>
        }
      />
      {outcome ? <OutcomeNote outcome={outcome} onDismiss={() => setOutcome(null)} /> : null}
      <Pipeline facets={facets} total={meta?.total_items} current={filters.step} onPick={(step) => update({ step })} />
      {breached > 0 && filters.tab !== "sla" ? (
        <div className="cd cd--alert-err a-alert" role="alert">
          <div>
            <p className="a-alert__title">{formatInt(breached)} hồ sơ vượt thời hạn xử lý theo quy định</p>
          </div>
          <Button variant="secondary" size="sm" onClick={() => update({ tab: "sla" })}>
            Xem danh sách
          </Button>
        </div>
      ) : null}
      <div className="a-cases">
        <section className="cd a-block" aria-label="Danh sách hồ sơ">
          <div className="a-block__head a-block__head--tabs">
            <Tabs<CaseTab> items={tabs} value={filters.tab} onChange={(tab) => update({ tab })} label="Nhóm hồ sơ" idPrefix="a-cases" variant="chip" />
          </div>
          <form className="a-filters" onSubmit={submitSearch} role="search">
            <label className="sr-only" htmlFor="a-cases-q">
              Tìm hồ sơ
            </label>
            <input
              id="a-cases-q"
              className="field__control field__control--dense a-filters__q"
              placeholder="Mã hồ sơ, mã thửa, địa chỉ…"
              value={draftQ}
              onChange={(e) => setDraftQ(e.target.value)}
            />
            <label className="sr-only" htmlFor="a-cases-unit">
              Địa bàn
            </label>
            <select id="a-cases-unit" className="field__control field__control--dense" value={filters.unit} onChange={(e) => update({ unit: e.target.value })}>
              <option value="">Tất cả địa bàn trong phạm vi</option>
              {(units.data?.data ?? []).map((u) => (
                <option key={u.code} value={u.code}>
                  {u.name ?? u.code}
                </option>
              ))}
            </select>
            <label className="sr-only" htmlFor="a-cases-type">
              Loại giao dịch
            </label>
            <select id="a-cases-type" className="field__control field__control--dense" value={filters.caseType} onChange={(e) => update({ caseType: e.target.value as CaseFilters["caseType"] })}>
              <option value="">Tất cả loại GD</option>
              {CASE_TYPES.map((t) => (
                <option key={t} value={t}>
                  {CASE_TYPE_LABEL[t]}
                </option>
              ))}
            </select>
            <Button type="submit" variant="secondary" size="sm">
              Tìm
            </Button>
          </form>
          <div id="a-cases-panel" role="tabpanel" aria-labelledby={`a-cases-tab-${filters.tab}`}>
            <DataTable
              caption="Danh sách hồ sơ giao dịch"
              columns={columns(now, selection)}
              rows={query.data?.data}
              rowKey={(c) => c.id ?? c.case_code ?? ""}
              isLoading={query.isPending}
              error={query.isError ? errorMessage(query.error) : null}
              onRetry={() => void query.refetch()}
              totalItems={meta?.total_items}
              unitLabel="hồ sơ"
              dense
              empty={
                applied.length > 0
                  ? {
                      title: "Không có hồ sơ khớp bộ lọc",
                      reason: `Đang áp: ${applied.join(", ")}.`,
                      action: (
                        <Button variant="secondary" size="sm" onClick={() => { setDraftQ(""); update({ tab: "all", step: null, unit: "", caseType: "", q: "" }); }}>
                          Xoá bộ lọc
                        </Button>
                      ),
                    }
                  : { title: "Chưa có hồ sơ nào", reason: "Không có hồ sơ giao dịch nào trong phạm vi dữ liệu của bạn." }
              }
            />
            <Pagination page={filters.page} totalPages={meta?.total_pages ?? 1} onChange={(page) => update({ page })} />
          </div>
        </section>
        <div className="a-cases__side">
          {canBulk ? <Workload onDone={done} /> : null}
          <StepTimes />
        </div>
      </div>
      {bulkOpen ? <BulkAssignDialog caseIds={picked} onClose={() => setBulkOpen(false)} onDone={done} /> : null}
    </>
  );
}

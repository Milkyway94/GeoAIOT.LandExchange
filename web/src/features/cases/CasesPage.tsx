"use client";

import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { FilePlus } from "lucide-react";
import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { ButtonLink, CaseStateBadge, Pagination, Tabs, displayStep } from "@/design";
import { formatDate, formatDateTime } from "@/lib/format";
import type { components } from "@/api/generated/transaction-service";
import { CASE_GROUPS, CASE_TYPE_LABEL, groupCounts, groupStates, readGroup, renumberStep, totalSteps, type CaseGroup } from "./caseListView";

type CaseRow = components["schemas"]["CitizenCaseSummary"];
const PAGE_SIZE = 10;

function StepCell({ row }: { row: CaseRow }) {
  if (!row.state || !row.case_type) return <>—</>;
  const step = renumberStep(row.case_type, displayStep(row.state, row.step_no));
  const total = totalSteps(row.case_type);
  return (
    <span className="tn">
      {step === null ? "—" : `Bước ${step}/${total}`}
      {row.step_label ? <span className="cs-sub">{row.step_label}</span> : null}
    </span>
  );
}

function ActionCell({ row }: { row: CaseRow }) {
  if (!row.citizen_action_required) return <span className="cs-sub">Không cần thao tác</span>;
  return (
    <span className="cs-action">
      <strong>{row.citizen_action_label ?? "Cần bổ sung"}</strong>
      {row.action_due_at ? <span className="cs-sub tn">Hạn {formatDateTime(row.action_due_at)}</span> : null}
    </span>
  );
}

/**
 * "Hồ sơ của tôi" (/ho-so) — GET /cases. Route là đề xuất của tài liệu (docs/07 C-07);
 * chưa có artboard riêng (CẦN CHỐT: CC-116), dựng theo bảng chuẩn UI-01.
 */
export function CasesPage() {
  const router = useRouter();
  const pathname = usePathname();
  const params = useSearchParams();
  const group = readGroup(params.get("nhom"));
  const pageRaw = Number(params.get("trang") ?? "1");
  const page = Number.isInteger(pageRaw) && pageRaw >= 1 ? pageRaw : 1;
  const states = groupStates(group);

  const query = useQuery({
    queryKey: ["cases", group, page],
    queryFn: () =>
      unwrap(api.transaction.GET("/cases", { params: { query: { page, page_size: PAGE_SIZE, ...(states.length ? { state: states } : {}) } } })),
    placeholderData: keepPreviousData,
  });

  const counts = groupCounts(query.data?.meta?.state_counts);

  function go(next: { group?: CaseGroup; page?: number }): void {
    const p = new URLSearchParams();
    const g = next.group ?? group;
    if (g !== "all") p.set("nhom", g);
    if ((next.page ?? 1) > 1) p.set("trang", String(next.page));
    const qs = p.toString();
    router.replace(qs ? `${pathname}?${qs}` : pathname, { scroll: false });
  }

  return (
    <div className="p-wide">
      <div className="p-head p-head--row">
        <div>
          <h1 className="c-page-title">Hồ sơ của tôi</h1>
          <p className="p-lead">Hồ sơ giao dịch quyền sử dụng đất bạn đã lập hoặc là một bên tham gia.</p>
        </div>
        <ButtonLink href="/ho-so/chon-hinh-thuc" icon={<FilePlus size={15} aria-hidden="true" />}>
          Lập hồ sơ mới
        </ButtonLink>
      </div>
      <Tabs items={CASE_GROUPS.map((g) => ({ key: g.key, label: g.label, count: counts?.[g.key] }))} value={group} onChange={(k) => go({ group: k })} label="Nhóm hồ sơ" idPrefix="cs" />
      <section id="cs-panel" role="tabpanel" aria-labelledby={`cs-tab-${group}`} className="p-panel">
        <QueryBlock
          query={query}
          blockName="Hồ sơ của tôi"
          forbiddenWhat="xem hồ sơ"
          isEmpty={(d) => (d.data ?? []).length === 0}
          empty={{
            title: group === "all" ? "Bạn chưa có hồ sơ nào" : "Không có hồ sơ trong nhóm này",
            reason:
              group === "all"
                ? "Lập hồ sơ mới để bắt đầu giao dịch. Giấy tờ nhân thân lấy từ VNeID, bạn không phải tải lên."
                : "Chọn nhóm Tất cả để xem mọi hồ sơ.",
            action:
              group === "all" ? (
                <ButtonLink href="/ho-so/chon-hinh-thuc" size="sm">
                  Lập hồ sơ mới
                </ButtonLink>
              ) : undefined,
          }}
        >
          {(d) => (
            <>
              <div className="nw-bar">
                <span className="tn">{d.meta?.total_items ?? 0} hồ sơ</span>
                <MockNote />
              </div>
              <div className="cd table-wrap">
                <table className="table cs-table">
                  <caption className="sr-only">Danh sách hồ sơ của tôi</caption>
                  <thead>
                    <tr>
                      <th scope="col">Mã hồ sơ</th>
                      <th scope="col">Hình thức</th>
                      <th scope="col">Thửa đất</th>
                      <th scope="col">Trạng thái</th>
                      <th scope="col">Tiến trình</th>
                      <th scope="col">Việc cần làm</th>
                      <th scope="col">Ngày nộp</th>
                    </tr>
                  </thead>
                  <tbody>
                    {(d.data ?? []).map((c) => (
                      <tr key={c.id ?? c.case_code} className={c.citizen_action_required ? "tr cs-row--action" : "tr"}>
                        <td data-label="Mã hồ sơ">
                          <Link href={`/ho-so/${encodeURIComponent(c.case_code ?? "")}`} className="mono">
                            {c.case_code}
                          </Link>
                        </td>
                        <td data-label="Hình thức">{c.case_type ? CASE_TYPE_LABEL[c.case_type] : "—"}</td>
                        <td data-label="Thửa đất">
                          <span className="tn">{c.parcel_code ?? "—"}</span>
                          {c.address_display ? <span className="cs-sub">{c.address_display}</span> : null}
                        </td>
                        <td data-label="Trạng thái">{c.state && c.case_type ? <CaseStateBadge state={c.state} caseType={c.case_type} /> : "—"}</td>
                        <td data-label="Tiến trình">
                          <StepCell row={c} />
                        </td>
                        <td data-label="Việc cần làm">
                          <ActionCell row={c} />
                        </td>
                        <td data-label="Ngày nộp" className="tn">
                          {formatDate(c.submitted_at)}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <div className="nw-foot">
                <Pagination page={d.meta?.page ?? 1} totalPages={d.meta?.total_pages ?? 1} onChange={(p) => go({ page: p })} label="Phân trang hồ sơ" />
              </div>
            </>
          )}
        </QueryBlock>
      </section>
    </div>
  );
}

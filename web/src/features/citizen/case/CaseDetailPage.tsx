"use client";

import { useQuery } from "@tanstack/react-query";
import Link from "next/link";
import { useState } from "react";
import { api } from "@/api/client";
import { ApiError, unwrap } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";
import { MockNote } from "@/components/MockNote";
import { ButtonLink, CaseStateBadge, EmptyState, StepProgress, displayStep, progressSteps } from "@/design";
import { CASE_TYPE_LABEL, renumberStep, totalSteps } from "@/features/cases/caseListView";
import { draftHref } from "../submit-types/typeView";
import { formatDate } from "@/lib/format";
import { CitizenBlock } from "../shared/CitizenBlock";
import { CaseClosure } from "./CaseClosure";
import { CaseDocuments, CaseFees, CaseInfo, CaseTimeline } from "./CaseSections";
import { CaseAgency, CaseAnchor, CaseDue, CaseRights, IntakeReceiptButton, hasIntakeReceipt } from "./CaseSide";
import { CaseSupplement } from "./CaseSupplement";
import { closureView } from "./caseDetailView";
import { useCaseId } from "./useCaseByCode";

/** C-10 — Chi tiết hồ sơ của tôi (CitizenCaseDetail.dc.html), route /ho-so/:case_code. */
export function CaseDetailPage({ code }: { code: string }) {
  const idQuery = useCaseId(code);
  const caseId = idQuery.data ?? "";
  const detail = useQuery({
    queryKey: ["case", caseId],
    queryFn: () => unwrap(api.transaction.GET("/cases/{id}", { params: { path: { id: caseId } } })),
    enabled: caseId !== "",
  });
  const [now] = useState(() => new Date());

  const notFound =
    (idQuery.error instanceof ApiError && idQuery.error.kind === "not_found") ||
    (detail.error instanceof ApiError && detail.error.kind === "not_found");

  return (
    <div className="p-narrow cc-page">
      <nav className="crumbs" aria-label="Đường dẫn">
        <Link href="/ho-so">Hồ sơ của tôi</Link>
        <span aria-hidden="true">/</span>
        <span className="mono" aria-current="page">
          {code}
        </span>
      </nav>
      {notFound ? (
        <div className="cd">
          <EmptyState
            title="Không tìm thấy hồ sơ"
            reason="Hồ sơ không có trong danh sách hồ sơ của bạn hoặc bạn không được uỷ quyền xem hồ sơ này."
            action={
              <ButtonLink href="/ho-so" size="sm">
                Về danh sách hồ sơ
              </ButtonLink>
            }
          />
        </div>
      ) : (
        <CitizenBlock query={idQuery} blockName="Chi tiết hồ sơ" forbiddenWhat="xem hồ sơ này">
          {() => (
            <CitizenBlock query={detail} blockName="Chi tiết hồ sơ" forbiddenWhat="xem hồ sơ này">
              {(body) => (body.data ? <CaseBody c={body.data} caseId={caseId} now={now} /> : null)}
            </CitizenBlock>
          )}
        </CitizenBlock>
      )}
    </div>
  );
}

type Detail = components["schemas"]["CitizenCaseDetail"];

function CaseBody({ c, caseId, now }: { c: Detail; caseId: string; now: Date }) {
  const state = c.state;
  const type = c.case_type ?? "transfer";
  const current = state ? displayStep(state, c.step_no) : null;
  const shown = renumberStep(type, current);
  const closure = closureView(state, c.timeline ?? [], c.reject_reason);
  const supplement = c.open_supplement?.status === "open" ? c.open_supplement : null;

  return (
    <>
      <header className="cc-head">
        <div>
          <div className="cc-head__row">
            <h1 className="cc-title mono">{c.case_code}</h1>
            {state ? <CaseStateBadge state={state} caseType={type} /> : null}
            <MockNote />
          </div>
          <p className="cc-sub">
            {CASE_TYPE_LABEL[type]} quyền sử dụng đất · Thửa <span className="mono">{c.parcel_code}</span>
            {c.address_display ? `, ${c.address_display}` : ""} · Nộp ngày{" "}
            <span className="tn">{formatDate(c.submitted_at)}</span>
          </p>
        </div>
        {state === "draft" ? (
          <ButtonLink href={draftHref(type, caseId)} size="sm">
            Tiếp tục khai hồ sơ
          </ButtonLink>
        ) : hasIntakeReceipt(c) ? (
          <IntakeReceiptButton caseId={caseId} />
        ) : null}
      </header>

      {supplement ? <CaseSupplement caseId={caseId} caseType={type} supplement={supplement} now={now} /> : null}
      {closure ? <CaseClosure view={closure} /> : null}

      <section className="cd cc-block" aria-labelledby="cc-steps">
        <h2 id="cc-steps" className="cc-h3">
          Tiến độ hồ sơ{shown !== null ? ` — bước ${shown} trong ${totalSteps(type)}` : ""}
        </h2>
        <StepProgress steps={progressSteps(type, current, "citizen")} label="Tiến độ hồ sơ" />
      </section>

      <div className="p-grid cc-grid">
        <div className="p-col">
          <CaseInfo c={c} />
          <CaseFees c={c} />
          <CaseDocuments c={c} />
          <CaseTimeline c={c} />
        </div>
        <aside className="p-col" aria-label="Thông tin bổ trợ">
          <CaseDue c={c} />
          <CaseAgency c={c} />
          <CaseAnchor anchor={c.decision_anchor} />
          <CaseRights c={c} caseId={caseId} />
        </aside>
      </div>
    </>
  );
}

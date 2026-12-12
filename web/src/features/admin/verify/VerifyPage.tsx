"use client";

import { useQuery } from "@tanstack/react-query";
import Link from "next/link";
import { useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button, CaseStateBadge, EmptyState } from "@/design";
import { formatArea, formatDate } from "@/lib/format";
import { Article55Panel } from "../common/Article55Panel";
import { approveGate } from "../common/decisions";
import { useCan } from "../common/useCan";
import { DisabledAction, Panel } from "../common/ui";
import { useCaseDetail, useVerification, type OfficerCaseDetail } from "../cases/queries";
import { ApproveDialog, LeaderApproveDialog, OutcomeNote, RejectDialog, SupplementDialog, type DecisionOutcome } from "./DecisionDialogs";

function VerifyQueue({ selected }: { selected: string | null }) {
  const query = useQuery({
    queryKey: ["admin", "verifications"],
    queryFn: () => unwrap(api.transaction.GET("/admin/verifications", { params: { query: { status: "pending", page_size: 50 } } })),
  });
  return (
    <Panel title="Hàng chờ xác thực" id="a-queue-title" className="a-verify__queue">
      <QueryBlock
        query={query}
        blockName="Hàng chờ xác thực"
        forbiddenWhat="xem hàng chờ xác thực"
        isEmpty={(d) => (d.data ?? []).length === 0}
        empty={{
          title: "Không có hồ sơ chờ xác thực",
          reason: "Không có hồ sơ nào chờ xử lý trong phạm vi phụ trách của bạn.",
        }}
      >
        {(d) => (
          <ul className="a-queue">
            {(d.data ?? []).map((q) => {
              const on = q.case_code === selected;
              return (
                <li key={q.case_id ?? q.case_code}>
                  <Link href={`/admin/xac-thuc/${encodeURIComponent(q.case_code ?? "")}`} className={on ? "a-queue__item on" : "a-queue__item"} aria-current={on ? "true" : undefined}>
                    <span className="a-queue__top">
                      <span className="mono a-queue__code">{q.case_code}</span>
                      {q.sla_breached ? <Badge tone="e">Quá hạn</Badge> : <Badge tone="w">Chờ</Badge>}
                    </span>
                    <span className="a-queue__meta tn">
                      {q.admin_unit?.name ?? q.admin_unit?.code ?? "—"} · {formatArea(q.area_m2)}
                    </span>
                    <span className="a-queue__meta tn">
                      Nộp: {formatDate(q.submitted_at)} · {q.submitter_name ?? "—"}
                    </span>
                  </Link>
                </li>
              );
            })}
          </ul>
        )}
      </QueryBlock>
    </Panel>
  );
}

type OpenDialog = "approve" | "reject" | "supplement" | "leader" | null;

function VerifyActions({ detail }: { detail: OfficerCaseDetail }) {
  const can = useCan();
  const verification = useVerification(detail.id);
  const [open, setOpen] = useState<OpenDialog>(null);
  const [outcome, setOutcome] = useState<DecisionOutcome | null>(null);
  const target = { id: detail.id ?? "", caseCode: detail.case_code ?? "", version: detail.version };
  const done = (o: DecisionOutcome) => {
    setOpen(null);
    setOutcome(o);
  };
  const gate = verification.data ? approveGate(verification.data, Boolean(detail.requires_two_level_approval)) : null;
  const isVerifying = detail.state === "verifying";

  return (
    <>
      <QueryBlock query={verification} blockName="Điều kiện pháp lý" forbiddenWhat="xem kết quả kiểm Điều 55">
        {(v) => <Article55Panel conditions={v.conditions} supplementary={v.supplementary_checks} />}
      </QueryBlock>
      {outcome ? <OutcomeNote outcome={outcome} onDismiss={() => setOutcome(null)} /> : null}
      <div className="a-actions" aria-label="Hành động xác thực">
        {can("case.approve") && gate ? (
          <span className="a-disabled">
            <Button size="sm" disabled={!gate.allowed || !isVerifying} onClick={() => setOpen("approve")} aria-describedby={!gate.allowed ? "approve-why" : undefined}>
              {gate.label}
            </Button>
            {!gate.allowed ? (
              <span id="approve-why" className="a-disabled__why">
                {gate.reason}
              </span>
            ) : null}
          </span>
        ) : null}
        {can("case.approve.dual") && detail.state === "pending_leader_approval" ? (
          <Button size="sm" onClick={() => setOpen("leader")}>
            Lãnh đạo duyệt cấp hai
          </Button>
        ) : null}
        {can("case.request_supplement") ? (
          <Button variant="secondary" size="sm" disabled={!isVerifying} onClick={() => setOpen("supplement")}>
            Yêu cầu bổ sung
          </Button>
        ) : null}
        {can("case.reject") ? (
          <Button variant="secondary" size="sm" className="btn--danger" disabled={!isVerifying} onClick={() => setOpen("reject")}>
            Từ chối
          </Button>
        ) : null}
        {/* CẦN CHỐT: T2.9-OFFICER-LIST — POST /admin/cases/{id}/assign cần officer_id nhưng hợp đồng chưa có nguồn danh sách cán bộ cùng đơn vị cho vai trò này. */}
        <DisabledAction label="Chuyển cán bộ" reason="Chưa có nguồn danh sách cán bộ cùng đơn vị trong đặc tả API." />
        {/* CẦN CHỐT: T2.9-NOTE-BODY — POST /admin/cases/{id}/notes chưa có lược đồ thân yêu cầu. */}
        <DisabledAction label="Ghi chú" reason="Lược đồ ghi chú nội bộ chưa chốt trong đặc tả API." />
      </div>
      {!isVerifying ? (
        <p className="a-hint">Hồ sơ không ở bước xác thực pháp lý nên không có quyết định xác thực nào để thực hiện.</p>
      ) : null}
      <p className="a-hint">
        Từ chối phải chọn lý do theo mẫu chuẩn kèm căn cứ pháp lý — công dân có quyền khiếu nại trong 30 ngày. Yêu cầu bổ sung đặt hạn phản hồi
        15 ngày và tạm dừng đếm thời hạn xử lý.
      </p>
      {open === "reject" ? <RejectDialog target={target} onClose={() => setOpen(null)} onDone={done} /> : null}
      {open === "supplement" ? <SupplementDialog target={target} onClose={() => setOpen(null)} onDone={done} /> : null}
      {open === "leader" ? <LeaderApproveDialog target={target} onClose={() => setOpen(null)} onDone={done} /> : null}
      {open === "approve" && verification.data ? (
        <ApproveDialog
          target={target}
          verification={verification.data}
          requiresTwoLevel={Boolean(detail.requires_two_level_approval)}
          onClose={() => setOpen(null)}
          onDone={done}
        />
      ) : null}
    </>
  );
}

function fileSize(bytes: number | undefined): string {
  if (!bytes) return "—";
  return bytes >= 1_048_576 ? `${(bytes / 1_048_576).toFixed(1).replace(".", ",")} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`;
}

function VerifyDetail({ caseCode }: { caseCode: string }) {
  const query = useCaseDetail(caseCode);
  return (
    <div className="a-verify__detail">
      <QueryBlock query={query} blockName="Hồ sơ đang xác thực" forbiddenWhat="xem hồ sơ này">
        {(d) => (
          <>
            <section className="cd a-block" aria-labelledby="a-vcase-title">
              <div className="a-block__head">
                <div>
                  <h2 id="a-vcase-title" className="mono a-case-code">
                    <Link href={`/admin/ho-so/${encodeURIComponent(d.case_code ?? "")}`}>{d.case_code}</Link>
                  </h2>
                  <p className="a-sub tn">
                    {d.parcel_detail?.land_type?.name ?? "—"} · {formatArea(d.parcel?.area_m2)} · {d.parcel?.admin_unit?.name ?? "—"} · thửa{" "}
                    {d.parcel?.parcel_code ?? "—"}
                  </p>
                </div>
                {d.state && d.case_type ? <CaseStateBadge state={d.state} caseType={d.case_type} /> : null}
              </div>
              <div className="a-block__body">
                <VerifyActions detail={d} />
              </div>
            </section>
            <Panel title="Hồ sơ đính kèm" id="a-vdocs-title" className="a-verify__docs">
              {(d.documents ?? []).length === 0 ? (
                <EmptyState title="Chưa có giấy tờ do công dân nộp" reason="Giấy tờ nhân thân lấy từ VNeID, không do công dân tải lên." />
              ) : (
                <ul className="a-docs">
                  {(d.documents ?? []).map((doc) => (
                    <li key={doc.id} className="a-docs__row">
                      <span>
                        <span className="a-docs__name">{doc.document_type?.name ?? doc.file_name}</span>
                        <span className="a-docs__meta tn">
                          {doc.file_name} · {fileSize(doc.size_bytes)}
                        </span>
                      </span>
                      {doc.download_url ? (
                        <a className="a-link" href={doc.download_url} target="_blank" rel="noopener noreferrer">
                          Xem
                        </a>
                      ) : null}
                    </li>
                  ))}
                </ul>
              )}
            </Panel>
          </>
        )}
      </QueryBlock>
    </div>
  );
}

/** A-04 Xác thực pháp lý — theo OfficerVerify.dc.html: hàng chờ bên trái, hồ sơ đang xét bên phải. */
export function VerifyPage({ caseCode }: { caseCode: string | null }) {
  return (
    <div className="a-verify">
      <VerifyQueue selected={caseCode} />
      {caseCode ? (
        <VerifyDetail caseCode={caseCode} />
      ) : (
        <div className="cd a-block a-verify__detail">
          <EmptyState title="Chọn một hồ sơ trong hàng chờ" reason="Bảng kiểm Điều 55 và các hành động hiện ở đây sau khi chọn hồ sơ." />
        </div>
      )}
    </div>
  );
}

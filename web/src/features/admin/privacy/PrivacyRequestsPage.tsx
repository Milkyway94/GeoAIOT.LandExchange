"use client";

import { useQuery } from "@tanstack/react-query";
import Link from "next/link";
import { useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button, DataTable, ForbiddenState } from "@/design";
import { formatDateTime, formatInt } from "@/lib/format";
import { Flash } from "../common/FormDialog";
import { useCan } from "../common/useCan";
import { PageBar, Panel, StatRow } from "../common/ui";
import { AssignDialog, PRIVACY_KEY, RefuseDialog, RespondDialog } from "./PrivacyDialogs";
import {
  countByType,
  DUE_BASIS_LABEL,
  isClosedRequest,
  PRIVACY_STATUS_VIEW,
  PRIVACY_TYPE_LABEL,
  type PrivacyRequest,
  type PrivacyStatus,
  type PrivacyType,
} from "./privacyModel";

type Dialog = { kind: "assign" | "respond" | "refuse"; r: PrivacyRequest };

function useRetentionGroups() {
  return useQuery({
    queryKey: ["admin", "retention", "policies"],
    queryFn: () => unwrap(api.document.GET("/admin/retention-policies", { params: { query: { page: 1, page_size: 100 } } })),
  });
}

function Detail({ r, onAction }: { r: PrivacyRequest; onAction: (d: Dialog) => void }) {
  const can = useCan();
  const closed = isClosedRequest(r.status);
  const st = r.status ?? "submitted";
  return (
    <Panel title={`Yêu cầu ${r.request_code ?? ""}`} id="pv-detail" aside={<Badge tone={PRIVACY_STATUS_VIEW[st].tone}>{PRIVACY_STATUS_VIEW[st].label}</Badge>}>
      <div className="a-pad a-stack">
        <p className="a-sub">
          {r.subject_full_name ?? "—"} · Định danh {r.subject_national_id_masked ?? "—"} · {r.request_type ? PRIVACY_TYPE_LABEL[r.request_type] : "—"}
          {r.related_case_code ? ` · hồ sơ ${r.related_case_code}` : ""}
        </p>
        <p>{r.request_text}</p>
        <p className="a-sub tn">
          Nhận {formatDateTime(r.received_at)} · Hạn trả lời {formatDateTime(r.due_at)} ({formatInt(r.deadline_hours ?? null)} giờ liên tục theo{" "}
          {DUE_BASIS_LABEL[r.due_basis ?? ""] ?? "Nghị định 13/2023/NĐ-CP"})
        </p>
        {r.request_type === "deletion" && !closed ? (
          <p className="a-warn" role="note">
            Yêu cầu xoá: phải tách rõ phần xoá được và phần không xoá được kèm căn cứ từng nhóm trước khi trả lời. Không được trả lời chung chung là đã xoá
            hoặc không xoá được.
          </p>
        ) : null}
        {r.response_text ? (
          <>
            <p className="lb">Văn bản đã trả lời {formatDateTime(r.answered_at)}</p>
            <pre className="a-preview__body">{r.response_text}</pre>
            {r.refusal_legal_basis ? <p className="a-sub">Căn cứ từ chối: {r.refusal_legal_basis}</p> : null}
          </>
        ) : null}
        {!closed ? (
          <div className="a-actions">
            {can("privacy.request.handle") ? <Button size="sm" onClick={() => onAction({ kind: "respond", r })}>{r.request_type === "deletion" ? "Duyệt phạm vi và gửi trả lời" : "Gửi trả lời"}</Button> : null}
            {can("privacy.request.handle") || can("privacy.request.list") ? (
              <Button variant="secondary" size="sm" onClick={() => onAction({ kind: "assign", r })}>{can("user.list") ? "Phân công" : "Nhận xử lý"}</Button>
            ) : null}
            {r.request_type === "deletion" && can("privacy.request.refuse") ? (
              <Button variant="secondary" size="sm" className="btn--danger" onClick={() => onAction({ kind: "refuse", r })}>Từ chối vì diện lưu trữ</Button>
            ) : null}
          </div>
        ) : null}
      </div>
    </Panel>
  );
}

function SidePanels({ rows }: { rows: readonly PrivacyRequest[] }) {
  const overdue = rows.filter((r) => r.is_overdue).length;
  const reminder = rows.find((r) => typeof r.reminder_before_hours === "number")?.reminder_before_hours ?? null;
  return (
    <aside className="a-cases__side">
      <Panel title="Thời hạn trả lời" id="pv-deadline" aside={<Badge tone="i">Theo NĐ 13/2023</Badge>}>
        <div className="a-pad a-stack">
          <p className="a-hint">
            Hạn trả lời là 72 giờ liên tục kể từ thời điểm nhận yêu cầu. Mốc này là thời hạn luật định, không phải tham số do Sở đặt; cấu hình chỉ đặt được
            mốc nhắc trước hạn.
          </p>
          <dl className="a-kv">
            <div><dt>Thời hạn luật định</dt><dd className="tn">72 giờ</dd></div>
            <div><dt>Nhắc cán bộ trước hạn</dt><dd className="tn">{reminder === null ? "—" : `${formatInt(reminder)} giờ`}</dd></div>
            <div><dt>Yêu cầu đang quá hạn</dt><dd className={overdue ? "tn a-text-e" : "tn"}>{formatInt(overdue)}</dd></div>
          </dl>
        </div>
      </Panel>
      <Panel title="Rút lại đồng ý" id="pv-consent" mock={false}>
        <ul className="a-list a-pad a-hint">
          <li>Rút lại đồng ý không làm mất hiệu lực việc xử lý dữ liệu đã thực hiện trước đó.</li>
          <li>Sàn chỉ dừng xử lý từ thời điểm rút lại và ghi mốc thời gian vào nhật ký.</li>
          <li>Việc xử lý dữ liệu để giải quyết hồ sơ đã nộp dựa trên thủ tục hành chính, không dựa trên sự đồng ý, nên không dừng được bằng cách rút lại đồng ý.</li>
        </ul>
      </Panel>
      <Panel title="Trỏ sang màn khác" id="pv-links" mock={false}>
        <ul className="a-list a-pad">
          <li><Link className="a-link" href="/admin/thoi-han-luu-tru">Thời hạn lưu trữ →</Link><p className="a-sub">Phần nào xoá được phụ thuộc thời hạn lưu của từng nhóm dữ liệu.</p></li>
          <li><Link className="a-link" href="/admin/bieu-mau">Biểu mẫu và mẫu thông báo →</Link></li>
          <li><Link className="a-link" href="/admin/nhat-ky">Nhật ký kiểm toán →</Link><p className="a-sub">Mọi lần xem và kết xuất dữ liệu công dân đều được ghi lại.</p></li>
        </ul>
      </Panel>
    </aside>
  );
}

/**
 * A-17 Yêu cầu của chủ thể dữ liệu — theo DataSubjectRequests.dc.html. Quản trị hệ thống không vào được (AC-008a, ràng
 * buộc 9): không có mã quyền nào của nhóm privacy.request thì hiện trạng thái không có quyền, không gọi API.
 */
export function PrivacyRequestsPage() {
  const can = useCan();
  const allowed = can("privacy.request.list") || can("privacy.request.handle");
  const [type, setType] = useState<"" | PrivacyType>("");
  const [status, setStatus] = useState<"" | PrivacyStatus>("");
  const [openId, setOpenId] = useState<string | null>(null);
  const [dialog, setDialog] = useState<Dialog | null>(null);
  const [flash, setFlash] = useState<string | null>(null);
  const all = useQuery({
    queryKey: [...PRIVACY_KEY, "all"],
    queryFn: () => unwrap(api.identity.GET("/admin/privacy-requests", { params: { query: { page: 1, page_size: 100 } } })),
    enabled: allowed,
  });
  const groups = useRetentionGroups();
  if (!allowed) {
    return (
      <div className="cd a-block">
        <ForbiddenState what="xem yêu cầu của chủ thể dữ liệu" reason="Nội dung yêu cầu là dữ liệu cá nhân của công dân; quản trị hệ thống không được xem (AC-008a)." />
      </div>
    );
  }
  const done = (m: string) => {
    setDialog(null);
    setFlash(m);
  };
  return (
    <>
      <PageBar lead={<p className="a-sub">Bốn quyền theo Nghị định 13/2023/NĐ-CP về bảo vệ dữ liệu cá nhân.</p>} />
      <Flash text={flash} onClose={() => setFlash(null)} />
      <QueryBlock query={all} blockName="Yêu cầu của chủ thể dữ liệu" forbiddenWhat="xem yêu cầu của chủ thể dữ liệu">
        {(d) => {
          const rows = d.data ?? [];
          const shown = rows.filter((r) => (!type || r.request_type === type) && (!status || (status === "overdue" ? r.is_overdue : r.status === status)));
          const open = rows.find((r) => r.id === openId);
          return (
            <>
              <StatRow
                label="Số yêu cầu theo loại"
                items={countByType(rows).map((c) => ({
                  label: PRIVACY_TYPE_LABEL[c.type],
                  value: formatInt(c.total),
                  note: c.overdue ? `${formatInt(c.overdue)} quá hạn trả lời` : "0 yêu cầu quá hạn",
                  tone: c.overdue ? ("e" as const) : undefined,
                }))}
              />
              <div className="a-cases">
                <div className="a-stack">
                  <Panel title="Danh sách yêu cầu" id="pv-list">
                    <div className="a-filters">
                      <select className="field__control" aria-label="Lọc theo loại yêu cầu" value={type} onChange={(e) => setType(e.target.value as "" | PrivacyType)}>
                        <option value="">Mọi loại yêu cầu</option>
                        {(Object.keys(PRIVACY_TYPE_LABEL) as PrivacyType[]).map((k) => (
                          <option key={k} value={k}>{PRIVACY_TYPE_LABEL[k]}</option>
                        ))}
                      </select>
                      <select className="field__control" aria-label="Lọc theo trạng thái" value={status} onChange={(e) => setStatus(e.target.value as "" | PrivacyStatus)}>
                        <option value="">Mọi trạng thái</option>
                        {(Object.keys(PRIVACY_STATUS_VIEW) as PrivacyStatus[]).map((k) => (
                          <option key={k} value={k}>{PRIVACY_STATUS_VIEW[k].label}</option>
                        ))}
                      </select>
                    </div>
                    <DataTable
                      caption="Danh sách yêu cầu"
                      rows={shown}
                      rowKey={(r) => r.id ?? ""}
                      totalItems={d.meta?.total_items}
                      unitLabel="yêu cầu"
                      empty={{ title: "Không có yêu cầu nào khớp bộ lọc", reason: "Đổi loại yêu cầu hoặc trạng thái." }}
                      columns={[
                        { key: "c", header: "Mã yêu cầu", render: (r) => <span className="mono">{r.request_code}</span> },
                        {
                          key: "s",
                          header: "Công dân",
                          render: (r) => (
                            <span className="a-cell2">
                              <strong>{r.subject_full_name ?? "—"}</strong>
                              <span className="a-cell2__sub tn">Định danh {r.subject_national_id_masked ?? "—"}</span>
                            </span>
                          ),
                        },
                        { key: "t", header: "Loại yêu cầu", render: (r) => (r.request_type ? PRIVACY_TYPE_LABEL[r.request_type] : "—") },
                        { key: "r", header: "Ngày nhận", render: (r) => <span className="tn">{formatDateTime(r.received_at)}</span> },
                        { key: "d", header: "Hạn trả lời", render: (r) => <span className={r.is_overdue ? "tn a-text-e" : "tn"}>{formatDateTime(r.due_at)}</span> },
                        {
                          key: "st",
                          header: "Trạng thái",
                          render: (r) => {
                            const v = PRIVACY_STATUS_VIEW[r.is_overdue && !isClosedRequest(r.status) ? "overdue" : r.status ?? "submitted"];
                            return <Badge tone={v.tone}>{v.label}</Badge>;
                          },
                        },
                        { key: "o", header: "Cán bộ xử lý", render: (r) => r.assigned_officer?.full_name ?? "chưa phân công" },
                        {
                          key: "x",
                          header: "Thao tác",
                          render: (r) => (
                            <Button variant="secondary" size="sm" onClick={() => setOpenId(r.id ?? null)} aria-label={`Mở yêu cầu ${r.request_code ?? ""}`}>
                              Mở
                            </Button>
                          ),
                        },
                      ]}
                    />
                  </Panel>
                  {open ? <Detail r={open} onAction={setDialog} /> : null}
                </div>
                <SidePanels rows={rows} />
              </div>
            </>
          );
        }}
      </QueryBlock>
      {dialog?.kind === "assign" ? <AssignDialog r={dialog.r} onClose={() => setDialog(null)} onDone={done} /> : null}
      {dialog?.kind === "respond" ? (
        <RespondDialog
          r={dialog.r}
          groups={(groups.data?.data ?? []).map((g) => ({ name: g.name, basis: g.legal_basis }))}
          onClose={() => setDialog(null)}
          onDone={done}
        />
      ) : null}
      {dialog?.kind === "refuse" ? <RefuseDialog r={dialog.r} onClose={() => setDialog(null)} onDone={done} /> : null}
    </>
  );
}

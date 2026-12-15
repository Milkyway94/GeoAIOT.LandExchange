"use client";

import { useQuery } from "@tanstack/react-query";
import Link from "next/link";
import { useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button, DataTable, EmptyState } from "@/design";
import { useOfficer } from "@/layout/useOfficer";
import { formatDate, formatDateTime, formatInt } from "@/lib/format";
import { Flash } from "../common/FormDialog";
import { UnitName } from "../common/UnitName";
import { useCan } from "../common/useCan";
import { DisabledAction, PageBar, Panel, StatRow } from "../common/ui";
import { DestroyDialog, HoldDialog, PolicyDialog, RETENTION_KEY, ReleaseHoldDialog } from "./RetentionDialogs";
import {
  canConfirmDestruction,
  DUE_STATUS_VIEW,
  EXPIRY_ACTION_LABEL,
  hasRetention,
  retentionText,
  START_EVENT_LABEL,
  type DueItem,
  type RetentionPolicy,
} from "./retentionModel";

type Dialog =
  | { kind: "policy"; p: RetentionPolicy }
  | { kind: "destroy"; item: DueItem }
  | { kind: "hold" }
  | { kind: "release"; id: string; caseCode: string };

function PolicyHistory({ code }: { code: string }) {
  const q = useQuery({
    queryKey: [...RETENTION_KEY, "history", code],
    queryFn: () => unwrap(api.document.GET("/admin/retention-policies/{code}/history", { params: { path: { code }, query: { page: 1, page_size: 20 } } })),
  });
  return (
    <QueryBlock query={q} blockName="Lịch sử danh mục" isEmpty={(d) => d.data.length === 0} empty={{ title: "Chưa có lần sửa nào", reason: "Dòng danh mục giữ nguyên từ khi khai báo." }}>
      {(d) => (
        <ul className="a-list a-pad">
          {d.data.map((h) => (
            <li key={`${h.policy_version}-${h.changed_at}`}>
              <p className="a-sub tn">
                Phiên bản {h.policy_version} · {h.operation === "insert" ? "Khai báo" : "Sửa"} · {h.changed_by?.full_name ?? "—"} · {formatDateTime(h.changed_at)}
              </p>
              <p>
                {retentionText(h).value} · {EXPIRY_ACTION_LABEL[h.action_on_expiry]} · {h.legal_basis}
              </p>
            </li>
          ))}
        </ul>
      )}
    </QueryBlock>
  );
}

/** A-18 Thời hạn lưu trữ dữ liệu — theo RetentionPolicy.dc.html. Không tác vụ nào huỷ dữ liệu mà không có người duyệt. */
export function RetentionPage() {
  const can = useCan();
  const isLeader = (useOfficer().data?.roles ?? []).includes("unit_leader");
  const policies = useQuery({ queryKey: [...RETENTION_KEY, "policies"], queryFn: () => unwrap(api.document.GET("/admin/retention-policies", { params: { query: { page: 1, page_size: 100 } } })) });
  const due = useQuery({ queryKey: [...RETENTION_KEY, "due"], queryFn: () => unwrap(api.document.GET("/admin/retention-due-items", { params: { query: { page: 1, page_size: 50 } } })) });
  const holds = useQuery({ queryKey: [...RETENTION_KEY, "holds"], queryFn: () => unwrap(api.document.GET("/admin/retention-legal-holds", { params: { query: { page: 1, page_size: 50, active: true } } })) });
  const [dialog, setDialog] = useState<Dialog | null>(null);
  const [historyOf, setHistoryOf] = useState<string | null>(null);
  const [flash, setFlash] = useState<string | null>(null);
  const list = policies.data?.data ?? [];
  const withTerm = list.filter(hasRetention).length;
  const done = (m: string) => {
    setDialog(null);
    setFlash(m);
  };
  return (
    <>
      <PageBar
        lead={<p className="a-sub">Đề nghị tiêu huỷ là việc của tác vụ nền; duyệt là việc của lãnh đạo đơn vị.</p>}
        actions={
          <>
            <Link className="btn btn--secondary btn--sm" href="/admin/bieu-mau">Mẫu biên bản huỷ</Link>
            {isLeader ? <Button size="sm" variant="secondary" onClick={() => setDialog({ kind: "hold" })}>Đặt cờ giữ lại pháp lý</Button> : null}
          </>
        }
      />
      <Flash text={flash} onClose={() => setFlash(null)} />
      <StatRow
        label="Số liệu thời hạn lưu trữ"
        items={[
          { label: "Nhóm dữ liệu đã khai báo", value: policies.data ? formatInt(policies.data.meta?.total_items ?? list.length) : "—" },
          { label: "Nhóm đã có thời hạn lưu", value: policies.data ? `${formatInt(withTerm)} / ${formatInt(list.length)}` : "—", note: withTerm < list.length ? "Chờ danh mục lưu trữ của Sở" : undefined, tone: withTerm < list.length ? "w" : undefined },
          { label: "Bản ghi đang giữ", value: "—", note: "Chưa có nguồn số liệu" },
          { label: "Hồ sơ bị khoá không huỷ", value: holds.data ? formatInt(holds.data.meta?.total_items ?? holds.data.data.length) : "—" },
        ]}
      />
      {withTerm < list.length ? (
        <p className="cd a-warn" role="note">
          Thời hạn lưu của từng nhóm phải lấy theo danh mục hồ sơ lưu trữ của Sở Nông nghiệp và Môi trường. Danh mục này chưa được cung cấp, nên các ô thời hạn
          để trống và tác vụ chỉ chạy ở chế độ rà soát, không huỷ bản ghi nào. Hệ thống không tự đặt con số thay Sở.
        </p>
      ) : null}
      <div className="a-cases">
        <div className="a-stack">
          <Panel title="Nhóm dữ liệu và thời hạn lưu" id="rt-policies">
            <QueryBlock query={policies} blockName="Danh mục thời hạn lưu" forbiddenWhat="xem danh mục thời hạn lưu trữ">
              {() => (
                <DataTable
                  caption="Nhóm dữ liệu và thời hạn lưu"
                  rows={list}
                  rowKey={(p) => p.code}
                  unitLabel="nhóm"
                  empty={{ title: "Chưa khai báo nhóm dữ liệu nào", reason: "Danh mục thêm khi Sở cung cấp thời hạn." }}
                  columns={[
                    {
                      key: "n",
                      header: "Nhóm dữ liệu",
                      render: (p) => (
                        <span className="a-cell2">
                          <strong>{p.name}</strong>
                          <span className="a-cell2__sub">{p.document_group} · {START_EVENT_LABEL[p.start_event]}</span>
                        </span>
                      ),
                    },
                    {
                      key: "t",
                      header: "Thời hạn lưu",
                      render: (p) => {
                        const r = retentionText(p);
                        return (
                          <span className="a-cell2">
                            <span className="tn">{r.value}</span>
                            {r.pending ? <span className="a-cell2__sub a-text-w">Chờ Sở xác định</span> : null}
                          </span>
                        );
                      },
                    },
                    { key: "b", header: "Căn cứ", render: (p) => p.legal_basis },
                    { key: "a", header: "Khi hết thời hạn", render: (p) => EXPIRY_ACTION_LABEL[p.action_on_expiry] },
                    {
                      key: "x",
                      header: "Thao tác",
                      render: (p) => (
                        <span className="a-actions">
                          {can("retention.policy.update") ? (
                            <Button variant="secondary" size="sm" onClick={() => setDialog({ kind: "policy", p })} aria-label={`Sửa ${p.name}`}>Sửa</Button>
                          ) : null}
                          <Button variant="secondary" size="sm" aria-expanded={historyOf === p.code} onClick={() => setHistoryOf(historyOf === p.code ? null : p.code)}>
                            Lịch sử
                          </Button>
                        </span>
                      ),
                    },
                  ]}
                />
              )}
            </QueryBlock>
            {historyOf ? <PolicyHistory code={historyOf} /> : null}
            <p className="a-pad a-hint">
              Hành động khi hết thời hạn: chuyển lưu trữ — đưa sang kho lưu trữ, không còn tra cứu thường ngày; huỷ có biên bản; rà soát — cán bộ xem lại trước
              khi quyết định.
            </p>
          </Panel>
          <Panel title="Tài liệu đã đến hạn, chờ lãnh đạo duyệt" id="rt-due">
            <QueryBlock query={due} blockName="Tài liệu đến hạn">
              {(d) => (
                <DataTable
                  caption="Tài liệu đến hạn"
                  rows={d.data ?? []}
                  rowKey={(i) => i.id ?? ""}
                  totalItems={d.meta?.total_items}
                  unitLabel="tài liệu"
                  empty={{ title: "Chưa có tài liệu nào đến hạn", reason: "Danh sách đề nghị huỷ trống vì chưa có nhóm nào có thời hạn để so sánh." }}
                  columns={[
                    { key: "o", header: "Tài liệu", render: (i) => i.object_label },
                    { key: "g", header: "Nhóm", render: (i) => i.document_group },
                    { key: "u", header: "Phường, xã", render: (i) => <UnitName unit={i.admin_unit} /> },
                    { key: "e", header: "Hết hạn", render: (i) => <span className="tn">{formatDate(i.retention_expired_at)}</span> },
                    { key: "s", header: "Trạng thái", render: (i) => (i.status ? <Badge tone={DUE_STATUS_VIEW[i.status].tone}>{DUE_STATUS_VIEW[i.status].label}</Badge> : "—") },
                    {
                      key: "x",
                      header: "Thao tác",
                      render: (i) =>
                        can("retention.destroy.confirm") && canConfirmDestruction(i) ? (
                          <Button variant="secondary" size="sm" className="btn--danger" onClick={() => setDialog({ kind: "destroy", item: i })}>Xác nhận tiêu huỷ</Button>
                        ) : i.legal_hold ? (
                          <span className="a-sub">Giữ lại pháp lý — không huỷ</span>
                        ) : (
                          "—"
                        ),
                    },
                  ]}
                />
              )}
            </QueryBlock>
          </Panel>
          <Panel title="Tác vụ định kỳ" id="rt-jobs" aside={<Badge tone="w">Chế độ chỉ rà soát</Badge>} mock={false}>
            <EmptyState title="Chưa có nguồn dữ liệu lần chạy tác vụ" reason="Lịch sử lần chạy và lệnh chạy ngay chưa có endpoint (docs/07 mục 3, việc số 6)." />
            <div className="a-pad"><DisabledAction label="Chạy rà soát ngay" reason="Chưa có endpoint chạy tác vụ rà soát." /></div>
          </Panel>
        </div>
        <aside className="a-cases__side">
          <Panel title="Hồ sơ không được huỷ" id="rt-holds" aside={holds.data ? <span className="a-sub tn">{formatInt(holds.data.data.length)} hồ sơ</span> : null}>
            <div className="a-pad a-stack">
              <QueryBlock query={holds} blockName="Cờ giữ lại pháp lý" isEmpty={(d) => d.data.length === 0} empty={{ title: "Không có hồ sơ nào bị khoá huỷ", reason: "Chưa có hồ sơ đang khiếu nại hoặc toà thụ lý trong phạm vi của bạn." }}>
                {(d) => (
                  <ul className="a-list">
                    {d.data.map((h) => (
                      <li key={h.id} className="a-row-between">
                        <span>
                          <span className="mono">{h.case_code}</span>
                          <span className="a-sub"> · {h.reason} · {formatInt(h.held_item_count)} mục · đặt {formatDate(h.set_at)} bởi {h.set_by?.full_name ?? "—"}</span>
                        </span>
                        {isLeader ? (
                          <Button variant="secondary" size="sm" onClick={() => setDialog({ kind: "release", id: h.id, caseCode: h.case_code })}>Gỡ cờ</Button>
                        ) : null}
                      </li>
                    ))}
                  </ul>
                )}
              </QueryBlock>
              <p className="a-hint">Cờ khoá huỷ đặt ở mức hồ sơ và lan sang toàn bộ giấy tờ đính kèm, thông báo đã gửi và nhật ký của hồ sơ đó.</p>
            </div>
          </Panel>
          <Panel title="Nguyên tắc huỷ dữ liệu" id="rt-rules" mock={false}>
            <ul className="a-list a-pad a-hint">
              <li>Huỷ phải có biên bản: nhóm dữ liệu, số bản ghi, khoảng thời gian, căn cứ, người đề nghị và người duyệt.</li>
              <li>Mọi lần huỷ vào nhật ký kiểm toán. Nhật ký của việc huỷ không bị huỷ theo.</li>
              <li>Không tác vụ nào được huỷ dữ liệu mà không có người duyệt. Tác vụ chỉ lập danh sách đề nghị.</li>
              <li>Huỷ là huỷ không hồi phục, kể cả bản sao lưu. Bản sao lưu đang giữ phải được ghi rõ trong biên bản.</li>
            </ul>
          </Panel>
          <Panel title="Câu hỏi đang chờ trả lời" id="rt-questions" mock={false}>
            <ul className="a-list a-pad a-hint">
              <li>Sở Nông nghiệp và Môi trường: thời hạn lưu của từng nhóm theo danh mục hồ sơ lưu trữ nào?</li>
              <li>Sở Nông nghiệp và Môi trường: hồ sơ hết thời hạn chuyển sang kho lưu trữ nào, ai nhận và theo định dạng gì?</li>
              <li>Bộ phận pháp chế: biên bản huỷ dữ liệu cần cấp nào duyệt và lưu ở đâu?</li>
            </ul>
          </Panel>
          <Panel title="Trỏ sang màn khác" id="rt-links" mock={false}>
            <ul className="a-list a-pad">
              {can("privacy.request.list") || can("privacy.request.handle") ? <li><Link className="a-link" href="/admin/yeu-cau-du-lieu">Yêu cầu của chủ thể dữ liệu →</Link></li> : null}
              <li><Link className="a-link" href="/admin/nhat-ky-ket-noi">Nhật ký gọi kết nối →</Link></li>
              <li><Link className="a-link" href="/admin/bieu-mau">Biểu mẫu và mẫu thông báo →</Link></li>
            </ul>
          </Panel>
        </aside>
      </div>
      {dialog?.kind === "policy" ? <PolicyDialog p={dialog.p} onClose={() => setDialog(null)} onDone={done} /> : null}
      {dialog?.kind === "destroy" ? <DestroyDialog item={dialog.item} onClose={() => setDialog(null)} onDone={done} /> : null}
      {dialog?.kind === "hold" ? <HoldDialog onClose={() => setDialog(null)} onDone={done} /> : null}
      {dialog?.kind === "release" ? <ReleaseHoldDialog id={dialog.id} caseCode={dialog.caseCode} onClose={() => setDialog(null)} onDone={done} /> : null}
    </>
  );
}

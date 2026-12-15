"use client";

import { useQuery } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button, DataTable, Tabs } from "@/design";
import { useOfficer } from "@/layout/useOfficer";
import { formatDate, formatInt } from "@/lib/format";
import { Flash } from "../common/FormDialog";
import { useCan } from "../common/useCan";
import { DisabledAction, PageBar, Panel } from "../common/ui";
import { TEMPLATES_KEY, TemplateDraftDialog, TemplatePublishDialog, TemplateWithdrawDialog } from "./TemplateDialogs";
import { TemplatePreview } from "./TemplatePreview";
import {
  CHANNEL_LABEL,
  channelCounts,
  currentVersion,
  fromDocTemplate,
  fromNotifyTemplate,
  openDraft,
  TEMPLATE_STATUS_VIEW,
  type TemplateRow,
  type VersionLite,
} from "./templateModel";

type TabKey = "all" | "form" | "notify" | "draft" | "withdrawn";
const TABS: readonly { key: TabKey; label: string }[] = [
  { key: "all", label: "Tất cả mẫu" },
  { key: "form", label: "Biểu mẫu hành chính" },
  { key: "notify", label: "Mẫu thông báo gửi công dân" },
  { key: "draft", label: "Bản nháp" },
  { key: "withdrawn", label: "Đã ngừng áp dụng" },
];

type Dialog = { kind: "draft"; t: TemplateRow } | { kind: "publish"; t: TemplateRow } | { kind: "withdraw"; t: TemplateRow; v: VersionLite };

function useTemplates() {
  const docs = useQuery({
    queryKey: [...TEMPLATES_KEY, "form"],
    queryFn: () => unwrap(api.document.GET("/admin/document-templates", { params: { query: { page: 1, page_size: 100 } } })),
  });
  const notify = useQuery({
    queryKey: [...TEMPLATES_KEY, "notify"],
    queryFn: () => unwrap(api.notification.GET("/admin/templates", { params: { query: { page: 1, page_size: 100 } } })),
  });
  return { docs, notify };
}

function matchTab(t: TemplateRow, tab: TabKey): boolean {
  if (tab === "form" || tab === "notify") return t.group === tab;
  if (tab === "draft") return Boolean(t.openDraftId) || t.status === "draft";
  if (tab === "withdrawn") return t.status === "withdrawn";
  return true;
}

function TemplateTable({ title, rows, onOpen, note }: { title: string; rows: TemplateRow[]; onOpen: (t: TemplateRow) => void; note?: string }) {
  return (
    <Panel title={title} id={`ft-${title}`} aside={<span className="a-sub tn">{formatInt(rows.length)} mẫu</span>}>
      <DataTable
        caption={title}
        rows={rows}
        rowKey={(t) => `${t.group}-${t.code}`}
        unitLabel="mẫu"
        empty={{ title: "Nhóm mẫu này chưa có mẫu nào", reason: "Mẫu được thêm khi Sở cung cấp danh mục." }}
        columns={[
          {
            key: "n",
            header: "Tên mẫu và mã mẫu",
            render: (t) => (
              <span className="a-cell2">
                <strong>{t.name}</strong>
                <span className="a-cell2__sub mono">{t.code}</span>
              </span>
            ),
          },
          { key: "k", header: "Loại", render: (t) => t.kindLabel },
          { key: "v", header: "Phiên bản", render: (t) => <span className="tn">{t.publishedVersionNo ? `v${t.publishedVersionNo}` : "—"}</span> },
          { key: "f", header: "Hiệu lực từ", render: (t) => <span className="tn">{formatDate(currentVersion(t)?.effectiveFrom ?? t.publishedAt)}</span> },
          { key: "e", header: "Người sửa cuối", render: (t) => t.lastEditor ?? "—" },
          {
            key: "s",
            header: "Trạng thái",
            render: (t) => (
              <span className="a-stack-inline">
                <Badge tone={TEMPLATE_STATUS_VIEW[t.status].tone}>{TEMPLATE_STATUS_VIEW[t.status].label}</Badge>
                {t.openDraftId && t.status !== "draft" ? <Badge tone="m">Có bản nháp</Badge> : null}
              </span>
            ),
          },
          {
            key: "a",
            header: "Thao tác",
            render: (t) => (
              <Button variant="secondary" size="sm" onClick={() => onOpen(t)} aria-label={`Xem mẫu ${t.code}`}>
                Xem
              </Button>
            ),
          },
        ]}
      />
      {note ? <p className="a-pad a-hint">{note}</p> : null}
    </Panel>
  );
}

function Detail({ t, onAction }: { t: TemplateRow; onAction: (d: Dialog) => void }) {
  const can = useCan();
  const me = useOfficer().data?.id;
  const cur = currentVersion(t);
  const draft = openDraft(t);
  const ownDraft = Boolean(draft && me && draft.draftedById === me);
  const shown = cur ?? draft;
  return (
    <Panel title={`Xem trước — ${t.code}${shown ? ` v${shown.versionNo}` : ""}`} id="ft-preview" aside={<Badge tone={TEMPLATE_STATUS_VIEW[t.status].tone}>{TEMPLATE_STATUS_VIEW[t.status].label}</Badge>}>
      <div className="a-pad a-stack">
        {shown ? (
          <>
            {shown.title ? <p className="a-setting__name">{shown.title}</p> : null}
            <pre className="a-preview__body">{shown.body}</pre>
            <p className="lb">Biến thay thế</p>
            {shown.placeholders.length ? (
              <ul className="a-tags">
                {shown.placeholders.map((p) => (
                  <li key={p} className="mono">{`{{${p}}}`}</li>
                ))}
              </ul>
            ) : (
              <p className="a-hint">Mẫu không có biến thay thế.</p>
            )}
          </>
        ) : (
          <p className="a-hint">Mẫu chưa có phiên bản nào.</p>
        )}
        <p className="lb">Phiên bản</p>
        <ol className="a-list">
          {[...t.versions].sort((a, b) => b.versionNo - a.versionNo).map((v) => (
            <li key={v.id} className="a-row-between">
              <span>
                <strong className="tn">v{v.versionNo}</strong>{" "}
                <span className="a-sub">
                  {TEMPLATE_STATUS_VIEW[v.status].label} · {v.draftedBy ?? "—"}
                  {v.effectiveFrom ? ` · hiệu lực ${formatDate(v.effectiveFrom)}` : ""}
                  {v.changeNote ? ` · ${v.changeNote}` : ""}
                </span>
              </span>
              {v.status === "published" && can("template.publish") ? (
                <Button variant="secondary" size="sm" onClick={() => onAction({ kind: "withdraw", t, v })}>Ngừng áp dụng</Button>
              ) : null}
            </li>
          ))}
        </ol>
        <div className="a-actions">
          {can("template.draft") ? (
            <Button variant="secondary" size="sm" onClick={() => onAction({ kind: "draft", t })}>{draft ? "Sửa bản nháp" : "Soạn bản nháp"}</Button>
          ) : null}
          {draft && can("template.publish") ? (
            ownDraft ? (
              <DisabledAction label="Phát hành" reason="Người soạn bản nháp không phát hành được bản nháp đó." variant="primary" />
            ) : (
              <Button size="sm" onClick={() => onAction({ kind: "publish", t })}>Phát hành bản nháp</Button>
            )
          ) : null}
        </div>
        {draft && t.group === "notify" ? (
          <>
            <p className="lb">Xem thử bản nháp v{draft.versionNo}</p>
            <TemplatePreview templateCode={t.code} draftId={draft.id} placeholders={draft.placeholders} initialSample={draft.sampleData} />
          </>
        ) : null}
      </div>
    </Panel>
  );
}

function RejectReasons() {
  const q = useQuery({ queryKey: ["admin", "reject-reasons", "all"], queryFn: () => unwrap(api.transaction.GET("/admin/reject-reasons", { params: { query: { page: 1, page_size: 100 } } })) });
  return (
    <Panel title="Danh mục lý do từ chối chuẩn và căn cứ đi kèm" id="ft-reasons">
      <div className="a-pad">
        <QueryBlock query={q} blockName="Danh mục lý do từ chối" isEmpty={(d) => (d.data ?? []).length === 0} empty={{ title: "Chưa có lý do từ chối chuẩn", reason: "Cán bộ không từ chối được khi danh mục trống." }}>
          {(d) => (
            <ul className="a-list">
              {(d.data ?? []).map((r) => (
                <li key={r.code}>
                  <p>{r.name}{r.is_active ? "" : " (ngừng dùng)"}</p>
                  <p className="a-sub">{r.legal_basis}</p>
                </li>
              ))}
            </ul>
          )}
        </QueryBlock>
      </div>
    </Panel>
  );
}

/** A-15 Biểu mẫu và mẫu thông báo — theo FormTemplates.dc.html. Soạn nháp và phát hành là hai bước của hai người. */
export function FormTemplatesPage() {
  const { docs, notify } = useTemplates();
  const [tab, setTab] = useState<TabKey>("all");
  const [open, setOpen] = useState<{ group: string; code: string } | null>(null);
  const [dialog, setDialog] = useState<Dialog | null>(null);
  const [flash, setFlash] = useState<string | null>(null);
  const forms = (docs.data?.data ?? []).map(fromDocTemplate).filter((t) => matchTab(t, tab));
  const notices = (notify.data?.data ?? []).map(fromNotifyTemplate).filter((t) => matchTab(t, tab));
  const all = [...(docs.data?.data ?? []).map(fromDocTemplate), ...(notify.data?.data ?? []).map(fromNotifyTemplate)];
  const selected = open ? all.find((t) => t.group === open.group && t.code === open.code) : undefined;
  const close = () => setDialog(null);
  const done = (m: string) => {
    setDialog(null);
    setFlash(m);
  };
  return (
    <>
      <PageBar
        lead={<p className="a-sub">Mã mẫu đang hiển thị là mã nội bộ của sàn, không phải số hiệu biểu mẫu do cơ quan ban hành.</p>}
        actions={<DisabledAction label="Thêm mẫu mới" reason="Danh mục biểu mẫu bắt buộc của Sở chưa được cung cấp." />}
      />
      <Flash text={flash} onClose={() => setFlash(null)} />
      <div className="cd a-block a-block__head--tabs">
        <Tabs items={TABS} value={tab} onChange={setTab} label="Nhóm mẫu" idPrefix="ft" />
      </div>
      <div className="a-cases" id="ft-panel" role="tabpanel" aria-labelledby={`ft-tab-${tab}`}>
        <div className="a-stack">
          {tab !== "notify" ? (
            <QueryBlock query={docs} blockName="Biểu mẫu hành chính" forbiddenWhat="xem biểu mẫu">
              {() => (
                <TemplateTable
                  title="Biểu mẫu hành chính"
                  rows={forms}
                  onOpen={(t) => setOpen({ group: t.group, code: t.code })}
                  note="Số hiệu văn bản ban hành: chờ Sở cung cấp. Sàn không phải một bên trong hợp đồng; mẫu tham khảo chỉ để công dân tải về dùng, không bắt buộc và không được coi là văn bản do cơ quan ban hành."
                />
              )}
            </QueryBlock>
          ) : null}
          {tab !== "form" ? (
            <QueryBlock query={notify} blockName="Mẫu thông báo gửi công dân" forbiddenWhat="xem mẫu thông báo">
              {() => (
                <TemplateTable
                  title="Mẫu thông báo gửi công dân"
                  rows={notices}
                  onOpen={(t) => setOpen({ group: t.group, code: t.code })}
                  note="Mẫu từ chối hồ sơ và mẫu trả lại hồ sơ tách riêng: từ chối về nội dung thì công dân được khiếu nại, còn trả lại vì quá hạn bổ sung thì nộp hồ sơ mới."
                />
              )}
            </QueryBlock>
          ) : null}
          {selected ? <Detail t={selected} onAction={setDialog} /> : null}
          <RejectReasons />
        </div>
        <aside className="a-cases__side">
          <Panel title="Mẫu lưu theo phiên bản" id="ft-versions" mock={false}>
            <ul className="a-list a-pad a-hint">
              <li>Sửa mẫu không ghi đè bản cũ. Hệ thống tạo phiên bản mới và đặt ngày hiệu lực.</li>
              <li>Mỗi văn bản đã gửi lưu mã mẫu và số phiên bản đã dùng, kèm toàn văn sau khi điền biến.</li>
              <li>Khi công dân khiếu nại, cán bộ mở đúng bản đã gửi, không phải bản mẫu hiện tại.</li>
              <li>Thao tác sửa mẫu vào nhật ký kiểm toán kèm nội dung trước và sau.</li>
            </ul>
          </Panel>
          <Panel title="Kênh gửi" id="ft-channels">
            <div className="a-pad a-stack">
              <ul className="a-list">
                {channelCounts(notify.data?.data ?? []).map((c) => (
                  <li key={c.channel} className="a-row-between">
                    <span>{CHANNEL_LABEL[c.channel] ?? c.channel}</span>
                    <span className="tn">{formatInt(c.count)} mẫu</span>
                  </li>
                ))}
              </ul>
              <p className="a-hint">Thông báo trong ứng dụng là kênh bắt buộc và luôn lưu. Tin nhắn và thư điện tử chỉ là kênh nhắc, không chứa nội dung giấy tờ và không chứa số định danh.</p>
            </div>
          </Panel>
          <Panel title="Chưa có danh mục của Sở" id="ft-pending" aside={<Badge tone="w">Chờ Sở</Badge>} mock={false}>
            <p className="a-pad a-hint">
              Danh mục biểu mẫu hành chính bắt buộc kèm số hiệu văn bản ban hành chưa được cung cấp. Tên mẫu đang hiển thị theo nội dung nghiệp vụ; mã mẫu là
              mã nội bộ của sàn, không phải số hiệu biểu mẫu.
            </p>
          </Panel>
        </aside>
      </div>
      {dialog?.kind === "draft" ? <TemplateDraftDialog t={dialog.t} base={currentVersion(dialog.t)} onClose={close} onDone={done} /> : null}
      {dialog?.kind === "publish" ? <TemplatePublishDialog t={dialog.t} onClose={close} onDone={done} /> : null}
      {dialog?.kind === "withdraw" ? <TemplateWithdrawDialog t={dialog.t} v={dialog.v} onClose={close} onDone={done} /> : null}
    </>
  );
}

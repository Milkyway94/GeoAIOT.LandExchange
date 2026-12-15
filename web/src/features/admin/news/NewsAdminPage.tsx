"use client";

import { useQuery } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button, DataTable } from "@/design";
import { useOfficer } from "@/layout/useOfficer";
import { formatDate, formatDateTime, formatInt } from "@/lib/format";
import { Flash } from "../common/FormDialog";
import { useCan } from "../common/useCan";
import { DisabledAction, PageBar, Panel, StatRow } from "../common/ui";
import { DraftDialog, PublishDialog, WithdrawDialog } from "./NewsDialogs";
import { countNews, isOwnDraft, NEWS_CATEGORY_LABEL, NEWS_STATUS_VIEW, pinNote, type NewsCategory, type NewsItem, type NewsStatus } from "./newsModel";

type Dialog = { kind: "draft"; item?: NewsItem } | { kind: "publish"; item: NewsItem } | { kind: "withdraw"; item: NewsItem };

function Detail({ item, onAction }: { item: NewsItem; onAction: (d: Dialog) => void }) {
  const can = useCan();
  const me = useOfficer().data?.id;
  const own = isOwnDraft(item, me);
  const st = item.status ?? "draft";
  return (
    <Panel title={item.title ?? "Tin"} id="nw-detail" aside={<Badge tone={NEWS_STATUS_VIEW[st].tone}>{NEWS_STATUS_VIEW[st].label}</Badge>}>
      <div className="a-pad a-stack">
        <p className="a-sub">
          {item.category ? NEWS_CATEGORY_LABEL[item.category] : "—"} · Người viết {item.drafted_by?.full_name ?? "—"}
          {item.published_by ? ` · Người duyệt và phát hành ${item.published_by.full_name}` : ""}
          {item.published_at ? ` · ${formatDateTime(item.published_at)}` : ""}
        </p>
        {pinNote(item) ? <p className="a-sub">{pinNote(item)}</p> : null}
        <p>{item.summary}</p>
        {item.body ? <p className="a-preview__body">{item.body}</p> : null}
        {st === "withdrawn" ? (
          <p className="a-warn" role="note">
            Đã thu hồi ngày {formatDate(item.withdrawn_at)} bởi {item.withdrawn_by?.full_name ?? "—"}. Lý do: {item.withdraw_reason ?? "—"}
          </p>
        ) : null}
        {item.version_history?.length ? (
          <ul className="a-list a-sub" aria-label="Lịch sử phiên bản">
            {item.version_history.map((v) => (
              <li key={v.version_no}>
                Phiên bản {v.version_no}: phát hành {formatDateTime(v.published_at)}
                {v.withdrawn_at ? `, thu hồi ${formatDateTime(v.withdrawn_at)}` : ""}
              </li>
            ))}
          </ul>
        ) : null}
        <div className="a-actions">
          {st === "draft" && can("news.draft") ? (
            <Button variant="secondary" size="sm" onClick={() => onAction({ kind: "draft", item })}>Sửa bản nháp</Button>
          ) : null}
          {st === "draft" && can("news.publish") ? (
            own ? (
              <DisabledAction label="Duyệt và phát hành" reason="Người viết không phát hành được tin của chính mình." variant="primary" />
            ) : (
              <Button size="sm" onClick={() => onAction({ kind: "publish", item })}>Duyệt và phát hành</Button>
            )
          ) : null}
          {st === "published" && can("news.draft") ? (
            <Button variant="secondary" size="sm" onClick={() => onAction({ kind: "draft", item })}>Tạo bản nháp phiên bản mới</Button>
          ) : null}
          {st === "published" && can("news.publish") ? (
            <Button variant="secondary" size="sm" className="btn--danger" onClick={() => onAction({ kind: "withdraw", item })}>Thu hồi</Button>
          ) : null}
          {st === "draft" ? <DisabledAction label="Xoá bản nháp" reason="Chưa có endpoint xoá bản nháp (CẦN CHỐT, docs/07 mục 3 việc số 7)." /> : null}
        </div>
      </div>
    </Panel>
  );
}

function SidePanels() {
  return (
    <aside className="a-cases__side">
      <Panel title="Quy trình phát hành tin" id="nw-flow" mock={false}>
        <ol className="a-list a-pad a-hint">
          <li><strong>Nháp.</strong> Người viết soạn nội dung, chọn loại tin.</li>
          <li><strong>Duyệt và phát hành.</strong> Lãnh đạo đơn vị khác người viết phát hành; lần phát hành đó là bước duyệt. Tin lên cổng công dân ngay.</li>
          <li><strong>Đã thu hồi.</strong> Tin không còn đúng thì thu hồi kèm lý do; đường dẫn cũ vẫn mở được.</li>
          <li className="a-sub">Trạng thái “Chờ duyệt” riêng chưa có trong hệ thống — CẦN CHỐT: CC-225.</li>
        </ol>
      </Panel>
      <Panel title="Tin đã phát hành thì không xoá" id="nw-nodelete" mock={false}>
        <p className="a-pad a-hint">
          Tin đã phát hành là thông báo chính thức của cơ quan nhà nước. Công dân có thể đã đọc, đã lưu, đã dẫn lại trong hồ sơ hoặc đơn khiếu nại. Chỉ có
          thu hồi, và thu hồi bắt buộc chọn lý do. Người đã đăng ký nhận thông báo được gửi tin thu hồi.
        </p>
      </Panel>
      <Panel title="Vai trò và quyền" id="nw-roles" mock={false}>
        <ul className="a-list a-pad a-hint">
          <li>Lãnh đạo đơn vị: soạn, duyệt và phát hành, thu hồi tin.</li>
          <li>Quản trị hệ thống: soạn bản nháp, không phát hành.</li>
          <li>Người viết không phát hành được tin của chính mình; hệ thống chặn ở tầng quyền, không chỉ ẩn nút.</li>
        </ul>
      </Panel>
      <Panel title="Ghi nhật ký" id="nw-audit" mock={false}>
        <p className="a-pad a-hint">Tạo, sửa, phát hành và thu hồi đều ghi vào nhật ký kiểm toán kèm người soạn, người phát hành, thời điểm và nội dung trước sau.</p>
      </Panel>
    </aside>
  );
}

/** A-21 Quản lý tin tức và thông báo — theo NewsAdmin.dc.html. */
export function NewsAdminPage() {
  const can = useCan();
  const q = useQuery({ queryKey: ["admin", "news"], queryFn: () => unwrap(api.notification.GET("/admin/news", { params: { query: { page: 1, page_size: 100 } } })) });
  const [cat, setCat] = useState<"" | NewsCategory>("");
  const [status, setStatus] = useState<"" | NewsStatus>("");
  const [author, setAuthor] = useState("");
  const [openId, setOpenId] = useState<string | null>(null);
  const [dialog, setDialog] = useState<Dialog | null>(null);
  const [flash, setFlash] = useState<string | null>(null);
  const close = () => setDialog(null);
  const done = (m: string) => {
    setDialog(null);
    setFlash(m);
  };
  return (
    <>
      <PageBar
        lead={<p className="a-sub">Tin của cơ quan là thông báo chính thức: người viết không tự phát hành.</p>}
        actions={
          <>
            <Button variant="secondary" size="sm" onClick={() => setStatus("withdrawn")}>Lịch sử thu hồi</Button>
            <DisabledAction label="Danh mục loại tin" reason="Chưa có endpoint danh mục loại tin (CẦN CHỐT, docs/07 mục 3 việc số 7)." />
            {can("news.draft") ? <Button size="sm" onClick={() => setDialog({ kind: "draft" })}>Viết tin mới</Button> : null}
          </>
        }
      />
      <Flash text={flash} onClose={() => setFlash(null)} />
      <QueryBlock query={q} blockName="Danh sách tin" forbiddenWhat="quản lý tin tức">
        {(d) => {
          const all = d.data ?? [];
          const c = countNews(all);
          const authors = [...new Set(all.map((i) => i.drafted_by?.full_name).filter((x): x is string => Boolean(x)))];
          const rows = all
            .filter((i) => (!cat || i.category === cat) && (!status || i.status === status) && (!author || i.drafted_by?.full_name === author))
            .sort((a, b) => (b.published_at ?? "").localeCompare(a.published_at ?? ""));
          const open = all.find((i) => i.id === openId);
          return (
            <>
              <StatRow
                label="Số liệu tin tức"
                items={[
                  { label: "Tin đã phát hành", value: formatInt(c.published) },
                  { label: "Bản nháp", value: formatInt(c.drafts) },
                  { label: "Chờ duyệt", value: "—", note: "Chưa có trạng thái chờ duyệt (CC-225)" },
                  { label: "Lượt xem 30 ngày", value: "—", note: "Chưa có nguồn số liệu" },
                ]}
              />
              <div className="a-cases">
                <div className="a-stack">
                  <Panel title={`Danh sách tin — ${formatInt(rows.length)} trên ${formatInt(d.meta?.total_items ?? all.length)}`} id="nw-list">
                    <div className="a-filters">
                      <select className="field__control" aria-label="Lọc theo loại tin" value={cat} onChange={(e) => setCat(e.target.value as "" | NewsCategory)}>
                        <option value="">Tất cả loại tin</option>
                        {(Object.keys(NEWS_CATEGORY_LABEL) as NewsCategory[]).map((k) => (
                          <option key={k} value={k}>{NEWS_CATEGORY_LABEL[k]}</option>
                        ))}
                      </select>
                      <select className="field__control" aria-label="Lọc theo trạng thái" value={status} onChange={(e) => setStatus(e.target.value as "" | NewsStatus)}>
                        <option value="">Tất cả trạng thái</option>
                        {(Object.keys(NEWS_STATUS_VIEW) as NewsStatus[]).map((k) => (
                          <option key={k} value={k}>{NEWS_STATUS_VIEW[k].label}</option>
                        ))}
                      </select>
                      <select className="field__control" aria-label="Lọc theo người viết" value={author} onChange={(e) => setAuthor(e.target.value)}>
                        <option value="">Tất cả người viết</option>
                        {authors.map((a) => (
                          <option key={a} value={a}>{a}</option>
                        ))}
                      </select>
                    </div>
                    <DataTable
                      caption="Danh sách tin"
                      rows={rows}
                      rowKey={(i) => i.id ?? i.slug ?? ""}
                      unitLabel="tin"
                      empty={{ title: "Không có tin nào khớp bộ lọc", reason: "Đổi loại tin, trạng thái hoặc người viết." }}
                      columns={[
                        { key: "t", header: "Tiêu đề", render: (i) => i.title },
                        { key: "c", header: "Loại", render: (i) => (i.category ? NEWS_CATEGORY_LABEL[i.category] : "—") },
                        { key: "s", header: "Trạng thái", render: (i) => <Badge tone={NEWS_STATUS_VIEW[i.status ?? "draft"].tone}>{NEWS_STATUS_VIEW[i.status ?? "draft"].label}</Badge> },
                        { key: "w", header: "Người viết", render: (i) => i.drafted_by?.full_name ?? "—" },
                        { key: "a", header: "Người duyệt", render: (i) => i.published_by?.full_name ?? "—" },
                        { key: "d", header: "Ngày phát hành", render: (i) => <span className="tn">{formatDate(i.published_at)}</span> },
                        {
                          key: "o",
                          header: "Thao tác",
                          render: (i) => (
                            <Button variant="secondary" size="sm" onClick={() => setOpenId(i.id ?? null)} aria-label={`Mở tin ${i.title ?? ""}`}>
                              Mở
                            </Button>
                          ),
                        },
                      ]}
                    />
                  </Panel>
                  {open ? <Detail item={open} onAction={setDialog} /> : null}
                </div>
                <SidePanels />
              </div>
            </>
          );
        }}
      </QueryBlock>
      {dialog?.kind === "draft" ? <DraftDialog item={dialog.item} onClose={close} onDone={done} /> : null}
      {dialog?.kind === "publish" ? <PublishDialog item={dialog.item} onClose={close} onDone={done} /> : null}
      {dialog?.kind === "withdraw" ? <WithdrawDialog item={dialog.item} onClose={close} onDone={done} /> : null}
    </>
  );
}

"use client";

import { useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { FormDialog, ReasonField, requireText } from "../common/FormDialog";
import { NEWS_CATEGORY_LABEL, WITHDRAW_REASONS, draftPinDefault, type NewsCategory, type NewsItem } from "./newsModel";

const KEY = ["admin", "news"] as const;

interface DoneProps {
  onClose: () => void;
  onDone: (m: string) => void;
}

/** Viết tin mới hoặc sửa bản nháp: chỉ lưu nháp, không có nút gộp lưu và phát hành. */
export function DraftDialog({ item, onClose, onDone }: DoneProps & { item?: NewsItem }) {
  const qc = useQueryClient();
  const [category, setCategory] = useState<NewsCategory>(item?.category ?? "announcement");
  const [title, setTitle] = useState(item?.title ?? "");
  const [summary, setSummary] = useState(item?.summary ?? "");
  const [body, setBody] = useState(item?.body ?? "");
  const [pinned, setPinned] = useState(() => draftPinDefault(item));
  const editing = Boolean(item?.id && item.status === "draft");
  return (
    <FormDialog
      title={editing ? "Sửa bản nháp" : item ? "Tạo bản nháp phiên bản mới" : "Viết tin mới"}
      lead={
        <p>
          Tin lưu ở dạng nháp. Phát hành là bước riêng do lãnh đạo đơn vị khác người soạn thực hiện.
          {item && !editing ? " Tin đã phát hành không sửa trực tiếp: bản nháp này là phiên bản mới, bản cũ giữ trong lịch sử." : ""}
        </p>
      }
      submitLabel="Lưu bản nháp"
      onClose={onClose}
      validate={() => requireText(title, "Tiêu đề", 5) ?? requireText(summary, "Tóm tắt") ?? requireText(body, "Nội dung")}
      onSubmit={() => {
        const payload = { category, title: title.trim(), summary: summary.trim(), body: body.trim(), is_pinned: pinned };
        if (editing && item?.id) {
          return unwrap(api.notification.PATCH("/admin/news/drafts/{id}", { params: { path: { id: item.id }, header: { "If-Match": String(item.version ?? "") } }, body: payload }));
        }
        return unwrap(api.notification.POST("/admin/news/drafts", { body: { ...payload, article_id: item?.id ?? null } }));
      }}
      onDone={() => {
        void qc.invalidateQueries({ queryKey: KEY });
        onDone(`Đã lưu bản nháp “${title.trim()}”.`);
      }}
    >
      <label className="field">
        <span className="field__label">Loại tin <span className="field__req">(bắt buộc)</span></span>
        <select className="field__control" value={category} onChange={(e) => setCategory(e.target.value as NewsCategory)}>
          {(Object.keys(NEWS_CATEGORY_LABEL) as NewsCategory[]).map((c) => (
            <option key={c} value={c}>{NEWS_CATEGORY_LABEL[c]}</option>
          ))}
        </select>
      </label>
      <label className="field">
        <span className="field__label">Tiêu đề <span className="field__req">(bắt buộc)</span></span>
        <input className="field__control" value={title} onChange={(e) => setTitle(e.target.value)} />
      </label>
      <ReasonField label="Tóm tắt" value={summary} onChange={setSummary} rows={2} />
      <ReasonField label="Nội dung" value={body} onChange={setBody} rows={6} hint="Văn bản thuần; định dạng nội dung còn CẦN CHỐT: CC-134." />
      <label className="a-filter-check">
        <input type="checkbox" checked={pinned} onChange={(e) => setPinned(e.target.checked)} />
        <span>Ghim lên đầu trang tin khi phát hành</span>
      </label>
    </FormDialog>
  );
}

/** Phát hành bản nháp của người khác (là bước duyệt, QT-NW10). Ghi nhật ký với cả người soạn và người phát hành. */
export function PublishDialog({ item, onClose, onDone }: DoneProps & { item: NewsItem }) {
  const qc = useQueryClient();
  const [note, setNote] = useState("");
  return (
    <FormDialog
      title={`Phát hành “${item.title ?? ""}”`}
      lead={
        <p>
          Người soạn: {item.drafted_by?.full_name ?? "—"}. Tin lên cổng công dân ngay sau khi phát hành, kèm đơn vị và ngày phát hành. Tin đã phát hành
          không xoá được, chỉ thu hồi.
        </p>
      }
      submitLabel="Duyệt và phát hành"
      onClose={onClose}
      onSubmit={() =>
        unwrap(api.notification.POST("/admin/news/drafts/{id}/publish", { params: { path: { id: item.id ?? "" } }, body: { publish_note: note.trim() || null } }))
      }
      onDone={() => {
        void qc.invalidateQueries({ queryKey: KEY });
        onDone(`Đã phát hành “${item.title ?? ""}”.`);
      }}
    >
      <div className="field">
        <label className="field__label" htmlFor="nw-pub-note">Ý kiến của người duyệt</label>
        <textarea id="nw-pub-note" className="field__control a-textarea" rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
      </div>
    </FormDialog>
  );
}

/** Thu hồi tin đã phát hành: bắt buộc chọn lý do; đường dẫn cũ vẫn mở, hiện dải đã thu hồi. */
export function WithdrawDialog({ item, onClose, onDone }: DoneProps & { item: NewsItem }) {
  const qc = useQueryClient();
  const [reason, setReason] = useState("");
  const [detail, setDetail] = useState("");
  return (
    <FormDialog
      title={`Thu hồi “${item.title ?? ""}”`}
      lead={<p>Tin biến khỏi danh sách trên cổng công dân; đường dẫn cũ vẫn mở được và hiện rõ ngày, lý do và người quyết định thu hồi.</p>}
      submitLabel="Thu hồi tin"
      danger
      onClose={onClose}
      validate={() => (reason ? null : "Chọn lý do thu hồi từ danh mục.")}
      onSubmit={() =>
        unwrap(
          api.notification.POST("/admin/news/{id}/withdraw", {
            params: { path: { id: item.id ?? "" } },
            body: { reason: detail.trim() ? `${reason}. ${detail.trim()}` : reason, reason_code: null },
          }),
        )
      }
      onDone={() => {
        void qc.invalidateQueries({ queryKey: KEY });
        onDone(`Đã thu hồi “${item.title ?? ""}”.`);
      }}
    >
      <fieldset className="a-checks">
        <legend className="field__label">Lý do thu hồi <span className="field__req">(bắt buộc)</span></legend>
        {WITHDRAW_REASONS.map((r) => (
          <label key={r} className="a-check">
            <input type="radio" name="nw-reason" checked={reason === r} onChange={() => setReason(r)} />
            {r}
          </label>
        ))}
      </fieldset>
      <div className="field">
        <label className="field__label" htmlFor="nw-wd-detail">Số và ngày văn bản yêu cầu, hoặc ghi chú</label>
        <input id="nw-wd-detail" className="field__control" value={detail} onChange={(e) => setDetail(e.target.value)} />
      </div>
    </FormDialog>
  );
}

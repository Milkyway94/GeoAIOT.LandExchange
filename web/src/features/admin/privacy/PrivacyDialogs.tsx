"use client";

import { useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { ApiError, unwrap } from "@/api/errors";
import { useOfficer } from "@/layout/useOfficer";
import { FormDialog, ReasonField, requireText } from "../common/FormDialog";
import { useCan } from "../common/useCan";
import { ILIS_BASIS, ILIS_GROUP, scopeError, scopeResponseText, type PrivacyRequest, type ScopeDecision } from "./privacyModel";

export const PRIVACY_KEY = ["admin", "privacy-requests"] as const;

interface DoneProps {
  onClose: () => void;
  onDone: (m: string) => void;
}

const ISSUE_TEXT: Readonly<Record<string, string>> = {
  already_closed: "Yêu cầu đã đóng; tải lại để xem kết quả.",
  refuse_only_deletion: "Chỉ từ chối được yêu cầu xoá.",
};

/** PRIVACY_REQUEST_INVALID_TRANSITION (422): hiện lý do theo details[].issue (QT-PR12). */
export function privacyErrorText(e: unknown): string | null {
  if (!(e instanceof ApiError) || e.code !== "PRIVACY_REQUEST_INVALID_TRANSITION") return null;
  const issue = e.details[0]?.issue;
  return (issue && ISSUE_TEXT[issue]) || "Yêu cầu về dữ liệu cá nhân không thực hiện được ở trạng thái hiện tại.";
}

/** Phân công xử lý: lãnh đạo chọn cán bộ; cán bộ xác thực tự nhận yêu cầu chưa ai xử lý. */
export function AssignDialog({ r, onClose, onDone }: DoneProps & { r: PrivacyRequest }) {
  const qc = useQueryClient();
  const can = useCan();
  const me = useOfficer().data;
  const users = useQuery({
    queryKey: ["admin", "users", "privacy-assignable"],
    queryFn: () => unwrap(api.identity.GET("/admin/users", { params: { query: { page: 1, page_size: 100 } } })),
    enabled: can("user.list"),
  });
  const options = (users.data?.data ?? []).filter((u) => (u.roles ?? []).some((x) => x === "verification_officer" || x === "unit_leader"));
  const [who, setWho] = useState(can("user.list") ? "" : me?.id ?? "");
  const [note, setNote] = useState("");
  return (
    <FormDialog
      title={`Phân công xử lý ${r.request_code ?? ""}`}
      lead={<p>Cán bộ xác thực chỉ thấy yêu cầu được giao cho mình. Hạn trả lời không đổi khi phân công.</p>}
      submitLabel="Phân công"
      onClose={onClose}
      validate={() => (who ? null : "Chọn cán bộ xử lý.")}
      onSubmit={() => unwrap(api.identity.POST("/admin/privacy-requests/{id}/assign", { params: { path: { id: r.id ?? "" } }, body: { assigned_officer_id: who, note: note.trim() || null } }))}
      describeError={privacyErrorText}
      onDone={() => {
        void qc.invalidateQueries({ queryKey: PRIVACY_KEY });
        onDone(`Đã phân công xử lý yêu cầu ${r.request_code ?? ""}.`);
      }}
    >
      {can("user.list") ? (
        <label className="field">
          <span className="field__label">Cán bộ xử lý <span className="field__req">(bắt buộc)</span></span>
          <select className="field__control" value={who} onChange={(e) => setWho(e.target.value)}>
            <option value="">Chọn cán bộ</option>
            {options.map((u) => (
              <option key={u.id} value={u.id}>{u.full_name}</option>
            ))}
          </select>
        </label>
      ) : (
        <p>Nhận xử lý yêu cầu này: {me?.full_name ?? "—"}.</p>
      )}
      <div className="field">
        <label className="field__label" htmlFor="pv-assign-note">Ghi chú</label>
        <textarea id="pv-assign-note" className="field__control a-textarea" rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
      </div>
    </FormDialog>
  );
}

/**
 * Trả lời yêu cầu. Với yêu cầu xoá: tách từng nhóm dữ liệu (theo danh mục thời hạn lưu ở A-18) thành xoá được hoặc không
 * xoá được kèm căn cứ trước khi gửi (BR-028); nhóm hồ sơ địa chính iLIS luôn ngoài thẩm quyền.
 */
export function RespondDialog({ r, groups, onClose, onDone }: DoneProps & { r: PrivacyRequest; groups: readonly { name: string; basis: string }[] }) {
  const qc = useQueryClient();
  const deletion = r.request_type === "deletion";
  const [decisions, setDecisions] = useState<ScopeDecision[]>(() => [
    ...groups.map((g) => ({ group: g.name, erasable: null, basis: g.basis })),
    { group: ILIS_GROUP, erasable: false, basis: ILIS_BASIS },
  ]);
  const [text, setText] = useState("");
  const set = (i: number, patch: Partial<ScopeDecision>) => setDecisions((prev) => prev.map((d, k) => (k === i ? { ...d, ...patch } : d)));
  return (
    <FormDialog
      title={`Trả lời yêu cầu ${r.request_code ?? ""}`}
      lead={
        <p>
          Văn bản trả lời dùng mẫu thông báo kết quả xử lý yêu cầu của chủ thể dữ liệu. Quyết định này được ghi nhật ký kiểm toán và ghi mốc ngay lên sổ cái.
        </p>
      }
      submitLabel="Gửi trả lời"
      onClose={onClose}
      validate={() => (deletion ? scopeError(decisions) : null) ?? (deletion ? null : requireText(text, "Nội dung trả lời", 10))}
      onSubmit={() =>
        unwrap(
          api.identity.POST("/admin/privacy-requests/{id}/respond", {
            params: { path: { id: r.id ?? "" } },
            body: { response_text: deletion ? scopeResponseText(decisions, text) : text.trim() },
          }),
        )
      }
      describeError={privacyErrorText}
      onDone={() => {
        void qc.invalidateQueries({ queryKey: PRIVACY_KEY });
        onDone(`Đã gửi trả lời yêu cầu ${r.request_code ?? ""}. Ghi mốc sổ cái: đang chờ ghi mốc.`);
      }}
    >
      {deletion ? (
        <fieldset className="a-checks">
          <legend className="field__label">Phạm vi xoá theo từng nhóm dữ liệu <span className="field__req">(bắt buộc)</span></legend>
          {decisions.map((d, i) => (
            <div key={d.group} className="a-scope">
              <p className="a-setting__name">{d.group}</p>
              <label className="a-check">
                <input type="radio" name={`pv-scope-${i}`} checked={d.erasable === true} disabled={d.group === ILIS_GROUP} onChange={() => set(i, { erasable: true })} />
                Xoá được
              </label>
              <label className="a-check">
                <input type="radio" name={`pv-scope-${i}`} checked={d.erasable === false} onChange={() => set(i, { erasable: false })} />
                Không xoá được
              </label>
              <input className="field__control" aria-label={`Căn cứ — ${d.group}`} value={d.basis} onChange={(e) => set(i, { basis: e.target.value })} />
            </div>
          ))}
        </fieldset>
      ) : null}
      <ReasonField label={deletion ? "Ghi chú thêm" : "Nội dung trả lời"} value={text} onChange={setText} rows={4} />
    </FormDialog>
  );
}

/** Từ chối yêu cầu xoá vì thuộc diện lưu trữ nhà nước (privacy.request.refuse, chỉ unit_leader). Căn cứ nhập nguyên văn: CẦN CHỐT CC-223. */
export function RefuseDialog({ r, onClose, onDone }: DoneProps & { r: PrivacyRequest }) {
  const qc = useQueryClient();
  const [basis, setBasis] = useState("");
  const [text, setText] = useState("");
  return (
    <FormDialog
      title={`Từ chối yêu cầu xoá ${r.request_code ?? ""}`}
      lead={<p>Chỉ dùng khi dữ liệu thuộc diện lưu trữ nhà nước. Quyết định được ghi nhật ký kiểm toán kèm người quyết định và ghi mốc ngay lên sổ cái.</p>}
      submitLabel="Từ chối có căn cứ"
      danger
      onClose={onClose}
      validate={() => requireText(basis, "Căn cứ pháp lý", 10) ?? requireText(text, "Nội dung trả lời", 10)}
      onSubmit={() =>
        unwrap(
          api.identity.POST("/admin/privacy-requests/{id}/refuse", {
            params: { path: { id: r.id ?? "" } },
            body: { refusal_legal_basis: basis.trim(), response_text: text.trim() },
          }),
        )
      }
      describeError={privacyErrorText}
      onDone={() => {
        void qc.invalidateQueries({ queryKey: PRIVACY_KEY });
        onDone(`Đã từ chối yêu cầu ${r.request_code ?? ""} kèm căn cứ. Ghi mốc sổ cái: đang chờ ghi mốc.`);
      }}
    >
      <ReasonField label="Căn cứ pháp lý" value={basis} onChange={setBasis} rows={2} hint="Danh mục căn cứ theo mẫu chưa có (CẦN CHỐT: CC-223); nhập nguyên văn." />
      <ReasonField label="Nội dung trả lời" value={text} onChange={setText} rows={4} />
    </FormDialog>
  );
}

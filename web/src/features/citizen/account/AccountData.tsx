"use client";

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { Badge, Button } from "@/design";
import { formatDate, formatDateTime } from "@/lib/format";
import { CitizenBlock } from "../shared/CitizenBlock";
import { PRIVACY_STATUS_VIEW, PRIVACY_TYPE_LABEL, canWithdrawConsent, privacyDueView } from "./accountView";

const PRIVACY_KEY = ["me-privacy-requests"] as const;
const CONSENT_KEY = ["me-consents"] as const;

function PrivacyRequests() {
  const q = useQuery({ queryKey: PRIVACY_KEY, queryFn: () => unwrap(api.identity.GET("/me/privacy-requests")) });
  const now = new Date();
  return (
    <CitizenBlock
      query={q}
      blockName="Yêu cầu về dữ liệu cá nhân"
      forbiddenWhat="xem yêu cầu về dữ liệu"
      isEmpty={(d) => (d.data ?? []).length === 0}
      empty={{ title: "Chưa có yêu cầu nào", reason: "Yêu cầu tải bản sao hoặc xoá dữ liệu bạn gửi sẽ hiện ở đây kèm hạn trả lời." }}
    >
      {(d) => (
        <div className="table-wrap">
          <table className="table">
            <caption className="sr-only">Yêu cầu về dữ liệu cá nhân</caption>
            <thead>
              <tr>
                <th scope="col">Mã yêu cầu</th>
                <th scope="col">Loại</th>
                <th scope="col">Tiếp nhận</th>
                <th scope="col">Hạn trả lời</th>
                <th scope="col">Trạng thái</th>
              </tr>
            </thead>
            <tbody>
              {(d.data ?? []).map((r) => {
                const due = privacyDueView(r, now);
                const st = r.status ? PRIVACY_STATUS_VIEW[r.status] : null;
                return (
                  <tr key={r.id}>
                    <td className="mono">{r.request_code}</td>
                    <td>{r.request_type ? PRIVACY_TYPE_LABEL[r.request_type] : "—"}</td>
                    <td className="tn">{formatDateTime(r.received_at)}</td>
                    <td className="tn">
                      {formatDateTime(r.due_at)}
                      {due ? <span className={due.overdue ? "ac-due ac-due--over" : "ac-due"}> · {due.text}</span> : null}
                    </td>
                    <td>{st ? <Badge tone={st.tone}>{st.label}</Badge> : "—"}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}
    </CitizenBlock>
  );
}

function Consents() {
  const client = useQueryClient();
  const q = useQuery({ queryKey: CONSENT_KEY, queryFn: () => unwrap(api.identity.GET("/me/consents")) });
  const withdraw = useMutation({
    mutationFn: (purpose: string) =>
      unwrap(api.identity.DELETE("/me/consents/{purpose}", { params: { path: { purpose: purpose as never } } })),
    onSuccess: () => void client.invalidateQueries({ queryKey: CONSENT_KEY }),
  });
  return (
    <CitizenBlock
      query={q}
      blockName="Đồng ý xử lý dữ liệu"
      forbiddenWhat="xem các đồng ý"
      isEmpty={(d) => (d.data ?? []).length === 0}
      empty={{ title: "Chưa có đồng ý nào được ghi nhận", reason: "Đồng ý được ghi khi bạn hoàn thiện hồ sơ lần đầu." }}
    >
      {(d) => (
        <ul className="ac-consents">
          {(d.data ?? []).map((c) => (
            <li key={c.id} className="ac-consent">
              <div>
                <strong>{c.purpose_text ?? c.purpose}</strong>
                <span className="cc-muted">
                  {" "}
                  · {c.status === "granted" ? `Đồng ý từ ${formatDate(c.granted_at)}` : `Đã rút ngày ${formatDate(c.withdrawn_at)}`}
                  {c.policy_version ? ` · chính sách ${c.policy_version}` : ""}
                </span>
              </div>
              {c.status === "granted" && canWithdrawConsent(c.purpose, c.is_mandatory) ? (
                <Button variant="secondary" size="sm" onClick={() => withdraw.mutate(c.purpose)} disabled={withdraw.isPending}>
                  Rút lại đồng ý
                </Button>
              ) : c.status === "granted" ? (
                <span className="cc-muted">Bắt buộc để giải quyết hồ sơ, không rút được</span>
              ) : null}
            </li>
          ))}
          {withdraw.isError ? (
            <li className="field__error" role="alert">
              {errorMessage(withdraw.error)}
            </li>
          ) : null}
        </ul>
      )}
    </CitizenBlock>
  );
}

const DELETION_SCOPE = "notification_contact";

function DataRequests() {
  const client = useQueryClient();
  const [confirmDelete, setConfirmDelete] = useState(false);
  const [deleteText, setDeleteText] = useState("");
  const [deleteKey] = useState(() => crypto.randomUUID());
  const exportReq = useMutation({
    mutationFn: () => unwrap(api.identity.GET("/me/data-export")),
    onSuccess: () => void client.invalidateQueries({ queryKey: PRIVACY_KEY }),
  });
  const deletion = useMutation({
    mutationFn: () =>
      unwrap(
        api.identity.POST("/me/deletion-request", {
          params: { header: { "Idempotency-Key": deleteKey } },
          // CẦN CHỐT: T2.13-SUBJECT-SCOPE — chưa có danh mục subject_scope; dùng nhóm dữ liệu ví dụ của docs/03
          // (notification_contact), phần công dân muốn xoá ghi ở request_text.
          body: { subject_scope: DELETION_SCOPE, request_text: deleteText.trim() },
        }),
      ),
    onSuccess: () => {
      setConfirmDelete(false);
      void client.invalidateQueries({ queryKey: PRIVACY_KEY });
    },
  });
  return (
    <div className="ac-req">
      <div className="ac-req__item">
        <h3 className="cc-h4">Tải bản sao dữ liệu</h3>
        <p className="cc-sub">Sàn gửi bản sao dữ liệu cá nhân đang lưu. Hạn trả lời 72 giờ kể từ khi tiếp nhận.</p>
        <Button variant="secondary" size="sm" onClick={() => exportReq.mutate()} disabled={exportReq.isPending || exportReq.isSuccess}>
          {exportReq.isSuccess ? "Đã gửi yêu cầu" : "Yêu cầu bản sao"}
        </Button>
        {exportReq.isError ? <p className="field__error" role="alert">{errorMessage(exportReq.error)}</p> : null}
      </div>
      <div className="ac-req__item">
        <h3 className="cc-h4">Yêu cầu xoá dữ liệu</h3>
        <p className="cc-sub">
          Chỉ xoá được dữ liệu không thuộc diện lưu trữ bắt buộc. Hồ sơ giao dịch đã nộp là tài liệu lưu trữ nhà nước, không
          xoá được; nhật ký kiểm toán cũng được giữ theo quy định.
        </p>
        {confirmDelete ? (
          <div className="ac-confirm" role="group" aria-label="Xác nhận yêu cầu xoá">
            <p>Gửi yêu cầu xoá phần dữ liệu không bắt buộc lưu? Cán bộ phụ trách sẽ trả lời trong 72 giờ.</p>
            <div className="field">
              <label className="field__label" htmlFor="ac-del-text">
                Dữ liệu bạn muốn xoá <span className="field__req">(bắt buộc)</span>
              </label>
              <textarea id="ac-del-text" className="field__control" rows={2} value={deleteText} onChange={(e) => setDeleteText(e.target.value)} />
            </div>
            <div className="cc-actions">
              <Button size="sm" onClick={() => deletion.mutate()} disabled={deletion.isPending || deleteText.trim() === ""}>
                Gửi yêu cầu xoá
              </Button>
              <Button variant="secondary" size="sm" onClick={() => setConfirmDelete(false)}>
                Huỷ
              </Button>
            </div>
          </div>
        ) : (
          <Button variant="secondary" size="sm" onClick={() => setConfirmDelete(true)} disabled={deletion.isSuccess}>
            {deletion.isSuccess ? "Đã gửi yêu cầu" : "Yêu cầu xoá dữ liệu"}
          </Button>
        )}
        {deletion.isError ? <p className="field__error" role="alert">{errorMessage(deletion.error)}</p> : null}
      </div>
    </div>
  );
}

/** Dữ liệu của tôi: yêu cầu của chủ thể dữ liệu (hạn 72 giờ do máy chủ tính), đồng ý, bản sao, xoá. */
export function MyDataSection() {
  return (
    <section className="cd ac-sec" aria-labelledby="ac-data">
      <h2 id="ac-data" className="cc-h3">
        Dữ liệu của tôi <MockNote />
      </h2>
      <DataRequests />
      <h3 className="cc-h4 ac-sub">Yêu cầu đã gửi</h3>
      <PrivacyRequests />
      <h3 className="cc-h4 ac-sub">Đồng ý xử lý dữ liệu</h3>
      <Consents />
    </section>
  );
}

"use client";

// Cảnh báo bảo mật ở A-10 (GET /admin/audit-logs/security-alerts) và ghi nhận đã xem (POST .../acknowledge).
// Ghi nhận là một dòng bất biến kèm người ghi nhận; không xoá, không ẩn cảnh báo.
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import type { components as Bc } from "@/api/generated/blockchain-service";
import { QueryBlock } from "@/components/QueryBlock";
import { Button } from "@/design";
import { formatDateTime } from "@/lib/format";
import { useCan } from "../common/useCan";
import { Dialog, Panel } from "../common/ui";

type SecurityAlert = Bc["schemas"]["SecurityAlert"];
type Outcome = Bc["schemas"]["SecurityAlertReview"]["outcome"];

export const ALERT_OUTCOME_LABEL: Readonly<Record<Outcome, string>> = {
  false_positive: "Báo động nhầm",
  handled: "Đã xử lý",
  escalated: "Đã chuyển cấp trên",
};
const OUTCOMES = Object.keys(ALERT_OUTCOME_LABEL) as Outcome[];
export const ALERT_NOTE_MIN = 10;

export function acknowledgeError(note: string): string | null {
  return note.trim().length < ALERT_NOTE_MIN ? `Ghi rõ đã kiểm tra gì, tối thiểu ${ALERT_NOTE_MIN} ký tự.` : null;
}

function AcknowledgeDialog({ alert, onClose }: { alert: SecurityAlert; onClose: () => void }) {
  const [outcome, setOutcome] = useState<Outcome>("handled");
  const [note, setNote] = useState("");
  const [err, setErr] = useState<string | null>(null);
  const qc = useQueryClient();
  const m = useMutation({
    mutationFn: () =>
      unwrap(api.blockchain.POST("/admin/audit-logs/security-alerts/{id}/acknowledge", { params: { path: { id: alert.id } }, body: { outcome, note: note.trim() } })),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ["admin", "security-alerts"] });
      onClose();
    },
    onError: (e: unknown) => setErr(errorMessage(e)),
  });
  return (
    <Dialog
      title="Ghi nhận cảnh báo bảo mật"
      onClose={onClose}
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={m.isPending}>
            Huỷ
          </Button>
          <Button
            size="sm"
            disabled={m.isPending}
            onClick={() => {
              const v = acknowledgeError(note);
              setErr(v);
              if (!v) m.mutate();
            }}
          >
            {m.isPending ? "Đang ghi nhận…" : "Ghi nhận"}
          </Button>
        </>
      }
    >
      <p className="a-modal__lead">
        {alert.title}. Ghi nhận không xoá cảnh báo; nội dung ghi nhận lưu kèm tên bạn và không sửa được về sau.
      </p>
      <div className="field">
        <label className="field__label" htmlFor="al-outcome">
          Kết luận <span className="field__req">(bắt buộc)</span>
        </label>
        <select id="al-outcome" className="field__control" value={outcome} onChange={(e) => setOutcome(e.target.value as Outcome)}>
          {OUTCOMES.map((o) => (
            <option key={o} value={o}>
              {ALERT_OUTCOME_LABEL[o]}
            </option>
          ))}
        </select>
      </div>
      <div className="field">
        <label className="field__label" htmlFor="al-note">
          Nội dung đã kiểm tra <span className="field__req">(bắt buộc)</span>
        </label>
        <textarea id="al-note" className="field__control a-textarea" rows={3} value={note} onChange={(e) => setNote(e.target.value)} />
      </div>
      {err ? (
        <p className="field__error" role="alert">
          {err}
        </p>
      ) : null}
    </Dialog>
  );
}

export function SecurityAlerts() {
  const can = useCan();
  const [acking, setAcking] = useState<SecurityAlert | null>(null);
  const q = useQuery({ queryKey: ["admin", "security-alerts"], queryFn: () => unwrap(api.blockchain.GET("/admin/audit-logs/security-alerts", { params: { query: { limit: 20 } } })) });
  return (
    <Panel title="Cảnh báo bảo mật" id="a-al-alerts">
      <div className="a-pad">
        <QueryBlock
          query={q}
          blockName="Cảnh báo bảo mật"
          forbiddenWhat="xem cảnh báo bảo mật"
          isEmpty={(d) => d.data.length === 0}
          empty={{ title: "Không có cảnh báo bảo mật", reason: "Chưa ghi nhận hành vi bất thường nào." }}
        >
          {(d) => (
            <ul className="a-alerts">
              {d.data.map((a) => (
                <li key={a.id} className={`a-alerts__row a-alerts__row--${a.severity}`}>
                  <p className="a-alerts__title">{a.title}</p>
                  {a.detail ? <p className="a-sub">{a.detail}</p> : null}
                  <p className="a-sub tn">
                    {formatDateTime(a.occurred_at)}
                    {a.actor_label ? ` · ${a.actor_label}` : ""}
                  </p>
                  {a.review ? (
                    <p className="a-alerts__review">
                      {ALERT_OUTCOME_LABEL[a.review.outcome]} — {a.review.reviewed_by.full_name ?? "—"}, {formatDateTime(a.review.reviewed_at)}: {a.review.note}
                    </p>
                  ) : can("security.alert.read") ? (
                    <div className="a-alerts__actions">
                      <Button variant="secondary" size="sm" onClick={() => setAcking(a)}>
                        Ghi nhận đã xem
                      </Button>
                    </div>
                  ) : null}
                </li>
              ))}
            </ul>
          )}
        </QueryBlock>
      </div>
      {acking ? <AcknowledgeDialog alert={acking} onClose={() => setAcking(null)} /> : null}
    </Panel>
  );
}

export interface AuditExportFilters {
  occurred_from: string;
  occurred_to: string;
  category?: Bc["schemas"]["AuditCategory"][];
  network?: Bc["schemas"]["AnchorNetwork"];
}

/** Xuất nhật ký (POST /admin/audit-logs/export): luôn qua phê duyệt kết xuất, mục đích bắt buộc. */
export function ExportAuditDialog({ filters, onClose }: { filters: AuditExportFilters; onClose: () => void }) {
  const [reason, setReason] = useState("");
  const [format, setFormat] = useState<"csv" | "xlsx">("csv");
  const [err, setErr] = useState<string | null>(null);
  const m = useMutation({
    mutationFn: () => unwrap(api.blockchain.POST("/admin/audit-logs/export", { body: { ...filters, format, reason: reason.trim() } })),
    onError: (e: unknown) => setErr(errorMessage(e)),
  });
  const res = m.data?.data;
  return (
    <Dialog
      title="Xuất nhật ký kiểm toán"
      onClose={onClose}
      busy={m.isPending}
      footer={
        res ? (
          <Button size="sm" onClick={onClose}>
            Đóng
          </Button>
        ) : (
          <>
            <Button variant="secondary" size="sm" onClick={onClose} disabled={m.isPending}>
              Huỷ
            </Button>
            <Button
              size="sm"
              disabled={m.isPending}
              onClick={() => {
                if (reason.trim().length === 0) setErr("Nêu mục đích kết xuất để người duyệt quyết.");
                else {
                  setErr(null);
                  m.mutate();
                }
              }}
            >
              {m.isPending ? "Đang gửi…" : "Gửi yêu cầu xuất"}
            </Button>
          </>
        )
      }
    >
      {res ? (
        <p role="status">
          Đã tạo yêu cầu kết xuất <span className="mono">{res.export_code ?? res.export_id}</span>.{" "}
          {res.status === "pending_approval" ? "Yêu cầu đang chờ lãnh đạo phê duyệt; tệp tải được sau khi duyệt." : "Theo dõi trạng thái ở mục Báo cáo."}
        </p>
      ) : (
        <>
          <p className="a-modal__lead">
            Xuất theo bộ lọc đang chọn. Mọi lần xuất nhật ký đều qua phê duyệt; tệp không có nội dung hồ sơ khi người yêu cầu không được xem nội dung hồ sơ.
          </p>
          <div className="field">
            <label className="field__label" htmlFor="ax-format">
              Định dạng
            </label>
            <select id="ax-format" className="field__control" value={format} onChange={(e) => setFormat(e.target.value as "csv" | "xlsx")}>
              <option value="csv">CSV</option>
              <option value="xlsx">Excel (XLSX)</option>
            </select>
          </div>
          <div className="field">
            <label className="field__label" htmlFor="ax-reason">
              Mục đích kết xuất <span className="field__req">(bắt buộc)</span>
            </label>
            <textarea id="ax-reason" className="field__control a-textarea" rows={3} value={reason} onChange={(e) => setReason(e.target.value)} />
          </div>
        </>
      )}
      {err ? (
        <p className="field__error" role="alert">
          {err}
        </p>
      ) : null}
    </Dialog>
  );
}

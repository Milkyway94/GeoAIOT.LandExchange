"use client";

// Hộp thoại phân công, chuyển cán bộ và ghi chú hồ sơ (A-02, A-03, A-04). Danh sách cán bộ lấy từ hợp đồng
// (GET /admin/cases/{id}/assignable-officers, GET /admin/workload); giao diện không tự chọn người thay lãnh đạo.
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import { Button, ErrorState, LoadingState } from "@/design";
import { formatInt } from "@/lib/format";
import { Dialog } from "../common/ui";
import type { DecisionOutcome, DecisionTarget } from "../verify/DecisionDialogs";

export type AssignRole = "receiving_officer" | "verification_officer";

export const ASSIGN_ROLE_LABEL: Readonly<Record<AssignRole, string>> = {
  receiving_officer: "Cán bộ tiếp nhận",
  verification_officer: "Cán bộ xác thực",
};

export const NOTE_MAX = 4000;

function FieldError({ message }: { message: string | null }) {
  if (!message) return null;
  return (
    <p className="field__error a-modal__error" role="alert">
      {message}
    </p>
  );
}

function useInvalidateCases() {
  const qc = useQueryClient();
  return () => {
    void qc.invalidateQueries({ queryKey: ["admin", "case"] });
    void qc.invalidateQueries({ queryKey: ["admin", "cases"] });
    void qc.invalidateQueries({ queryKey: ["admin", "verifications"] });
    void qc.invalidateQueries({ queryKey: ["admin", "workload"] });
  };
}

interface AssignProps {
  target: DecisionTarget;
  role: AssignRole;
  currentOfficerId?: string | null;
  onClose: () => void;
  onDone: (o: DecisionOutcome) => void;
}

/** Phân công hoặc chuyển cán bộ cho một hồ sơ (POST /admin/cases/{id}/assign, mã quyền case.reassign). */
export function AssignDialog({ target, role, currentOfficerId, onClose, onDone }: AssignProps) {
  const [officerId, setOfficerId] = useState("");
  const [note, setNote] = useState("");
  const [err, setErr] = useState<string | null>(null);
  const invalidate = useInvalidateCases();
  const officersQ = useQuery({
    queryKey: ["admin", "assignable-officers", target.id, role],
    queryFn: async () =>
      (await unwrap(api.transaction.GET("/admin/cases/{id}/assignable-officers", { params: { path: { id: target.id }, query: { role_code: role } } }))).data,
  });
  const officers = (officersQ.data ?? []).filter((o) => o.id !== currentOfficerId);
  const chosen = officers.find((o) => o.id === officerId);
  const m = useMutation({
    mutationFn: () =>
      unwrap(
        api.transaction.POST("/admin/cases/{id}/assign", {
          params: { path: { id: target.id } },
          body: {
            officer_id: officerId,
            role_code: role,
            assignment_reason: currentOfficerId ? "reassign" : "manual",
            ...(note.trim() ? { note: note.trim() } : {}),
          },
        }),
      ),
    onSuccess: () => {
      invalidate();
      onDone({
        title: `Đã phân công hồ sơ ${target.caseCode}`,
        lines: [`${ASSIGN_ROLE_LABEL[role]}: ${chosen?.full_name ?? "—"}. Việc phân công được ghi nhật ký kèm người quyết định.`],
      });
    },
    onError: (e: unknown) => setErr(errorMessage(e)),
  });

  let body;
  if (officersQ.isPending) body = <LoadingState label="Đang tải danh sách cán bộ" lines={2} />;
  else if (officersQ.isError)
    body = <ErrorState blockName="Danh sách cán bộ" message={errorMessage(officersQ.error)} onRetry={() => void officersQ.refetch()} />;
  else if (officers.length === 0)
    body = <p className="state__text">Không có cán bộ nào khác cùng địa bàn được giao hình thức giao dịch này. Đề nghị quản trị hệ thống kiểm tra phạm vi phân công.</p>;
  else
    body = (
      <fieldset className="a-reasons">
        <legend className="field__label">
          {ASSIGN_ROLE_LABEL[role]} nhận hồ sơ <span className="field__req">(bắt buộc)</span>
        </legend>
        {officers.map((o) => (
          <label key={o.id} className={o.id === officerId ? "a-reason on" : "a-reason"}>
            <input type="radio" name="assign_officer" value={o.id} checked={o.id === officerId} onChange={() => setOfficerId(o.id)} />
            <span>
              <span className="a-reason__name">{o.full_name}</span>
              <span className="a-reason__basis tn">
                {o.unit_name ? `${o.unit_name} · ` : ""}Đang giữ {formatInt(o.open_case_count)} hồ sơ
                {o.case_load_limit ? ` / định mức ${formatInt(o.case_load_limit)}` : ""}
              </span>
            </span>
          </label>
        ))}
      </fieldset>
    );

  return (
    <Dialog
      title={`${currentOfficerId ? "Chuyển cán bộ" : "Phân công"} — hồ sơ ${target.caseCode}`}
      onClose={onClose}
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={m.isPending}>
            Huỷ
          </Button>
          <Button
            size="sm"
            disabled={m.isPending || officers.length === 0}
            onClick={() => {
              setErr(null);
              if (!officerId) setErr("Chọn một cán bộ nhận hồ sơ.");
              else m.mutate();
            }}
          >
            {m.isPending ? "Đang phân công…" : "Phân công"}
          </Button>
        </>
      }
    >
      <p className="a-modal__lead">Chỉ hiện cán bộ cùng địa bàn, được giao hình thức giao dịch của hồ sơ. Quản trị hệ thống không nhận phân công.</p>
      {body}
      <div className="field">
        <label className="field__label" htmlFor="assign-note">
          Ghi chú phân công
        </label>
        <textarea id="assign-note" className="field__control a-textarea" rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
      </div>
      <FieldError message={err} />
    </Dialog>
  );
}

export type NoteVisibility = "internal" | "citizen";

export function noteError(text: string): string | null {
  const t = text.trim();
  if (t.length === 0) return "Nhập nội dung ghi chú.";
  if (t.length > NOTE_MAX) return `Ghi chú tối đa ${formatInt(NOTE_MAX)} ký tự.`;
  return null;
}

/**
 * Ghi chú trên hồ sơ (POST /admin/cases/{id}/notes): nội bộ hoặc gửi công dân. Không đổi trạng thái và không
 * thay được lý do từ chối (ràng buộc 7) — từ chối vẫn chỉ chọn mẫu lý do.
 */
export function NoteDialog({ target, onClose, onDone }: { target: DecisionTarget; onClose: () => void; onDone: (o: DecisionOutcome) => void }) {
  const [text, setText] = useState("");
  const [visibility, setVisibility] = useState<NoteVisibility>("internal");
  const [err, setErr] = useState<string | null>(null);
  const invalidate = useInvalidateCases();
  const m = useMutation({
    mutationFn: () =>
      unwrap(api.transaction.POST("/admin/cases/{id}/notes", { params: { path: { id: target.id } }, body: { text: text.trim(), visibility } })),
    onSuccess: () => {
      invalidate();
      onDone({
        title: `Đã ghi chú hồ sơ ${target.caseCode}`,
        lines: [visibility === "internal" ? "Ghi chú nội bộ, công dân không xem được." : "Công dân xem được ghi chú này ở diễn biến xử lý hồ sơ."],
      });
    },
    onError: (e: unknown) => setErr(errorMessage(e)),
  });
  return (
    <Dialog
      title={`Ghi chú hồ sơ ${target.caseCode}`}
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
              const v = noteError(text);
              setErr(v);
              if (!v) m.mutate();
            }}
          >
            {m.isPending ? "Đang lưu…" : "Lưu ghi chú"}
          </Button>
        </>
      }
    >
      <fieldset className="a-reasons">
        <legend className="field__label">Người xem ghi chú</legend>
        <label className={visibility === "internal" ? "a-reason on" : "a-reason"}>
          <input type="radio" name="note_vis" checked={visibility === "internal"} onChange={() => setVisibility("internal")} />
          <span className="a-reason__name">Nội bộ — chỉ cán bộ xem</span>
        </label>
        <label className={visibility === "citizen" ? "a-reason on" : "a-reason"}>
          <input type="radio" name="note_vis" checked={visibility === "citizen"} onChange={() => setVisibility("citizen")} />
          <span className="a-reason__name">Gửi công dân — hiện ở diễn biến xử lý hồ sơ</span>
        </label>
      </fieldset>
      <div className="field">
        <label className="field__label" htmlFor="note-text">
          Nội dung <span className="field__req">(bắt buộc)</span>
        </label>
        <textarea id="note-text" className="field__control a-textarea" rows={4} maxLength={NOTE_MAX} value={text} onChange={(e) => setText(e.target.value)} />
      </div>
      <p className="a-hint">Ghi chú không thay đổi trạng thái hồ sơ và không dùng thay lý do từ chối theo mẫu.</p>
      <FieldError message={err} />
    </Dialog>
  );
}

/** Cán bộ theo vai trò lấy từ GET /admin/workload (phạm vi dữ liệu của người gọi). */
function useWorkloadOfficers(role: AssignRole) {
  const q = useQuery({ queryKey: ["admin", "workload"], queryFn: () => unwrap(api.transaction.GET("/admin/workload")) });
  const officers = (q.data?.data?.officers ?? []).filter((o) => o.role_code === role && o.officer.id);
  return { q, officers };
}

function BulkResultLines(res: { assigned: readonly unknown[]; skipped: readonly { case_id: string; error_code: string }[] }): string[] {
  const lines = [`Đã phân công ${formatInt(res.assigned.length)} hồ sơ.`];
  if (res.skipped.length > 0) {
    lines.push(`Bỏ qua ${formatInt(res.skipped.length)} hồ sơ: ${res.skipped.map((s) => s.error_code).join(", ")}. Các hồ sơ khác không bị ảnh hưởng.`);
  }
  return lines;
}

/** Phân công hàng loạt các hồ sơ đã chọn cho một cán bộ (POST /admin/cases/bulk-assign, case.bulk_assign). */
export function BulkAssignDialog({ caseIds, onClose, onDone }: { caseIds: readonly string[]; onClose: () => void; onDone: (o: DecisionOutcome) => void }) {
  const [role, setRole] = useState<AssignRole>("verification_officer");
  const [officerId, setOfficerId] = useState("");
  const [note, setNote] = useState("");
  const [err, setErr] = useState<string | null>(null);
  const invalidate = useInvalidateCases();
  const { q, officers } = useWorkloadOfficers(role);
  const m = useMutation({
    mutationFn: () =>
      unwrap(
        api.transaction.POST("/admin/cases/bulk-assign", {
          body: { case_ids: [...caseIds], officer_id: officerId, role_code: role, ...(note.trim() ? { note: note.trim() } : {}) },
        }),
      ),
    onSuccess: (res) => {
      invalidate();
      onDone({ title: "Kết quả phân công hàng loạt", lines: res.data ? BulkResultLines(res.data) : ["Đã gửi yêu cầu phân công."] });
    },
    onError: (e: unknown) => setErr(errorMessage(e)),
  });
  return (
    <Dialog
      title={`Phân công ${formatInt(caseIds.length)} hồ sơ đã chọn`}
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
              setErr(null);
              if (!officerId) setErr("Chọn cán bộ nhận các hồ sơ đã chọn.");
              else m.mutate();
            }}
          >
            {m.isPending ? "Đang phân công…" : "Phân công"}
          </Button>
        </>
      }
    >
      <div className="field">
        <label className="field__label" htmlFor="bulk-role">
          Vai trò được phân công <span className="field__req">(bắt buộc)</span>
        </label>
        <select
          id="bulk-role"
          className="field__control"
          value={role}
          onChange={(e) => {
            setRole(e.target.value as AssignRole);
            setOfficerId("");
          }}
        >
          {(Object.keys(ASSIGN_ROLE_LABEL) as AssignRole[]).map((r) => (
            <option key={r} value={r}>
              {ASSIGN_ROLE_LABEL[r]}
            </option>
          ))}
        </select>
      </div>
      {q.isPending ? <LoadingState label="Đang tải danh sách cán bộ" lines={2} /> : null}
      {q.isError ? <ErrorState blockName="Danh sách cán bộ" message={errorMessage(q.error)} onRetry={() => void q.refetch()} /> : null}
      {q.isSuccess ? (
        officers.length === 0 ? (
          <p className="state__text">Không có cán bộ nào giữ vai trò này trong phạm vi dữ liệu của bạn.</p>
        ) : (
          <div className="field">
            <label className="field__label" htmlFor="bulk-officer">
              Cán bộ nhận <span className="field__req">(bắt buộc)</span>
            </label>
            <select id="bulk-officer" className="field__control" value={officerId} onChange={(e) => setOfficerId(e.target.value)}>
              <option value="">Chọn cán bộ</option>
              {officers.map((o) => (
                <option key={o.officer.id} value={o.officer.id}>
                  {o.officer.full_name} — đang giữ {formatInt(o.open_case_count)} hồ sơ
                </option>
              ))}
            </select>
          </div>
        )
      ) : null}
      <div className="field">
        <label className="field__label" htmlFor="bulk-note">
          Ghi chú phân công
        </label>
        <textarea id="bulk-note" className="field__control a-textarea" rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
      </div>
      <p className="a-hint">Mỗi hồ sơ xử lý độc lập; hồ sơ ngoài phạm vi hoặc không đúng hình thức được giao sẽ bị bỏ qua và báo lại.</p>
      <FieldError message={err} />
    </Dialog>
  );
}

/**
 * Cân đối lại tải (POST /admin/workload/rebalance): lãnh đạo chọn hồ sơ đang mở của một cán bộ và chỉ định cán
 * bộ nhận; hệ thống không tự chọn.
 */
export function RebalanceDialog({ onClose, onDone }: { onClose: () => void; onDone: (o: DecisionOutcome) => void }) {
  const [role, setRole] = useState<AssignRole>("verification_officer");
  const [fromId, setFromId] = useState("");
  const [toId, setToId] = useState("");
  const [picked, setPicked] = useState<string[]>([]);
  const [err, setErr] = useState<string | null>(null);
  const invalidate = useInvalidateCases();
  const { q, officers } = useWorkloadOfficers(role);
  const casesQ = useQuery({
    queryKey: ["admin", "cases", "of-officer", fromId],
    queryFn: () => unwrap(api.transaction.GET("/admin/cases", { params: { query: { officer_id: fromId, page_size: 50 } } })),
    enabled: fromId !== "",
  });
  const open = (casesQ.data?.data ?? []).filter((c) => c.id && !["completed", "rejected", "returned", "cancelled"].includes(c.state ?? ""));
  const m = useMutation({
    mutationFn: () =>
      unwrap(
        api.transaction.POST("/admin/workload/rebalance", {
          body: { role_code: role, moves: picked.map((case_id) => ({ case_id, to_officer_id: toId })), assignment_reason: "reassign" },
        }),
      ),
    onSuccess: (res) => {
      invalidate();
      onDone({ title: "Kết quả cân đối lại tải", lines: res.data ? BulkResultLines(res.data) : ["Đã gửi yêu cầu cân đối."] });
    },
    onError: (e: unknown) => setErr(errorMessage(e)),
  });
  function toggle(id: string): void {
    setPicked((cur) => (cur.includes(id) ? cur.filter((x) => x !== id) : [...cur, id]));
  }
  function submit(): void {
    setErr(null);
    if (!fromId || !toId) setErr("Chọn cán bộ chuyển đi và cán bộ nhận.");
    else if (fromId === toId) setErr("Cán bộ nhận phải khác cán bộ chuyển đi.");
    else if (picked.length === 0) setErr("Chọn ít nhất một hồ sơ để chuyển.");
    else m.mutate();
  }
  return (
    <Dialog
      title="Cân đối lại tải giữa cán bộ"
      onClose={onClose}
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={m.isPending}>
            Huỷ
          </Button>
          <Button size="sm" disabled={m.isPending} onClick={submit}>
            {m.isPending ? "Đang chuyển…" : `Chuyển ${formatInt(picked.length)} hồ sơ`}
          </Button>
        </>
      }
    >
      <div className="field">
        <label className="field__label" htmlFor="rb-role">
          Vai trò
        </label>
        <select
          id="rb-role"
          className="field__control"
          value={role}
          onChange={(e) => {
            setRole(e.target.value as AssignRole);
            setFromId("");
            setToId("");
            setPicked([]);
          }}
        >
          {(Object.keys(ASSIGN_ROLE_LABEL) as AssignRole[]).map((r) => (
            <option key={r} value={r}>
              {ASSIGN_ROLE_LABEL[r]}
            </option>
          ))}
        </select>
      </div>
      {q.isPending ? <LoadingState label="Đang tải danh sách cán bộ" lines={2} /> : null}
      {q.isError ? <ErrorState blockName="Danh sách cán bộ" message={errorMessage(q.error)} onRetry={() => void q.refetch()} /> : null}
      {q.isSuccess ? (
        <>
          <div className="field">
            <label className="field__label" htmlFor="rb-from">
              Chuyển hồ sơ của cán bộ <span className="field__req">(bắt buộc)</span>
            </label>
            <select
              id="rb-from"
              className="field__control"
              value={fromId}
              onChange={(e) => {
                setFromId(e.target.value);
                setPicked([]);
              }}
            >
              <option value="">Chọn cán bộ</option>
              {officers.map((o) => (
                <option key={o.officer.id} value={o.officer.id}>
                  {o.officer.full_name} — {formatInt(o.open_case_count)} hồ sơ, {formatInt(o.breached_case_count)} quá hạn
                </option>
              ))}
            </select>
          </div>
          {fromId ? (
            casesQ.isPending ? (
              <LoadingState label="Đang tải hồ sơ của cán bộ" lines={2} />
            ) : casesQ.isError ? (
              <ErrorState blockName="Hồ sơ của cán bộ" message={errorMessage(casesQ.error)} onRetry={() => void casesQ.refetch()} />
            ) : open.length === 0 ? (
              <p className="state__text">Cán bộ này không còn hồ sơ đang mở.</p>
            ) : (
              <fieldset className="a-reasons">
                <legend className="field__label">Hồ sơ chuyển đi</legend>
                {open.map((c) => (
                  <label key={c.id} className={picked.includes(c.id ?? "") ? "a-reason on" : "a-reason"}>
                    <input type="checkbox" checked={picked.includes(c.id ?? "")} onChange={() => toggle(c.id ?? "")} />
                    <span className="a-reason__name mono">{c.case_code}</span>
                  </label>
                ))}
              </fieldset>
            )
          ) : null}
          <div className="field">
            <label className="field__label" htmlFor="rb-to">
              Cán bộ nhận <span className="field__req">(bắt buộc)</span>
            </label>
            <select id="rb-to" className="field__control" value={toId} onChange={(e) => setToId(e.target.value)}>
              <option value="">Chọn cán bộ</option>
              {officers
                .filter((o) => o.officer.id !== fromId)
                .map((o) => (
                  <option key={o.officer.id} value={o.officer.id}>
                    {o.officer.full_name} — {formatInt(o.open_case_count)} hồ sơ
                    {o.case_load_limit ? ` / định mức ${formatInt(o.case_load_limit)}` : ""}
                  </option>
                ))}
            </select>
          </div>
        </>
      ) : null}
      <FieldError message={err} />
    </Dialog>
  );
}

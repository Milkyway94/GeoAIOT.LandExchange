"use client";

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { ApiError, errorMessage, unwrap } from "@/api/errors";
import { Badge, Button, ErrorState, ForbiddenState, LoadingState, TextField } from "@/design";
import { formatDate, formatDateTime } from "@/lib/format";
import { newIdempotencyKey } from "../common/decisions";
import { Dialog } from "../common/ui";
import {
  EMPTY_BINDING_DRAFT,
  bindingDraftErrors,
  buildBindingCreate,
  canDeclareFor,
  declareIssueText,
  isUsable,
  type BindingDraft,
  type SignerBinding,
} from "./signerBindings";

export interface BindingOfficer {
  id: string;
  fullName: string;
}

function useBindings(officerId: string) {
  return useQuery({
    queryKey: ["admin", "signer-bindings", officerId],
    queryFn: () => unwrap(api.document.GET("/admin/signer-bindings", { params: { query: { officer_id: officerId, page_size: 50 } } })),
  });
}

function declareError(err: unknown): string {
  if (err instanceof ApiError && err.code === "SIGNER_CERTIFICATE_NOT_REGISTERED") {
    const issue = err.details.find((d) => d.field === "provider_signer_ref")?.issue;
    return `Không khai được: ${declareIssueText(issue)}`;
  }
  if (err instanceof ApiError && err.code === "CONFLICT_DUPLICATE") return "Chứng thư hoặc tài khoản ký này đang gắn với một cán bộ khác.";
  return errorMessage(err);
}

function RevokeForm({ binding, onDone }: { binding: SignerBinding; onDone: () => void }) {
  const qc = useQueryClient();
  const [reason, setReason] = useState("");
  const [touched, setTouched] = useState(false);
  const m = useMutation({
    mutationFn: () =>
      unwrap(
        api.document.POST("/admin/signer-bindings/{id}/revoke", {
          params: { path: { id: binding.id }, header: { "If-Match": String(binding.version) } },
          body: { reason: reason.trim() },
        }),
      ),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ["admin", "signer-bindings"] });
      onDone();
    },
  });
  const invalid = reason.trim() === "";
  return (
    <form
      className="a-stack a-binding-revoke"
      noValidate
      onSubmit={(e) => {
        e.preventDefault();
        setTouched(true);
        if (!invalid) m.mutate();
      }}
    >
      <TextField
        id={`sb-revoke-${binding.id}`}
        label="Lý do thu hồi"
        required
        dense
        maxLength={500}
        value={reason}
        onChange={(e) => setReason(e.target.value)}
        error={touched && invalid ? "Nêu lý do thu hồi." : undefined}
      />
      <p className="a-hint">Chữ ký tạo trước thời điểm thu hồi giữ nguyên giá trị; từ thời điểm thu hồi, chứng thư này không ký được thao tác nào.</p>
      {m.isError ? (
        <p className="field__error" role="alert">
          {errorMessage(m.error)}
        </p>
      ) : null}
      <div>
        <Button type="submit" variant="secondary" size="sm" disabled={m.isPending}>
          {m.isPending ? "Đang thu hồi…" : "Xác nhận thu hồi"}
        </Button>
      </div>
    </form>
  );
}

function BindingRow({ b, canRevoke }: { b: SignerBinding; canRevoke: boolean }) {
  const [revoking, setRevoking] = useState(false);
  const usable = isUsable(b, Date.now());
  return (
    <li className="a-sources__row">
      <span>
        <span className="a-sources__name">
          Số sê-ri <span className="mono">{b.certificate_serial}</span>
        </span>
        <span className="a-sources__meta">{b.certificate_issuer}</span>
        <span className="a-sources__meta tn">
          Hiệu lực {formatDate(b.certificate_valid_from)} – {formatDate(b.certificate_valid_to)} · tài khoản ký {b.provider_signer_ref} ({b.provider_code})
        </span>
        <span className="a-sources__meta tn">
          Khai {formatDateTime(b.declared_at)}
          {b.declared_by?.full_name ? ` bởi ${b.declared_by.full_name}` : ""}
          {b.declare_reason ? ` · căn cứ: ${b.declare_reason}` : ""}
        </span>
        {b.status === "revoked" ? (
          <span className="a-sources__meta tn">
            Thu hồi {formatDateTime(b.revoked_at)}
            {b.revoked_by?.full_name ? ` bởi ${b.revoked_by.full_name}` : ""}
            {b.revoke_reason ? ` · lý do: ${b.revoke_reason}` : ""}
          </span>
        ) : null}
        {revoking ? <RevokeForm binding={b} onDone={() => setRevoking(false)} /> : null}
      </span>
      <span className="a-review-actions">
        {b.status === "revoked" ? <Badge tone="m">Đã thu hồi</Badge> : usable ? <Badge tone="ok">Đang hiệu lực</Badge> : <Badge tone="w">Hết hiệu lực</Badge>}
        {canRevoke && b.status === "active" && !revoking ? (
          <Button variant="secondary" size="sm" onClick={() => setRevoking(true)}>
            Thu hồi
          </Button>
        ) : null}
      </span>
    </li>
  );
}

function DeclareForm({ officerId }: { officerId: string }) {
  const qc = useQueryClient();
  const [draft, setDraft] = useState<BindingDraft>(EMPTY_BINDING_DRAFT);
  const [touched, setTouched] = useState(false);
  const errors = bindingDraftErrors(draft);
  const m = useMutation({
    mutationFn: () =>
      unwrap(
        api.document.POST("/admin/signer-bindings", {
          params: { header: { "Idempotency-Key": newIdempotencyKey() } },
          body: buildBindingCreate(officerId, draft),
        }),
      ),
    onSuccess: () => {
      setDraft(EMPTY_BINDING_DRAFT);
      setTouched(false);
      void qc.invalidateQueries({ queryKey: ["admin", "signer-bindings"] });
    },
  });
  const set = (p: Partial<BindingDraft>) => setDraft((d) => ({ ...d, ...p }));
  const show = (k: keyof BindingDraft) => (touched ? errors[k] : undefined);
  return (
    <form
      className="a-stack"
      noValidate
      aria-label="Khai chứng thư ký số"
      onSubmit={(e) => {
        e.preventDefault();
        setTouched(true);
        if (Object.keys(errors).length === 0) m.mutate();
      }}
    >
      <h3 className="a55__title">Khai chứng thư mới</h3>
      <p className="a-hint">
        Nhập tài khoản ký từ xa của cán bộ ở nhà cung cấp dịch vụ chứng thực. Hệ thống tự lấy số sê-ri, tổ chức cấp và thời hạn
        hiệu lực từ chứng thư, kiểm chuỗi tin cậy và tình trạng thu hồi trước khi ghi.
      </p>
      <TextField
        id="sb-provider"
        label="Mã nhà cung cấp"
        required
        dense
        hint="Mã đã cấu hình ở dịch vụ tài liệu."
        value={draft.providerCode}
        onChange={(e) => set({ providerCode: e.target.value })}
        error={show("providerCode")}
      />
      <TextField
        id="sb-ref"
        label="Tài khoản ký ở nhà cung cấp"
        required
        dense
        maxLength={200}
        value={draft.providerSignerRef}
        onChange={(e) => set({ providerSignerRef: e.target.value })}
        error={show("providerSignerRef")}
      />
      <TextField
        id="sb-reason"
        label="Căn cứ khai"
        required
        dense
        maxLength={500}
        hint="Ví dụ số văn bản cấp chứng thư."
        value={draft.declareReason}
        onChange={(e) => set({ declareReason: e.target.value })}
        error={show("declareReason")}
      />
      {m.isError ? (
        <p className="field__error" role="alert">
          {declareError(m.error)}
        </p>
      ) : null}
      {m.isSuccess ? (
        <p className="a-hint" role="status">
          Đã khai chứng thư số sê-ri <span className="mono">{m.data.data.certificate_serial}</span>.
        </p>
      ) : null}
      <div>
        <Button type="submit" size="sm" disabled={m.isPending}>
          {m.isPending ? "Đang kiểm chứng thư…" : "Khai chứng thư"}
        </Button>
      </div>
    </form>
  );
}

/**
 * Chứng thư ký số cá nhân của một tài khoản cán bộ (A-08, docs/07; QT-SB1–QT-SB5). Đề xuất của tài liệu,
 * CẦN CHỐT: CC-176. Chỉ mở với quyền user.manage; không tự khai cho chính mình.
 */
export function SignerBindingsDialog({ officer, selfId, onClose }: { officer: BindingOfficer; selfId: string | undefined; onClose: () => void }) {
  const q = useBindings(officer.id);
  const rows = q.data?.data ?? [];
  const self = !canDeclareFor(officer.id, selfId);
  let list;
  if (q.isPending) list = <LoadingState label="Đang tải chứng thư đã khai" lines={2} />;
  else if (q.error instanceof ApiError && q.error.kind === "forbidden") list = <ForbiddenState what="xem chứng thư ký số của tài khoản này" />;
  else if (q.isError) list = <ErrorState blockName="Chứng thư đã khai" message={errorMessage(q.error)} onRetry={() => void q.refetch()} />;
  else if (rows.length === 0)
    list = <p className="state__text">Tài khoản này chưa được khai chứng thư số nào, nên chưa ký được quyết định trên hồ sơ.</p>;
  else
    list = (
      <ul className="a-list">
        {rows.map((b) => (
          <BindingRow key={b.id} b={b} canRevoke />
        ))}
      </ul>
    );
  return (
    <Dialog
      title={`Chứng thư ký số · ${officer.fullName}`}
      onClose={onClose}
      footer={
        <Button variant="secondary" size="sm" onClick={onClose}>
          Đóng
        </Button>
      }
    >
      <p className="a-modal__lead">Ký số khi duyệt hồ sơ dùng chữ ký số cá nhân, không dùng mật khẩu. Mỗi lần khai và thu hồi được ghi nhật ký kiểm toán.</p>
      {list}
      {self ? (
        <p className="a-hint" role="note">
          Không tự khai chứng thư cho tài khoản của mình. Đề nghị một quản trị hệ thống khác thực hiện.
        </p>
      ) : (
        <DeclareForm officerId={officer.id} />
      )}
    </Dialog>
  );
}

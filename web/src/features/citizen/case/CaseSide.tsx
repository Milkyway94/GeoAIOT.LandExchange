"use client";

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Clock, FileText, X } from "lucide-react";
import Link from "next/link";
import { useState } from "react";
import { api } from "@/api/client";
import { ApiError, errorMessage, unwrap } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";
import { Badge, Button } from "@/design";
import { formatDate, unitName } from "@/lib/format";
import { COMPLAINT_WINDOW_DAYS, canWithdraw, caseAnchorView } from "./caseDetailView";
import { localityText } from "@/lib/locality";

type CitizenCaseDetail = components["schemas"]["CitizenCaseDetail"];

export function CaseDue({ c }: { c: CitizenCaseDetail }) {
  if (!c.current_step_due_at) return null;
  return (
    <section className="cd cc-side" aria-labelledby="cc-due">
      <h2 id="cc-due" className="cc-eyebrow">
        Hạn xử lý bước hiện tại
      </h2>
      <p className="cc-big tn">{formatDate(c.current_step_due_at)}</p>
      <p className="cc-sub">Thời hạn tính theo ngày làm việc. Quá hạn, bạn có quyền gửi phản ánh.</p>
    </section>
  );
}

/** Cơ quan đang xử lý (handling_agency): chi nhánh theo phường, xã của hồ sơ; hồ sơ nháp không có khối này. */
export function CaseAgency({ c }: { c: CitizenCaseDetail }) {
  const a = c.handling_agency;
  if (!a) return null;
  return (
    <section className="cd cc-side" aria-labelledby="cc-agency">
      <h2 id="cc-agency" className="cc-eyebrow">
        Cơ quan đang xử lý
      </h2>
      <p className="cc-h3">{a.registry_branch?.name ?? "Chưa xác định chi nhánh phụ trách"}</p>
      <p className="cc-sub">{localityText().agencyName}</p>
      {a.admin_unit ? <p className="cc-sub">Địa bàn hồ sơ: {unitName(a.admin_unit)}</p> : null}
      {!a.registry_branch ? (
        <p className="cc-sub">Phường, xã của hồ sơ chưa được gán chi nhánh. Liên hệ Văn phòng Đăng ký đất đai thành phố để được hướng dẫn.</p>
      ) : null}
      <Link href="/phan-anh" className="cc-link">
        Hỏi về hồ sơ này
      </Link>
    </section>
  );
}

function safeHttpUrl(url: string): string | null {
  try {
    const u = new URL(url, window.location.origin);
    return u.protocol === "https:" || u.protocol === "http:" ? u.toString() : null;
  } catch {
    return null;
  }
}

/** Đã qua bước tiếp nhận (có dòng diễn biến chuyển tới received) thì mới có giấy tiếp nhận. */
export function hasIntakeReceipt(c: Pick<CitizenCaseDetail, "state" | "timeline">): boolean {
  if (c.state === "draft" || c.state === "submitted") return false;
  return (c.timeline ?? []).some((e) => e.to_state === "received");
}

export type IntakeReceiptStatus = "ready" | "not_generated" | "not_received" | "error";

/**
 * Phân loại kết quả GET /cases/{id}/intake-receipt (hợp đồng T2.C5, T2.C6): 404 `intake_receipt`/`not_generated` là
 * giấy chưa phát hành (mẫu chưa chốt, CC-170), 404 `case`/`not_received` là hồ sơ chưa tiếp nhận; khác là lỗi tải.
 */
export function intakeReceiptStatus(error: unknown): IntakeReceiptStatus {
  if (!error) return "ready";
  if (error instanceof ApiError && error.status === 404) {
    if (error.details.some((d) => d.issue === "not_received")) return "not_received";
    return "not_generated";
  }
  return "error";
}

function openReceipt(url: string): void {
  const safe = safeHttpUrl(url);
  if (safe) window.open(safe, "_blank", "noopener,noreferrer");
}

/**
 * "Tải giấy tiếp nhận": kiểm trước xem giấy đã phát hành chưa; chưa phát hành (404 not_generated) thì không hiện nút,
 * nêu rõ trạng thái, không hiện đường tải giả (G2, V2 lần 3). Đường tải ngắn hạn nên lấy lại mỗi lần bấm.
 */
export function IntakeReceiptButton({ caseId }: { caseId: string }) {
  const fetchReceipt = () => unwrap(api.transaction.GET("/cases/{id}/intake-receipt", { params: { path: { id: caseId } } }));
  const probe = useQuery({ queryKey: ["case", caseId, "intake-receipt"], queryFn: fetchReceipt, retry: false, staleTime: 0 });
  const m = useMutation({ mutationFn: fetchReceipt, onSuccess: (res) => openReceipt(res.data.download_url) });
  if (probe.isPending) {
    return (
      <p className="cc-sub cc-receipt" role="status">
        Đang kiểm tra giấy tiếp nhận…
      </p>
    );
  }
  const status = intakeReceiptStatus(probe.error);
  if (status === "not_generated" || status === "not_received") {
    return (
      <p className="cc-sub cc-receipt" role="status">
        {status === "not_generated"
          ? "Giấy tiếp nhận điện tử chưa phát hành. Bạn sẽ nhận thông báo khi cơ quan tiếp nhận phát hành giấy."
          : "Hồ sơ chưa được tiếp nhận nên chưa có giấy tiếp nhận."}
      </p>
    );
  }
  if (status === "error") {
    return (
      <div className="cc-receipt">
        <p className="field__error" role="alert">
          Chưa kiểm tra được giấy tiếp nhận: {errorMessage(probe.error)}
        </p>
        <Button size="sm" variant="secondary" onClick={() => void probe.refetch()}>
          Thử lại
        </Button>
      </div>
    );
  }
  return (
    <div className="cc-receipt">
      <Button size="sm" variant="secondary" icon={<FileText size={15} aria-hidden="true" />} onClick={() => m.mutate()} disabled={m.isPending}>
        {m.isPending ? "Đang lấy giấy tiếp nhận…" : "Tải giấy tiếp nhận"}
      </Button>
      {m.isError ? (
        <p className="field__error" role="alert">
          {intakeReceiptStatus(m.error) === "not_generated" ? "Giấy tiếp nhận điện tử chưa phát hành." : errorMessage(m.error)}
        </p>
      ) : null}
    </div>
  );
}

export function CaseAnchor({ anchor }: { anchor: CitizenCaseDetail["decision_anchor"] }) {
  const v = caseAnchorView(anchor);
  return (
    <section className="cd cc-side" aria-labelledby="cc-anchor">
      <h2 id="cc-anchor" className="cc-h3">
        Ghi mốc trên sổ cái điện tử
      </h2>
      <p className="cc-sub">
        Mỗi quyết định xử lý hồ sơ của bạn được ghi mốc trên sổ cái điện tử. Không ai sửa hay xoá được mốc đã ghi; bạn tự
        kiểm tra được bằng mã xác minh của từng mốc.
      </p>
      <div className="cc-code">
        <span className="lb">Mã xác minh</span>
        {v.verificationCode ? (
          <span className="mono cc-code__v">{v.verificationCode}</span>
        ) : (
          <Badge tone={v.tone}>{v.label}</Badge>
        )}
      </div>
      <Link href="/tra-cuu-ma-xac-minh" className="cc-link">
        Tra cứu mã xác minh
      </Link>
    </section>
  );
}

export function CaseRights({ c, caseId }: { c: CitizenCaseDetail; caseId: string }) {
  const client = useQueryClient();
  const [confirming, setConfirming] = useState(false);
  const withdraw = useMutation({
    mutationFn: () =>
      unwrap(api.transaction.POST("/cases/{id}/cancel", { params: { path: { id: caseId }, header: { "If-Match": String(c.version ?? "") } }, body: {} })),
    onSuccess: () => {
      setConfirming(false);
      void client.invalidateQueries({ queryKey: ["case", caseId] });
    },
  });
  return (
    <section className="cd cc-side" aria-labelledby="cc-rights">
      <h2 id="cc-rights" className="cc-h3">
        Quyền của bạn
      </h2>
      <ul className="cc-rights">
        <li>
          <Clock size={14} aria-hidden="true" />
          <span>
            Nếu hồ sơ bị xử lý quá thời hạn quy định, bạn có quyền <Link href="/phan-anh">gửi phản ánh</Link>.
          </span>
        </li>
        <li>
          <FileText size={14} aria-hidden="true" />
          <span>
            Nếu hồ sơ bị từ chối, bạn được nhận văn bản nêu rõ lý do và căn cứ pháp lý, và có quyền khiếu nại trong{" "}
            <strong>{COMPLAINT_WINDOW_DAYS} ngày</strong>.
          </span>
        </li>
        <li>
          <X size={14} aria-hidden="true" />
          <span>Bạn có thể rút hồ sơ khi hồ sơ còn ở bước lập hoặc chờ tiếp nhận.</span>
        </li>
      </ul>
      {canWithdraw(c.state) ? (
        confirming ? (
          <div className="cc-confirm" role="group" aria-label="Xác nhận rút hồ sơ">
            <p className="cc-sub">Rút hồ sơ {c.case_code}? Hồ sơ đã rút không xử lý tiếp; muốn giao dịch lại thì nộp hồ sơ mới.</p>
            <div className="cc-actions">
              <Button size="sm" onClick={() => withdraw.mutate()} disabled={withdraw.isPending}>
                {withdraw.isPending ? "Đang rút…" : "Xác nhận rút hồ sơ"}
              </Button>
              <Button size="sm" variant="secondary" onClick={() => setConfirming(false)}>
                Giữ hồ sơ
              </Button>
            </div>
          </div>
        ) : (
          <Button size="sm" variant="secondary" onClick={() => setConfirming(true)}>
            Rút hồ sơ
          </Button>
        )
      ) : null}
      {withdraw.isError ? (
        <p className="field__error" role="alert">
          {errorMessage(withdraw.error)}
        </p>
      ) : null}
    </section>
  );
}

"use client";

import { useMutation, useQueryClient } from "@tanstack/react-query";
import { Clock, FileText, X } from "lucide-react";
import Link from "next/link";
import { useState } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";
import { Badge, Button } from "@/design";
import { formatDate } from "@/lib/format";
import { COMPLAINT_WINDOW_DAYS, canWithdraw, caseAnchorView } from "./caseDetailView";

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

export function CaseAnchor() {
  const v = caseAnchorView(undefined);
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
    mutationFn: () => unwrap(api.transaction.POST("/cases/{id}/cancel", { params: { path: { id: caseId } }, body: {} })),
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

"use client";

import { useMutation, useQueryClient } from "@tanstack/react-query";
import { CircleCheck, PenLine } from "lucide-react";
import Link from "next/link";
import { useState } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";
import { Button, ButtonLink } from "@/design";
import { buildSignedObject, isSigningError, signatureInvalidText } from "@/features/signing/remoteSigning";
import { SigningPanel } from "@/features/signing/SigningPanel";
import { citizenSigningTransport } from "@/features/signing/transport";
import { useRemoteSigning } from "@/features/signing/useRemoteSigning";
import { formatDate, formatDateTime } from "@/lib/format";

type Detail = components["schemas"]["CitizenCaseDetail"];
type SubmitResult = components["schemas"]["CaseSubmitResult"];

/** Thân POST /cases/{id}/submit chưa có khối signature: đây là phần công dân ký (QT-C18a, docs/07 C-09). */
export const SUBMIT_BODY = { confirm_declaration: true } as const;

/** Đối tượng được ký của bước gửi: case.submit, target_version = null (không dùng If-Match). */
export function submitSignedObject(caseId: string) {
  return buildSignedObject({ actionCode: "case.submit", targetType: "transaction_case", targetId: caseId, ifMatch: null, body: SUBMIT_BODY });
}

function Submitted({ result, caseCode }: { result: SubmitResult | undefined; caseCode: string }) {
  const code = result?.case_code ?? caseCode;
  return (
    <div className="sb-done" role="status">
      <p className="sb-done__title">
        <CircleCheck size={18} aria-hidden="true" /> Đã gửi hồ sơ <span className="mono">{code}</span>
      </p>
      <dl className="sb-review">
        <div>
          <dt className="lb">Thời điểm gửi</dt>
          <dd className="vl tn">{formatDateTime(result?.submitted_at)}</dd>
        </div>
        <div>
          <dt className="lb">Nơi tiếp nhận</dt>
          <dd className="vl">{result?.assigned_branch?.name ?? "—"}</dd>
        </div>
        <div>
          <dt className="lb">Hạn xử lý bước hiện tại</dt>
          <dd className="vl tn">{formatDate(result?.current_step_due_at)}</dd>
        </div>
      </dl>
      <p className="cc-sub">Giấy biên nhận và tiến độ xử lý xem ở trang hồ sơ. Hệ thống gửi thông báo khi hồ sơ chuyển bước.</p>
      <div className="sb-actions">
        <ButtonLink href={`/ho-so/${encodeURIComponent(code)}`}>Xem hồ sơ</ButtonLink>
      </div>
    </div>
  );
}

/**
 * Ký số và gửi hồ sơ (docs/04 mục 3.6a, QT-SR9; docs/07 C-09 bước 5, C-18..C-20 làm giống hệt): công dân cam đoan,
 * hệ thống tạo yêu cầu ký từ xa, chờ xác nhận trên ứng dụng ký số, rồi gửi kèm chữ ký. Lỗi ký hay lỗi gửi đều giữ
 * nguyên hồ sơ nháp và cho ký lại. CẦN CHỐT: CC-189 — chữ ký của công dân khi nộp (đề xuất mặc định đang áp).
 */
export function CaseSubmitSigning({ detail, onBack }: { detail: Detail; onBack: () => void }) {
  const caseId = detail.id ?? "";
  const caseCode = detail.case_code ?? "";
  const client = useQueryClient();
  const signing = useRemoteSigning(citizenSigningTransport);
  const [confirmed, setConfirmed] = useState(false);
  const [touched, setTouched] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const mutation = useMutation({
    mutationFn: async () => {
      const signed = submitSignedObject(caseId);
      const signature = await signing.sign({ signed_object: signed, display_text: `Nộp hồ sơ ${caseCode}`.slice(0, 200) });
      return unwrap(
        api.transaction.POST("/cases/{id}/submit", {
          params: { path: { id: caseId }, header: { "Idempotency-Key": crypto.randomUUID() } },
          body: { ...SUBMIT_BODY, signature },
        }),
      );
    },
    onSuccess: () => {
      // Không làm mới chi tiết hồ sơ ở đây: màn khai chỉ nhận hồ sơ nháp; kết quả gửi hiện ngay bên dưới.
      void client.invalidateQueries({ queryKey: ["cases"] });
    },
    onError: (err: unknown) => {
      if (isSigningError(err)) {
        setSubmitError(null);
        return;
      }
      signing.reset();
      setSubmitError(signatureInvalidText(err, "citizen") ?? errorMessage(err));
    },
  });

  if (mutation.isSuccess) return <Submitted result={mutation.data.data} caseCode={caseCode} />;

  const waiting = signing.state.phase === "pending";
  const retry = signing.state.phase === "failed" || submitError !== null;
  function submit(): void {
    setTouched(true);
    setSubmitError(null);
    if (!confirmed) return;
    mutation.mutate();
  }
  return (
    <>
      <p className="cc-sub">
        Hồ sơ <span className="mono">{caseCode}</span> được ký bằng chữ ký số cá nhân qua ứng dụng ký số của nhà cung cấp dịch vụ
        chứng thực bạn đã đăng ký. Sau khi gửi, hồ sơ chuyển tới chi nhánh Văn phòng Đăng ký đất đai nơi có đất và không sửa
        được nữa.
      </p>
      <label className="sb-confirm">
        <input type="checkbox" checked={confirmed} disabled={mutation.isPending} onChange={(e) => setConfirmed(e.target.checked)} />
        <span>Tôi cam đoan thông tin đã khai và giấy tờ đã tải lên là đúng sự thật.</span>
      </label>
      {touched && !confirmed ? (
        <p className="field__error" role="alert">
          Đánh dấu cam đoan trước khi ký số và gửi.
        </p>
      ) : null}
      <SigningPanel
        state={signing.state}
        audience="citizen"
        sending={mutation.isPending}
        notRegisteredHint={
          <p>
            Đăng ký dịch vụ ký số từ xa với một nhà cung cấp dịch vụ chứng thực chữ ký số, hoặc nộp hồ sơ tại quầy của chi nhánh
            Văn phòng Đăng ký đất đai nơi có đất. Xem <Link href="/huong-dan" className="cc-link">hướng dẫn thủ tục</Link>.
          </p>
        }
      />
      {submitError ? (
        <p className="field__error" role="alert">
          {submitError} Hồ sơ vẫn là hồ sơ nháp.
        </p>
      ) : null}
      <div className="sb-actions">
        {waiting ? (
          <Button variant="secondary" onClick={signing.cancel}>
            Dừng chờ ký
          </Button>
        ) : (
          <Button variant="secondary" onClick={onBack} disabled={mutation.isPending}>
            Quay lại
          </Button>
        )}
        <Button onClick={submit} disabled={mutation.isPending}>
          <PenLine size={15} aria-hidden="true" />{" "}
          {mutation.isPending ? (signing.state.phase === "signed" ? "Đang gửi…" : "Đang chờ ký số…") : retry ? "Ký lại và gửi" : "Ký số và gửi hồ sơ"}
        </Button>
      </div>
    </>
  );
}

"use client";

import type { UseMutationResult } from "@tanstack/react-query";
import { errorMessage } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";
import { Button } from "@/design";
import { Precheck } from "../submit/SubmitPrice";
import { precheckGate } from "../submit/submitView";
import { savePartyErrorText } from "./parties";
import { ignoredFieldsText } from "./typeView";
import type { SaveResult } from "./useDraftSave";

type PrecheckResult = { data?: components["schemas"]["VerificationSummary"] };

interface SaveBarProps {
  save: { isPending: boolean; isError: boolean; error: unknown; data?: SaveResult };
  precheck: UseMutationResult<PrecheckResult, Error, void>;
  dirty: boolean;
  /** Chặn "Tiếp tục" vì lý do riêng của hình thức (ví dụ tổng phần nhận chưa đủ 100%). */
  blockReason?: string | null;
  onNext: () => void;
}

/** Cuối bước 2: lỗi máy chủ (nguyên câu), kết quả kiểm sơ bộ Điều 55 và hai nút lưu, tiếp tục. */
export function SaveBar({ save, precheck, dirty, blockReason, onNext }: SaveBarProps) {
  const gate = precheckGate(precheck.data?.data);
  return (
    <>
      {save.isError ? (
        <p className="field__error" role="alert">
          {savePartyErrorText(save.error)}
        </p>
      ) : null}
      {save.data && save.data.ignoredFields.length > 0 ? (
        <p className="cc-sub" role="status">
          {ignoredFieldsText(save.data.ignoredFields)}
        </p>
      ) : null}
      {precheck.isPending ? (
        <p className="cc-sub" role="status">
          Đang kiểm tra sơ bộ điều kiện…
        </p>
      ) : null}
      {precheck.isError ? (
        <p className="field__error" role="alert">
          Chưa kiểm tra sơ bộ được: {errorMessage(precheck.error)}
        </p>
      ) : null}
      {precheck.data?.data ? <Precheck summary={precheck.data.data} /> : null}
      {blockReason && precheck.isSuccess ? <p className="cc-sub st-block">{blockReason}</p> : null}
      <div className="sb-actions">
        <Button type="submit" variant={precheck.isSuccess && !dirty ? "secondary" : "primary"} disabled={save.isPending}>
          {save.isPending ? "Đang lưu…" : "Lưu nháp và kiểm tra điều kiện"}
        </Button>
        {precheck.isSuccess ? (
          <Button type="button" onClick={onNext} disabled={gate.blocked || dirty || Boolean(blockReason)}>
            Tiếp tục — Giấy tờ kèm theo
          </Button>
        ) : null}
      </div>
    </>
  );
}

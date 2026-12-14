"use client";

import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useRef } from "react";
import { api } from "@/api/client";
import { ApiError, unwrap } from "@/api/errors";
import { Button } from "@/design";
import { formatDate } from "@/lib/format";
import { isNetworkError, nextIdempotencyKey, receiveErrorText } from "../common/decisions";
import type { DecisionOutcome } from "../verify/DecisionDialogs";
import type { OfficerCaseDetail } from "./queries";

interface ReceiveButtonProps {
  detail: OfficerCaseDetail;
  onDone: (outcome: DecisionOutcome) => void;
}

const NETWORK_RETRIES = 2;
const NETWORK_RETRY_DELAY_MS = 800;

/**
 * "Tiếp nhận hồ sơ" (bước 2, docs/07 A-03, đề xuất T2.C12; CẦN CHỐT: CC-195 — tiếp nhận do cán bộ bấm hay tự động).
 * Gọi POST /admin/cases/{id}/receive với If-Match là version vừa đọc và Idempotency-Key (tuỳ chọn theo QT-RC1, web luôn
 * gửi), không thân (note tuỳ chọn), không khối chữ ký. Khoá mới cho mỗi lần cán bộ bấm; lần trước mất kết nối thì lần
 * thử lại (tự động hoặc bấm lại) dùng lại khoá cũ để máy chủ trả kết quả lần đầu thay vì 409. Thành công thì tải lại hồ sơ.
 */

export function ReceiveButton({ detail, onDone }: ReceiveButtonProps) {
  const qc = useQueryClient();
  const refresh = () => {
    void qc.invalidateQueries({ queryKey: ["admin", "case"] });
    void qc.invalidateQueries({ queryKey: ["admin", "cases"] });
    void qc.invalidateQueries({ queryKey: ["admin", "verifications"] });
  };
  const lastKey = useRef<string | null>(null);
  const m = useMutation({
    mutationFn: (idempotencyKey: string) =>
      unwrap(
        api.transaction.POST("/admin/cases/{id}/receive", {
          params: {
            path: { id: detail.id ?? "" },
            header: { "If-Match": String(detail.version ?? ""), "Idempotency-Key": idempotencyKey },
          },
        }),
      ),
    // Thử lại tự động chỉ khi mất kết nối, cùng biến (cùng khoá).
    retry: (count, e) => count < NETWORK_RETRIES && isNetworkError(e),
    retryDelay: NETWORK_RETRY_DELAY_MS,
    onSuccess: (res) => {
      refresh();
      const due = res.data?.current_step_due_at;
      onDone({
        title: `Đã tiếp nhận hồ sơ ${res.data?.case_code ?? detail.case_code ?? ""}`,
        lines: [
          "Hồ sơ chuyển sang trạng thái đã tiếp nhận, chờ cán bộ xác thực pháp lý nhận xử lý.",
          ...(due ? [`Hạn xử lý bước tiếp theo: ${formatDate(due)}.`] : []),
        ],
      });
    },
    onError: (e: unknown) => {
      // Hồ sơ vừa thay đổi ở nơi khác: tải lại để thấy trạng thái mới (docs/07 A-03).
      if (e instanceof ApiError && (e.code === "CONFLICT_STALE_VERSION" || e.code === "CASE_INVALID_TRANSITION")) refresh();
    },
  });
  return (
    <>
      <Button
        size="sm"
        disabled={m.isPending}
        onClick={() => {
          const key = nextIdempotencyKey(lastKey.current, m.error);
          lastKey.current = key;
          m.mutate(key);
        }}
      >
        {m.isPending ? "Đang tiếp nhận…" : "Tiếp nhận hồ sơ"}
      </Button>
      {m.isError ? (
        <p className="field__error" role="alert">
          {receiveErrorText(m.error)}
        </p>
      ) : null}
    </>
  );
}

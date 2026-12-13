"use client";

import { useMutation, useQueryClient } from "@tanstack/react-query";
import { api } from "@/api/client";
import { ApiError, unwrap } from "@/api/errors";
import { Button } from "@/design";
import { formatDate } from "@/lib/format";
import { receiveErrorText } from "../common/decisions";
import type { DecisionOutcome } from "../verify/DecisionDialogs";
import type { OfficerCaseDetail } from "./queries";

interface ReceiveButtonProps {
  detail: OfficerCaseDetail;
  onDone: (outcome: DecisionOutcome) => void;
}

/**
 * "Tiếp nhận hồ sơ" (bước 2, docs/07 A-03, đề xuất T2.C12; CẦN CHỐT: CC-195 — tiếp nhận do cán bộ bấm hay tự động).
 * Gọi POST /admin/cases/{id}/receive với If-Match là version vừa đọc, không thân (note tuỳ chọn), không khối chữ ký
 * (hợp đồng hiện không có Idempotency-Key và signature cho thao tác này). Thành công thì tải lại hồ sơ (received).
 */
export function ReceiveButton({ detail, onDone }: ReceiveButtonProps) {
  const qc = useQueryClient();
  const refresh = () => {
    void qc.invalidateQueries({ queryKey: ["admin", "case"] });
    void qc.invalidateQueries({ queryKey: ["admin", "cases"] });
    void qc.invalidateQueries({ queryKey: ["admin", "verifications"] });
  };
  const m = useMutation({
    mutationFn: () =>
      unwrap(
        api.transaction.POST("/admin/cases/{id}/receive", {
          params: { path: { id: detail.id ?? "" }, header: { "If-Match": String(detail.version ?? "") } },
        }),
      ),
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
      <Button size="sm" disabled={m.isPending} onClick={() => m.mutate()}>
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

"use client";

// Lời gọi transaction-service cho C-11 qua client sinh từ contracts/openapi/transaction-service.openapi.yaml.
// Service chưa hiện thực (docs/13 bảng G-NOT-YET, T3.2): chạy với MSW dựng đúng hợp đồng.
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "@/api/client";
import { ApiError, unwrap } from "@/api/errors";
import type { PaymentMethod } from "./paymentView";

export const RECEIPT_PAGE_SIZE = 10;

export function useCaseFees(caseId: string) {
  return useQuery({
    queryKey: ["case", caseId, "fees"],
    queryFn: () => unwrap(api.transaction.GET("/cases/{id}/fees", { params: { path: { id: caseId } } })),
    enabled: caseId !== "",
  });
}

/** Trạng thái tiền đặt cọc; hồ sơ chưa có khoản cọc thì máy chủ trả 404 — coi là "chưa có", không phải lỗi. */
export function useCaseEscrow(caseId: string) {
  return useQuery({
    queryKey: ["case", caseId, "escrow"],
    queryFn: async () => {
      try {
        return (await unwrap(api.transaction.GET("/cases/{id}/escrow", { params: { path: { id: caseId } } }))).data ?? null;
      } catch (e) {
        if (e instanceof ApiError && e.kind === "not_found") return null;
        throw e;
      }
    },
    enabled: caseId !== "",
  });
}

export function useReceipts() {
  return useQuery({
    queryKey: ["me", "receipts"],
    queryFn: () => unwrap(api.transaction.GET("/me/receipts", { params: { query: { page: 1, page_size: RECEIPT_PAGE_SIZE } } })),
  });
}

export async function receiptDownloadUrl(id: string): Promise<string> {
  const body = await unwrap(api.transaction.GET("/me/receipts/{id}/download", { params: { path: { id } } }));
  if (!body.data?.download_url) throw new ApiError(404, "Biên lai chưa có tệp để tải.");
  return body.data.download_url;
}

export function usePaymentOrder(orderId: string | null) {
  return useQuery({
    queryKey: ["payment-order", orderId],
    queryFn: () => unwrap(api.transaction.GET("/payment-orders/{id}", { params: { path: { id: orderId as string } } })),
    enabled: orderId !== null,
  });
}

export interface CreateOrderInput {
  caseId: string;
  feeItemIds: readonly string[];
  method: PaymentMethod;
  idempotencyKey: string;
}

/** POST /payment-orders, Idempotency-Key bắt buộc. */
export function useCreatePaymentOrder() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (i: CreateOrderInput) =>
      unwrap(
        api.transaction.POST("/payment-orders", {
          params: { header: { "Idempotency-Key": i.idempotencyKey } },
          body: { case_id: i.caseId, fee_item_ids: [...i.feeItemIds], method: i.method },
        }),
      ),
    onSuccess: (_res, i) => void qc.invalidateQueries({ queryKey: ["case", i.caseId, "fees"] }),
  });
}

export interface StartTransactionInput {
  orderId: string;
  channel: "atm_card" | "internet_banking" | "qr_code" | "e_wallet";
  returnUrl: string;
  idempotencyKey: string;
}

/** POST /payment-orders/{id}/transactions: khởi tạo lần nộp qua Cổng thanh toán Dịch vụ công quốc gia. */
export function useStartTransaction() {
  return useMutation({
    mutationFn: (i: StartTransactionInput) =>
      unwrap(
        api.transaction.POST("/payment-orders/{id}/transactions", {
          params: { path: { id: i.orderId }, header: { "Idempotency-Key": i.idempotencyKey } },
          body: { channel_name: i.channel, return_url: i.returnUrl },
        }),
      ),
  });
}

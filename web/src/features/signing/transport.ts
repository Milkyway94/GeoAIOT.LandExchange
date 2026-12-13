// Đường gọi tạo và đọc yêu cầu ký từ xa của document-service (docs/04 mục 3.6a).
// Công dân: /signing-requests; cán bộ: /admin/signing-requests. Không có nhánh ký giả (QT-SR8).
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { components as Doc } from "@/api/generated/document-service";
import type { SigningRequest, SigningRequestInput, SigningTransport } from "./remoteSigning";

type CreateBody = Doc["schemas"]["SigningRequestCreate"];

/**
 * Lược đồ SignedObjectInput.body sinh ra Record<string, never> (thiếu additionalProperties trong hợp đồng),
 * nên ép kiểu tại đây; nội dung gửi đi đúng đối tượng được ký của thao tác.
 */
function toBody(input: SigningRequestInput): CreateBody {
  return input as unknown as CreateBody;
}

function data(res: { data: SigningRequest }): SigningRequest {
  return res.data;
}

export const citizenSigningTransport: SigningTransport = {
  create: async (input, key) => {
    // Công dân không gửi binding_id (máy chủ trả 400).
    const { binding_id: _ignored, ...rest } = input;
    void _ignored;
    return data(
      await unwrap(api.document.POST("/signing-requests", { params: { header: { "Idempotency-Key": key } }, body: toBody(rest) })),
    );
  },
  get: async (id) => data(await unwrap(api.document.GET("/signing-requests/{id}", { params: { path: { id } } }))),
};

export const officerSigningTransport: SigningTransport = {
  create: async (input, key) =>
    data(await unwrap(api.document.POST("/admin/signing-requests", { params: { header: { "Idempotency-Key": key } }, body: toBody(input) }))),
  get: async (id) => data(await unwrap(api.document.GET("/admin/signing-requests/{id}", { params: { path: { id } } }))),
};

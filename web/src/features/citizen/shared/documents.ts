// Giấy tờ kèm theo hồ sơ (POST /cases/{id}/documents, document-service). Không có loại giấy tờ nhân thân:
// căn cước, hộ khẩu lấy từ VNeID (CLAUDE.md ràng buộc 8, BR-004).
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { CaseType } from "@/design";

export interface DocumentTypeInfo {
  code: string;
  name: string;
  /** Rỗng là áp cho mọi hình thức. */
  appliesTo: readonly CaseType[];
  isRequired: boolean;
  requiresDigitalSignature: boolean;
  requiresNotarization: boolean;
}

/**
 * Danh mục loại giấy tờ chép đúng dữ liệu khởi tạo của bảng document_type (db/document/migrations/V001__init.sql).
 * CẦN CHỐT: docs/07 mục 2 bảng "Endpoint ... chưa có" mục 4 — vùng công dân chưa có endpoint đọc danh mục thành phần
 * hồ sơ theo hình thức (chỉ có GET /admin/document-types của cổng quản trị). Khi có endpoint thì thay hằng này.
 */
export const DOCUMENT_TYPES: readonly DocumentTypeInfo[] = [
  { code: "certificate_scan", name: "Giấy chứng nhận quyền sử dụng đất (bản scan)", appliesTo: [], isRequired: true, requiresDigitalSignature: false, requiresNotarization: false },
  { code: "change_registration_form", name: "Đơn đề nghị đăng ký biến động", appliesTo: [], isRequired: true, requiresDigitalSignature: true, requiresNotarization: false },
  { code: "cadastral_extract", name: "Trích lục bản đồ địa chính", appliesTo: [], isRequired: true, requiresDigitalSignature: true, requiresNotarization: false },
  { code: "marital_status_cert", name: "Giấy xác nhận tình trạng hôn nhân", appliesTo: ["transfer", "gift"], isRequired: true, requiresDigitalSignature: true, requiresNotarization: false },
  { code: "delegation_deed", name: "Văn bản uỷ quyền đã công chứng", appliesTo: [], isRequired: false, requiresDigitalSignature: true, requiresNotarization: true },
  { code: "notarized_contract", name: "Hợp đồng đã công chứng", appliesTo: ["transfer", "gift", "mortgage", "lease"], isRequired: false, requiresDigitalSignature: true, requiresNotarization: true },
  { code: "mortgage_release", name: "Văn bản giải chấp", appliesTo: ["transfer", "gift"], isRequired: false, requiresDigitalSignature: true, requiresNotarization: false },
  { code: "inheritance_document", name: "Văn bản phân chia di sản thừa kế", appliesTo: ["inheritance"], isRequired: true, requiresDigitalSignature: true, requiresNotarization: true },
  { code: "death_certificate", name: "Giấy chứng tử của người để lại di sản", appliesTo: ["inheritance"], isRequired: true, requiresDigitalSignature: false, requiresNotarization: false },
  { code: "partial_area_sketch", name: "Bản vẽ hoặc trích đo phần diện tích thế chấp, cho thuê", appliesTo: ["mortgage", "lease"], isRequired: false, requiresDigitalSignature: false, requiresNotarization: false },
];

/** Mặc định của cột document_type.max_file_size_mb và allowed_mime_types. */
export const MAX_FILE_MB = 10;
export const ALLOWED_MIME: readonly string[] = ["application/pdf", "image/jpeg", "image/png"];

/** Từ khoá giấy tờ nhân thân không bao giờ được xuất hiện trong danh mục tải lên. */
const IDENTITY_WORDS = /căn cước|chứng minh nhân dân|hộ khẩu|CCCD|CMND/i;

export function documentTypesFor(caseType: CaseType): DocumentTypeInfo[] {
  return DOCUMENT_TYPES.filter(
    (d) => (d.appliesTo.length === 0 || d.appliesTo.includes(caseType)) && !IDENTITY_WORDS.test(d.name),
  );
}

export function documentTypeName(code: string): string {
  return DOCUMENT_TYPES.find((d) => d.code === code)?.name ?? code;
}

/** Kiểm tệp trước khi tải: lỗi báo tại chính dòng tệp đó (docs/07 C-09). */
export function validateFile(file: { size: number; type: string }): string | null {
  if (!ALLOWED_MIME.includes(file.type)) return "Sai định dạng. Chỉ nhận tệp PDF, JPG hoặc PNG.";
  if (file.size > MAX_FILE_MB * 1024 * 1024) return `Tệp quá dung lượng. Tối đa ${MAX_FILE_MB} MB.`;
  return null;
}

export async function uploadDocument(caseId: string, typeCode: string, file: File, supplementRequestId?: string) {
  const form = new FormData();
  form.append("document_type_code", typeCode);
  form.append("file", file);
  if (supplementRequestId) form.append("supplement_request_id", supplementRequestId);
  return unwrap(
    api.document.POST("/cases/{id}/documents", {
      params: { path: { id: caseId } },
      // Thân multipart dựng sẵn; openapi-fetch gửi nguyên FormData.
      body: form as unknown as { document_type_code: string; file: string },
      bodySerializer: (b) => b as unknown as FormData,
    }),
  );
}

// Giấy tờ kèm theo hồ sơ (POST /cases/{id}/documents, document-service). Danh mục thành phần hồ sơ đọc từ
// GET /document-types?case_type= (bảng document_type). Không có loại giấy tờ nhân thân: căn cước, hộ khẩu lấy
// từ VNeID (CLAUDE.md ràng buộc 8, BR-004) — lọc thêm ở giao diện để chắc chắn không hiện ô tải lên.
import { useQuery } from "@tanstack/react-query";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { isApiMocking } from "@/lib/env";
import type { components } from "@/api/generated/document-service";
import type { CaseType } from "@/design/status";

export type DocumentType = components["schemas"]["DocumentType"];

/** Giá trị mặc định của cột document_type.max_file_size_mb và allowed_mime_types khi chưa biết loại giấy tờ. */
export const MAX_FILE_MB = 10;
export const ALLOWED_MIME: readonly string[] = ["application/pdf", "image/jpeg", "image/png"];

/** Từ khoá giấy tờ nhân thân không bao giờ được xuất hiện trong danh mục tải lên. */
const IDENTITY_WORDS = /căn cước|chứng minh nhân dân|hộ khẩu|CCCD|CMND/i;

export function useDocumentTypes(caseType: CaseType | undefined) {
  return useQuery({
    queryKey: ["document-types", caseType],
    queryFn: async () => (await unwrap(api.document.GET("/document-types", { params: { query: { case_type: caseType as CaseType } } }))).data,
    enabled: caseType !== undefined,
    staleTime: 10 * 60 * 1000,
  });
}

/** Loại giấy tờ áp cho hình thức, đang dùng, không phải giấy tờ nhân thân; xếp theo sort_order. */
export function documentTypesFor(caseType: CaseType, types: readonly DocumentType[]): DocumentType[] {
  return types
    .filter(
      (d) =>
        d.is_active !== false &&
        (d.applies_to_case_types.length === 0 || d.applies_to_case_types.includes(caseType)) &&
        !IDENTITY_WORDS.test(d.name),
    )
    .sort((a, b) => (a.sort_order ?? 0) - (b.sort_order ?? 0));
}

export function documentTypeName(code: string, types: readonly DocumentType[] | undefined): string {
  return types?.find((d) => d.code === code)?.name ?? code;
}

function mimeLabel(mimes: readonly string[]): string {
  const names = mimes.map((m) => (m === "application/pdf" ? "PDF" : m === "image/jpeg" ? "JPG" : m === "image/png" ? "PNG" : m));
  return names.length > 1 ? `${names.slice(0, -1).join(", ")} hoặc ${names[names.length - 1]}` : names.join("");
}

/** Kiểm tệp trước khi tải theo giới hạn của loại giấy tờ (nếu biết); lỗi báo tại chính dòng tệp đó (docs/07 C-09). */
export function validateFile(file: { size: number; type: string }, type?: Pick<DocumentType, "allowed_mime_types" | "max_file_size_mb">): string | null {
  const allowed = type?.allowed_mime_types.length ? type.allowed_mime_types : ALLOWED_MIME;
  const maxMb = type?.max_file_size_mb ?? MAX_FILE_MB;
  if (!allowed.includes(file.type)) return `Sai định dạng. Chỉ nhận tệp ${mimeLabel(allowed)}.`;
  if (file.size > maxMb * 1024 * 1024) return `Tệp quá dung lượng. Tối đa ${maxMb} MB.`;
  return null;
}

/** Tệp chọn từ thiết bị (expo-document-picker): React Native gửi tệp theo uri, không có đối tượng File. */
export interface PickedFile {
  uri: string;
  name: string;
  type: string;
  size: number;
}

export async function uploadDocument(caseId: string, typeCode: string, file: PickedFile, supplementRequestId?: string) {
  if (isApiMocking()) {
    // Bộ giả lập không đọc được FormData của React Native: gửi mô tả tệp dạng JSON (xem src/mocks/handlers-citizen.ts).
    return unwrap(
      api.document.POST("/cases/{id}/documents", {
        params: { path: { id: caseId } },
        body: { document_type_code: typeCode, file: file.name },
        bodySerializer: () =>
          JSON.stringify({ document_type_code: typeCode, file: { name: file.name, size: file.size, type: file.type } }),
        headers: { "Content-Type": "application/json" },
      }),
    );
  }
  const form = new FormData();
  form.append("document_type_code", typeCode);
  // Phần tệp của React Native: { uri, name, type }.
  form.append("file", { uri: file.uri, name: file.name, type: file.type } as unknown as Blob);
  if (supplementRequestId) form.append("supplement_request_id", supplementRequestId);
  return unwrap(
    api.document.POST("/cases/{id}/documents", {
      params: { path: { id: caseId } },
      body: form as unknown as { document_type_code: string; file: string },
      bodySerializer: (b) => b as unknown as FormData,
    }),
  );
}

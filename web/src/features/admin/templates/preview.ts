// Logic thuần của "Xem thử" bản nháp mẫu thông báo (POST /admin/templates/{code}/drafts/{draft_id}/preview).
// Từ task T2.C5: thiếu giá trị cho placeholder trả 400 VALIDATION_FAILED, mỗi placeholder thiếu một phần tử
// details với field = sample_data.<placeholder>. Giao diện hiện lỗi ngay tại ô của placeholder đó.
import { ApiError, fieldErrors } from "@/api/errors";
import type { paths as NtPaths } from "@/api/generated/notification-service";

type PreviewPath = NtPaths["/admin/templates/{code}/drafts/{draft_id}/preview"]["post"];
export type PreviewBody = NonNullable<PreviewPath["requestBody"]>["content"]["application/json"];
export type PreviewChannel = NonNullable<PreviewBody["channel"]>;

export const SAMPLE_DATA_PREFIX = "sample_data.";

export const PREVIEW_CHANNEL_LABEL: Readonly<Record<PreviewChannel, string>> = {
  in_app: "Thông báo trong ứng dụng",
  email: "Thư điện tử",
  sms: "Tin nhắn SMS",
  zalo: "Zalo",
};

/** Lỗi theo placeholder từ phản hồi 400 VALIDATION_FAILED; lỗi khác trả rỗng. */
export function placeholderErrors(error: unknown): Readonly<Record<string, string>> {
  if (!(error instanceof ApiError) || error.status !== 400) return {};
  return fieldErrors(error, SAMPLE_DATA_PREFIX);
}

/** Lỗi chung (không gắn được vào ô nào): mọi lỗi trừ 400 đã gắn đủ vào ô. */
export function hasUnplacedError(error: unknown, placeholders: readonly string[]): boolean {
  if (!error) return false;
  const placed = placeholderErrors(error);
  const keys = Object.keys(placed);
  return keys.length === 0 || keys.some((k) => !placeholders.includes(k));
}

/** Thân yêu cầu: chỉ gửi giá trị của các placeholder đã khai; ô trống không gửi để máy chủ báo thiếu. */
export function buildPreviewBody(placeholders: readonly string[], values: Readonly<Record<string, string>>, channel: PreviewChannel): PreviewBody {
  const sample: Record<string, string> = {};
  for (const p of placeholders) {
    const v = (values[p] ?? "").trim();
    if (v) sample[p] = v;
  }
  return { sample_data: sample, channel };
}

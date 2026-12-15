// Mô hình màn A-21 Quản lý tin tức và thông báo (NewsAdmin.dc.html), task T4.7.
// Hợp đồng chỉ có ba trạng thái nháp, đã phát hành, đã thu hồi; "phát hành bởi người khác người soạn là bước duyệt"
// (QT-NW10, đề xuất đang áp; CẦN CHỐT: CC-225). Không dựng trạng thái "Chờ duyệt" vì API không có.
import type { components as Nt } from "@/api/generated/notification-service";
import type { BadgeTone } from "@/design";

export type NewsItem = Nt["schemas"]["NewsItem"];
export type NewsCategory = Nt["schemas"]["NewsCategory"];
export type NewsStatus = Nt["schemas"]["PublishableContentStatus"];

export const NEWS_CATEGORY_LABEL: Readonly<Record<NewsCategory, string>> = {
  announcement: "Thông báo của cơ quan",
  policy: "Văn bản mới",
  guide: "Hướng dẫn",
  price_notice: "Giá đất",
};

export const NEWS_STATUS_VIEW: Readonly<Record<NewsStatus, { label: string; tone: BadgeTone }>> = {
  draft: { label: "Nháp", tone: "m" },
  published: { label: "Đã phát hành", tone: "ok" },
  withdrawn: { label: "Đã thu hồi", tone: "e" },
};

/**
 * Lý do thu hồi theo artboard. CẦN CHỐT: CC-224 — danh mục lý do thu hồi chưa có endpoint; gửi nguyên văn ở `reason`,
 * `reason_code` để null.
 */
export const WITHDRAW_REASONS: readonly string[] = [
  "Sai sót nội dung — số liệu, số thửa, địa danh hoặc ngày sai so với văn bản gốc",
  "Hết hiệu lực — văn bản căn cứ đã bị thay thế hoặc bãi bỏ",
  "Phát hành sai quy trình — chưa đủ cấp duyệt hoặc sai đơn vị phát hành",
  "Theo yêu cầu của cơ quan có thẩm quyền",
];

/** Người soạn không tự phát hành được tin của chính mình (AC-006); máy chủ vẫn chặn ở tầng quyền. */
export function isOwnDraft(item: Pick<NewsItem, "drafted_by">, officerId: string | undefined): boolean {
  return Boolean(officerId && item.drafted_by?.id === officerId);
}

export interface NewsCounts {
  published: number;
  drafts: number;
  withdrawn: number;
}

export function countNews(items: readonly NewsItem[]): NewsCounts {
  return {
    published: items.filter((i) => i.status === "published").length,
    drafts: items.filter((i) => i.status === "draft").length,
    withdrawn: items.filter((i) => i.status === "withdrawn").length,
  };
}

/**
 * Ghim là thuộc tính của phiên bản (QT-NW13, hợp đồng T4.C3): `version_is_pinned` là ghim của phiên bản bản ghi mô tả
 * (với bản nháp: giá trị sẽ có hiệu lực khi phát hành); `is_pinned` là giá trị ĐANG HIỂN THỊ trên trang công khai.
 * CẦN CHỐT: T4.11-NEWS-PIN — artboard A-21 chưa vẽ ô ghim; giao diện chỉ thêm ô chọn trong hộp soạn và một dòng mô tả.
 */
export function pinNote(item: Pick<NewsItem, "status" | "is_pinned" | "version_is_pinned">): string | null {
  if (item.status === "draft") {
    return item.version_is_pinned ? "Phiên bản nháp này sẽ được ghim lên đầu trang tin khi phát hành." : null;
  }
  return item.is_pinned ? "Đang ghim lên đầu trang tin công khai." : null;
}

/** Giá trị ban đầu của ô ghim trong hộp soạn: sửa nháp theo phiên bản nháp, nháp mới của tin đã phát hành theo giá trị công khai. */
export function draftPinDefault(item: Pick<NewsItem, "status" | "is_pinned" | "version_is_pinned"> | undefined): boolean {
  if (!item) return false;
  return item.status === "draft" ? Boolean(item.version_is_pinned) : Boolean(item.is_pinned);
}

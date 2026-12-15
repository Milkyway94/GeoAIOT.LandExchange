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

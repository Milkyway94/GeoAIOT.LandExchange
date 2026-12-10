// Logic hiển thị tin (C-22, C-13, C-16): nhãn chuyên mục, ngày, tách thân bài thành mục.
// Hợp đồng NewsItem chưa nói định dạng `body` (xem báo cáo, Cần sửa hợp đồng): đọc như văn bản thuần,
// dòng bắt đầu bằng "## " là tiêu đề mục. Không bao giờ chèn HTML.
import type { components } from "@/api/generated/notification-service";
import type { BadgeTone } from "@/design";

export type NewsItem = components["schemas"]["NewsItem"];
export type NewsCategory = components["schemas"]["NewsCategory"];

/** Bốn chuyên mục theo enum news_category (db/notification). CẦN CHỐT: CC-117 — artboard có thêm chip không có trong enum. */
export const NEWS_CATEGORIES: readonly { value: NewsCategory; label: string; tone: BadgeTone }[] = [
  { value: "announcement", label: "Thông báo", tone: "i" },
  { value: "policy", label: "Chính sách", tone: "m" },
  { value: "guide", label: "Hướng dẫn", tone: "ok" },
  { value: "price_notice", label: "Giá đất", tone: "w" },
];

export function categoryView(c: NewsCategory | undefined | null): { label: string; tone: BadgeTone } {
  return NEWS_CATEGORIES.find((x) => x.value === c) ?? { label: "Tin", tone: "m" };
}

export interface ArticleSection {
  id: string;
  heading: string | null;
  paragraphs: string[];
}

/** Tách thân bài thành mục theo dòng "## ". Đoạn văn cách nhau bằng dòng trống. */
export function parseArticle(body: string | null | undefined): ArticleSection[] {
  if (!body) return [];
  const sections: ArticleSection[] = [];
  let current: ArticleSection = { id: "muc-0", heading: null, paragraphs: [] };
  let buffer: string[] = [];
  const flush = () => {
    const text = buffer.join(" ").trim();
    if (text) current.paragraphs = [...current.paragraphs, text];
    buffer = [];
  };
  for (const raw of body.split(/\r?\n/)) {
    const line = raw.trim();
    if (line.startsWith("## ")) {
      flush();
      if (current.heading !== null || current.paragraphs.length > 0) sections.push(current);
      current = { id: `muc-${sections.length + 1}`, heading: line.slice(3).trim(), paragraphs: [] };
    } else if (line === "") {
      flush();
    } else {
      buffer = [...buffer, line];
    }
  }
  flush();
  if (current.heading !== null || current.paragraphs.length > 0) sections.push(current);
  return sections;
}

/** Tin còn hiển thị trên cổng: đã công bố hoặc đã thu hồi (thu hồi vẫn mở được qua đường dẫn, kèm nhãn). */
export function isWithdrawn(n: NewsItem): boolean {
  return n.status === "withdrawn";
}

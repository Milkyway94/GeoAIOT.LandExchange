export type LegalKey = "dieu-khoan-su-dung" | "chinh-sach-bao-mat" | "xu-ly-du-lieu-ca-nhan";

/**
 * Ba văn bản trên artboard M-Legal. Nguồn: tin chuyên mục "policy" có slug cố định (docs/07 C-16), như cổng web.
 * CẦN CHỐT: LEGAL-SRC — slug ba văn bản là đề xuất của T1.10.
 * CẦN CHỐT: CC-134 — effective_from và pdf_url có thể null: không lấy ngày công bố thay ngày hiệu lực, ẩn nút tải PDF.
 */
export const LEGAL_DOCS: readonly { key: LegalKey; label: string }[] = [
  { key: "dieu-khoan-su-dung", label: "Điều khoản sử dụng" },
  { key: "chinh-sach-bao-mat", label: "Chính sách bảo mật" },
  { key: "xu-ly-du-lieu-ca-nhan", label: "Xử lý dữ liệu cá nhân" },
];

export function readLegalKey(v: string | undefined): LegalKey {
  return LEGAL_DOCS.find((d) => d.key === v)?.key ?? "dieu-khoan-su-dung";
}

export interface ArticleSection {
  id: string;
  heading: string | null;
  paragraphs: string[];
}

/** Thân văn bản dạng "## Tiêu đề" + đoạn văn (cùng quy ước cổng web, newsView.parseArticle). */
export function parseArticle(body: string | null | undefined): ArticleSection[] {
  if (!body) return [];
  const sections: ArticleSection[] = [];
  let current: ArticleSection = { id: "muc-0", heading: null, paragraphs: [] };
  let buffer: string[] = [];
  const flush = () => {
    const text = buffer.join(" ").trim();
    if (text) current = { ...current, paragraphs: [...current.paragraphs, text] };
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

/** "1. Phạm vi áp dụng" → số "1" và tiêu đề "Phạm vi áp dụng" (artboard đánh số trong ô vuông). */
export function splitHeading(h: string): { no: string | null; text: string } {
  const m = /^(\d+)[.)]\s*(.*)$/.exec(h);
  return m ? { no: m[1] ?? null, text: m[2] ?? h } : { no: null, text: h };
}

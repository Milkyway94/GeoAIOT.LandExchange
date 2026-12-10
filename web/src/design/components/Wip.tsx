import type { ReactNode } from "react";
import { WipBadge } from "./Badge";

/** Câu bắt buộc của dòng phạm vi (8.7a quy tắc 4). Không sửa. */
export const WIP_SCOPE_TEXT = "Ngoài phạm vi giai đoạn 1.";

interface WipBlockProps {
  title: string;
  /** Mô tả chức năng sẽ làm gì. Không được chứa chữ số (8.7a quy tắc 1). */
  description: string;
  icon?: ReactNode;
}

function assertNoDigits(text: string, where: string): void {
  if (/\d/.test(text)) {
    throw new Error(`Khối "đang phát triển" không được chứa con số (${where}): "${text}"`);
  }
}

/**
 * Khối "đang phát triển" dạng thẻ (8.7a). Không thao tác được: không có phần tử tương tác,
 * pointer-events:none, nền --bg, viền nét đứt, không bóng.
 */
export function WipBlock({ title, description, icon }: WipBlockProps) {
  assertNoDigits(title, "tiêu đề");
  assertNoDigits(description, "mô tả");
  return (
    <div className="wip wip--card" aria-disabled="true">
      <div className="wip__head">
        {icon ? (
          <span className="wip-ic" aria-hidden="true">
            {icon}
          </span>
        ) : null}
        <span className="wip-ti">{title}</span>
      </div>
      <div>
        <WipBadge />
      </div>
      <p className="wip-tx">{description}</p>
      <div className="wip-sc">{WIP_SCOPE_TEXT}</div>
    </div>
  );
}

interface WipInlineProps {
  title: string;
  icon?: ReactNode;
}

/** Biến thể nằm trong một dòng, dùng ở chân trang (8.7a). */
export function WipInline({ title, icon }: WipInlineProps) {
  assertNoDigits(title, "tiêu đề");
  return (
    <span className="wip-in" aria-disabled="true">
      {icon ? (
        <span className="wip-ic" aria-hidden="true">
          {icon}
        </span>
      ) : null}
      <span className="wip-ti">{title}</span>
      <WipBadge />
      <span className="wip-sc">{WIP_SCOPE_TEXT}</span>
    </span>
  );
}

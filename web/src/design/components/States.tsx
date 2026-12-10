import type { ReactNode } from "react";
import { Button } from "./Button";

interface LoadingStateProps {
  /** Nhãn cho trình đọc màn hình, ví dụ "Đang tải tin rao bán". */
  label: string;
  lines?: 2 | 3;
}

/** Trạng thái đang tải: khung xương tĩnh, không spinner trang trí. */
export function LoadingState({ label, lines = 3 }: LoadingStateProps) {
  return (
    <div className="state" role="status" aria-live="polite" aria-busy="true">
      <span className="sr-only">{label}</span>
      <span className="skeleton skeleton--w80" aria-hidden="true" />
      <span className="skeleton skeleton--w60" aria-hidden="true" />
      {lines === 3 ? <span className="skeleton skeleton--w40" aria-hidden="true" /> : null}
    </div>
  );
}

interface EmptyStateProps {
  /** Một dòng nêu không có dữ liệu. */
  title: string;
  /** Một dòng giải thích vì sao. */
  reason: string;
  /** Tối đa một hành động gợi ý (UI-17). */
  action?: ReactNode;
}

/** Trạng thái rỗng (UI-17): không ảnh minh hoạ, tối đa một hành động. */
export function EmptyState({ title, reason, action }: EmptyStateProps) {
  return (
    <div className="state">
      <p className="state__title">{title}</p>
      <p className="state__text">{reason}</p>
      {action ? <div className="state__action">{action}</div> : null}
    </div>
  );
}

interface ErrorStateProps {
  /** Tên khối không tải được, ví dụ "Tin rao bán mới". */
  blockName: string;
  message?: string;
  onRetry?: () => void;
}

/** Lỗi của một khối (UI-18): nêu khối nào lỗi, có nút thử lại, không làm sập khối khác. */
export function ErrorState({ blockName, message, onRetry }: ErrorStateProps) {
  return (
    <div className="state state--error" role="alert">
      <p className="state__title">Không tải được khối “{blockName}”</p>
      <p className="state__text">
        {message ?? "Máy chủ chưa trả về dữ liệu. Các phần khác của trang vẫn dùng được."}
      </p>
      {onRetry ? (
        <div className="state__action">
          <Button variant="secondary" size="sm" onClick={onRetry}>
            Thử lại
          </Button>
        </div>
      ) : null}
    </div>
  );
}

interface ForbiddenStateProps {
  /** Việc cần quyền, ví dụ "xem danh sách hồ sơ giao dịch". */
  what: string;
  reason?: string;
  action?: ReactNode;
}

const DEFAULT_FORBIDDEN_REASON =
  "Quyền và phạm vi dữ liệu do đơn vị quản lý tài khoản cấp. Nếu cần quyền này, đề nghị lãnh đạo đơn vị hoặc quản trị hệ thống rà soát lại.";

/**
 * Không có quyền. Chỉ là thể hiện; quyền thực thi ở backend (8.6 F7).
 * Không tiết lộ dữ liệu có tồn tại hay không.
 */
export function ForbiddenState({ what, reason = DEFAULT_FORBIDDEN_REASON, action }: ForbiddenStateProps) {
  return (
    <div className="state state--forbidden" role="alert">
      <p className="state__title">Bạn không có quyền {what}</p>
      <p className="state__text">{reason}</p>
      {action ? <div className="state__action">{action}</div> : null}
    </div>
  );
}

import { ChevronLeft, ChevronRight } from "lucide-react";

interface PaginationProps {
  page: number;
  totalPages: number;
  onChange: (page: number) => void;
  label?: string;
}

/** Danh sách số trang cần hiện: trang đầu, trang cuối và hai trang quanh trang hiện tại. */
export function pageWindow(page: number, totalPages: number): (number | "gap")[] {
  const set = new Set<number>([1, totalPages, page - 1, page, page + 1]);
  const pages = [...set].filter((p) => p >= 1 && p <= totalPages).sort((a, b) => a - b);
  return pages.flatMap((p, i) => {
    const prev = pages[i - 1];
    return prev !== undefined && p - prev > 1 ? (["gap", p] as const) : ([p] as const);
  });
}

/** Phân trang phía máy chủ (UI-01). Không hiện khi chỉ có một trang. */
export function Pagination({ page, totalPages, onChange, label = "Phân trang" }: PaginationProps) {
  if (totalPages <= 1) return null;
  return (
    <nav className="pager" aria-label={label}>
      <button
        type="button"
        className="pager__btn"
        onClick={() => onChange(page - 1)}
        disabled={page <= 1}
        aria-label="Trang trước"
      >
        <ChevronLeft size={15} aria-hidden="true" />
      </button>
      {pageWindow(page, totalPages).map((p, i) =>
        p === "gap" ? (
          <span key={`gap-${i}`} className="pager__gap" aria-hidden="true">
            …
          </span>
        ) : (
          <button
            key={p}
            type="button"
            className={p === page ? "pager__btn tn pager__btn--on" : "pager__btn tn"}
            aria-current={p === page ? "page" : undefined}
            onClick={() => onChange(p)}
          >
            {p}
          </button>
        ),
      )}
      <button
        type="button"
        className="pager__btn"
        onClick={() => onChange(page + 1)}
        disabled={page >= totalPages}
        aria-label="Trang sau"
      >
        <ChevronRight size={15} aria-hidden="true" />
      </button>
    </nav>
  );
}

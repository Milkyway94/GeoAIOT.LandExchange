import type { ReactNode } from "react";
import { EmptyState, ErrorState, LoadingState } from "./States";

export interface Column<Row> {
  key: string;
  header: string;
  /** Số căn phải và dùng chữ số thẳng cột (8.5). */
  numeric?: boolean;
  render: (row: Row) => ReactNode;
}

interface DataTableProps<Row> {
  caption: string;
  columns: readonly Column<Row>[];
  rows: readonly Row[] | undefined;
  rowKey: (row: Row) => string;
  isLoading?: boolean;
  error?: string | null;
  onRetry?: () => void;
  empty: { title: string; reason: string; action?: ReactNode };
  /** Tổng số bản ghi từ máy chủ (PageMeta.total_items). */
  totalItems?: number;
  unitLabel?: string;
  dense?: boolean;
}

const numberFormat = new Intl.NumberFormat("vi-VN");

/**
 * Bảng dữ liệu (UI-01, phần nền): tiêu đề dính, đường kẻ --bd2, số căn phải,
 * đủ ba trạng thái đang tải, rỗng, lỗi; hiển thị tổng số bản ghi.
 */
export function DataTable<Row>({
  caption,
  columns,
  rows,
  rowKey,
  isLoading,
  error,
  onRetry,
  empty,
  totalItems,
  unitLabel = "bản ghi",
  dense,
}: DataTableProps<Row>) {
  if (isLoading) return <LoadingState label={`Đang tải ${caption.toLowerCase()}`} />;
  if (error) return <ErrorState blockName={caption} message={error} onRetry={onRetry} />;
  if (!rows || rows.length === 0) return <EmptyState {...empty} />;

  return (
    <div>
      <div className="table-wrap">
        <table className={dense ? "table table--dense" : "table"}>
          <caption className="sr-only">{caption}</caption>
          <thead>
            <tr>
              {columns.map((c) => (
                <th key={c.key} scope="col" className={c.numeric ? "num" : undefined}>
                  {c.header}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => (
              <tr key={rowKey(row)} className="tr">
                {columns.map((c) => (
                  <td key={c.key} className={c.numeric ? "num" : undefined}>
                    {c.render(row)}
                  </td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <div className="table__foot tn">
        Hiển thị {numberFormat.format(rows.length)}
        {totalItems !== undefined ? ` / ${numberFormat.format(totalItems)}` : ""} {unitLabel}
      </div>
    </div>
  );
}

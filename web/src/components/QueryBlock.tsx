"use client";

import type { UseQueryResult } from "@tanstack/react-query";
import type { ReactNode } from "react";
import { ApiError, errorMessage } from "@/api/errors";
import { EmptyState, ErrorState, ForbiddenState, LoadingState } from "@/design";

interface QueryBlockProps<T> {
  query: UseQueryResult<T>;
  /** Tên khối, dùng trong thông báo đang tải và lỗi. */
  blockName: string;
  /** Rỗng khi hàm trả true. */
  isEmpty?: (data: T) => boolean;
  empty?: { title: string; reason: string; action?: ReactNode };
  forbiddenWhat?: string;
  children: (data: T) => ReactNode;
}

/**
 * Chọn một trong năm trạng thái của một khối: đang tải, lỗi, không có quyền, rỗng, bình thường.
 * Lỗi của khối này không làm sập các khối khác (UI-18).
 */
export function QueryBlock<T>({
  query,
  blockName,
  isEmpty,
  empty,
  forbiddenWhat,
  children,
}: QueryBlockProps<T>) {
  if (query.isPending) return <LoadingState label={`Đang tải ${blockName.toLowerCase()}`} />;
  if (query.isError) {
    const err = query.error;
    if (err instanceof ApiError && err.kind === "forbidden") {
      return <ForbiddenState what={forbiddenWhat ?? `xem khối “${blockName}”`} />;
    }
    return <ErrorState blockName={blockName} message={errorMessage(err)} onRetry={() => void query.refetch()} />;
  }
  if (isEmpty && empty && isEmpty(query.data)) return <EmptyState {...empty} />;
  return <>{children(query.data)}</>;
}

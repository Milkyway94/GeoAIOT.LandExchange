"use client";

import type { UseQueryResult } from "@tanstack/react-query";
import { usePathname } from "next/navigation";
import type { ReactNode } from "react";
import { ApiError } from "@/api/errors";
import { ButtonLink, ForbiddenState } from "@/design";
import { QueryBlock } from "@/components/QueryBlock";

/** Lý do không có quyền ở vùng công dân: không tiết lộ dữ liệu có tồn tại hay không (docs/06 mục 7.1). */
export const CITIZEN_FORBIDDEN_REASON =
  "Dữ liệu này không thuộc tài khoản của bạn hoặc bạn chưa được uỷ quyền. Nếu bạn là người được uỷ quyền, kiểm tra văn bản uỷ quyền còn hiệu lực trong mục Tài khoản.";

export function isUnauthorized(error: unknown): boolean {
  return error instanceof ApiError && error.kind === "unauthorized";
}

/** Phiên hết hạn giữa chừng (401): đưa về đăng nhập VNeID kèm đường quay lại. */
export function SessionExpiredState() {
  const pathname = usePathname();
  return (
    <ForbiddenState
      what="xem nội dung này khi chưa đăng nhập"
      reason="Phiên đăng nhập đã hết hạn. Đăng nhập lại bằng VNeID để tiếp tục; dữ liệu đã lưu không bị mất."
      action={
        <ButtonLink href={`/dang-nhap?quay_lai=${encodeURIComponent(pathname)}`} size="sm">
          Đăng nhập lại bằng VNeID
        </ButtonLink>
      }
    />
  );
}

interface CitizenBlockProps<T> {
  query: UseQueryResult<T>;
  blockName: string;
  forbiddenWhat: string;
  isEmpty?: (data: T) => boolean;
  empty?: { title: string; reason: string; action?: ReactNode };
  children: (data: T) => ReactNode;
}

/** Năm trạng thái của một khối ở vùng công dân; thêm nhánh phiên hết hạn và lời giải thích không có quyền cho công dân. */
export function CitizenBlock<T>({ query, blockName, forbiddenWhat, isEmpty, empty, children }: CitizenBlockProps<T>) {
  if (query.isError && isUnauthorized(query.error)) return <SessionExpiredState />;
  if (query.isError && query.error instanceof ApiError && query.error.kind === "forbidden") {
    return <ForbiddenState what={forbiddenWhat} reason={CITIZEN_FORBIDDEN_REASON} />;
  }
  return (
    <QueryBlock query={query} blockName={blockName} forbiddenWhat={forbiddenWhat} isEmpty={isEmpty} empty={empty}>
      {children}
    </QueryBlock>
  );
}

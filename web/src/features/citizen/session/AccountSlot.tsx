"use client";
import "../citizen.css";

import { UserRound } from "lucide-react";
import Link from "next/link";
import { ButtonLink } from "@/design";
import { initials, useCitizenSession, useMe } from "./useCitizenSession";

/**
 * Khối người dùng ở góc phải đầu trang (docs/07 mục 2: Tài khoản vào từ khối này).
 * Chưa đăng nhập thì chỉ có nút "Đăng nhập bằng VNeID" (CLAUDE.md ràng buộc 4); không có đăng ký, mật khẩu.
 */
export function AccountSlot() {
  const session = useCitizenSession();
  const me = useMe(Boolean(session.data));
  if (!session.data) {
    return (
      <ButtonLink href="/dang-nhap" size="sm" icon={<UserRound size={15} aria-hidden="true" />}>
        Đăng nhập bằng VNeID
      </ButtonLink>
    );
  }
  const name = me.data?.data?.full_name;
  return (
    <Link href="/tai-khoan" className="ct-user" aria-label={name ? `Tài khoản của ${name}` : "Tài khoản"}>
      <span className="ct-user__avatar" aria-hidden="true">
        {initials(name)}
      </span>
      <span className="ct-user__text">
        <span className="ct-user__name">{name ?? "Tài khoản"}</span>
        <span className="ct-user__role">Công dân</span>
      </span>
    </Link>
  );
}

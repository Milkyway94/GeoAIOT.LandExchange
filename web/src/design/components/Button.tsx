import Link from "next/link";
import type { AnchorHTMLAttributes, ButtonHTMLAttributes, ReactNode } from "react";

export type ButtonVariant = "primary" | "secondary";
export type ButtonSize = "sm" | "md" | "lg" | "mobile";

interface CommonProps {
  variant?: ButtonVariant;
  size?: ButtonSize;
  icon?: ReactNode;
  children: ReactNode;
}

function classes(variant: ButtonVariant, size: ButtonSize, extra?: string): string {
  return ["btn", `btn--${variant}`, size === "md" ? "" : `btn--${size}`, extra ?? ""]
    .filter(Boolean)
    .join(" ");
}

export type ButtonProps = CommonProps & ButtonHTMLAttributes<HTMLButtonElement>;

/** Nút hành động (docs/08 mục 8.5). Accent không dùng cho nút; hành động chính dùng --pri. */
export function Button({
  variant = "primary",
  size = "md",
  icon,
  children,
  className,
  type = "button",
  ...rest
}: ButtonProps) {
  return (
    <button type={type} className={classes(variant, size, className)} {...rest}>
      {icon}
      {children}
    </button>
  );
}

export type ButtonLinkProps = CommonProps &
  Omit<AnchorHTMLAttributes<HTMLAnchorElement>, "href"> & { href: string };

/** Liên kết trông như nút, dùng khi hành động là điều hướng. */
export function ButtonLink({
  variant = "primary",
  size = "md",
  icon,
  children,
  className,
  href,
  ...rest
}: ButtonLinkProps) {
  return (
    <Link href={href} className={classes(variant, size, className)} {...rest}>
      {icon}
      {children}
    </Link>
  );
}

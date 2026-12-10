/**
 * Ô biểu tượng hệ thống ở góc thanh điều hướng — ngoại lệ gradient đã có trong thiết kế (8.1).
 * Không phải quốc huy hay logo cơ quan (8.6 F8).
 */
export function BrandMark({ size = 36 }: { size?: 32 | 36 }) {
  const icon = size === 36 ? 18 : 16;
  return (
    <span className={`brand-mark brand-mark--${size}`} aria-hidden="true">
      <svg
        width={icon}
        height={icon}
        viewBox="0 0 24 24"
        fill="none"
        stroke="currentColor"
        strokeWidth="2"
        strokeLinecap="round"
        strokeLinejoin="round"
      >
        <path d="M3 21h18" />
        <path d="M5 21V7l7-4 7 4v14" />
        <path d="M9 21v-4h6v4" />
      </svg>
    </span>
  );
}

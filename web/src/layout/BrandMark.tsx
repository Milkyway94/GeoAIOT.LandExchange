/**
 * Biểu trưng sàn ở góc đầu trang / thanh điều hướng — dùng ảnh Huy hiệu quốc gia Việt Nam do người dùng cung cấp
 * (Huy hiệu quốc gia Việt Nam vàng đỏ.png), đã tách nền trong suốt và thu nhỏ còn 192px.
 * Không tự vẽ quốc huy/logo cơ quan (8.6 F8); muốn đổi thì thay tệp web/public/images/quoc-huy-viet-nam.png.
 */
export function BrandMark({ size = 36 }: { size?: 32 | 36 }) {
  return (
    <span className={`brand-mark brand-mark--${size}`} aria-hidden="true">
      {/* eslint-disable-next-line @next/next/no-img-element -- ảnh tĩnh nội bộ, không cần bộ tối ưu ảnh */}
      <img
        className="brand-mark__emblem"
        src="/images/quoc-huy-viet-nam.png"
        alt=""
        width={size}
        height={size}
      />
    </span>
  );
}

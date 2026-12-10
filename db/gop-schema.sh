#!/usr/bin/env bash
# Sinh lại specs/schema.sql bằng cách nối các migration theo thứ tự ở
# db/thu-tu-nap.txt. specs/schema.sql là bản gộp chỉ để đọc và để hai script
# kiem-tra-ten.py, kiem-tra-doi-chieu.py đối chiếu; nguồn chuẩn là db/.
# Chạy lại sau mỗi lần sửa migration, rồi commit cả hai.
set -euo pipefail

DB_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT="$DB_DIR/../specs/schema.sql"

{
  cat <<'EOF'
-- =============================================================================
-- Sàn giao dịch đất đai thành phố Cần Thơ
-- Lược đồ cơ sở dữ liệu PostgreSQL 16 + PostGIS 3.4 — BẢN GỘP, SINH TỰ ĐỘNG
--
-- KHÔNG SỬA TAY TỆP NÀY. Nguồn chuẩn của lược đồ là các migration trong db/,
-- mỗi service một schema (task T0.3, ADR-001, D-03). Tệp này là các migration
-- nối lại theo thứ tự nạp ở db/thu-tu-nap.txt, sinh bằng db/gop-schema.sh.
-- Nạp tệp này vào một cơ sở dữ liệu trống cho cùng kết quả với db/nap-thu.sh.
--
-- Khớp với docs/03-mo-hinh-du-lieu.md. Tên bảng, tên trường tiếng Anh
-- snake_case; mô tả tiếng Việt. Khoá chính uuid sinh theo UUID v7 ở tầng ứng
-- dụng; gen_random_uuid() chỉ là mặc định dự phòng cho bản ghi do job nền hoặc
-- câu SQL thủ công tạo.
-- =============================================================================
EOF
  while IFS= read -r line; do
    case "$line" in ''|'#'*) continue ;; esac
    printf '\n-- >>>>>>>>>>>>>>>>>>>> nguồn: db/%s\n\n' "$line"
    cat "$DB_DIR/$line"
  done < "$DB_DIR/thu-tu-nap.txt"
  cat <<'EOF'

-- =============================================================================
-- Hết lược đồ. Phần dữ liệu nạp bằng tệp riêng và dữ liệu theo tỉnh: xem
-- db/README.md mục "Dữ liệu không nằm trong migration".
-- =============================================================================
EOF
} > "$OUT"

echo "Đã ghi $(realpath --relative-to="$DB_DIR/.." "$OUT")"

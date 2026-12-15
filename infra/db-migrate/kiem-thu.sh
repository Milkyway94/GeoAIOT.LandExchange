#!/usr/bin/env bash
# "$([[ điều kiện ]]; echo $?)" là chủ ý: lấy mã của chính điều kiện làm kết quả phép thử.
# shellcheck disable=SC2319
# Kiểm thử ảnh gddd/db-migrate (task T4.19) trên PostgreSQL 16 + PostGIS thật trong Docker:
#   1. CSDL trống: nạp đủ mọi tệp của db/thu-tu-nap.txt (cùng số tệp db/nap-thu.sh nạp); specs/kiem-thu-rang-buoc.sql
#      ra đúng số ERROR kỳ vọng (.github/scripts/dem-loi-rang-buoc.py đọc số trong specs/kiem-thu-rang-buoc.md);
#   2. chạy lần hai: không nạp tệp nào, bảng theo dõi không đổi;
#   3. thêm một tệp migration GIẢ LẬP vào bản sao db/: chỉ nạp đúng tệp đó;
#   4. sửa nội dung một tệp đã nạp: từ chối (thoát khác 0), không nạp gì.
# Dùng (từ gốc kho): bash infra/db-migrate/kiem-thu.sh [tên ảnh, mặc định dựng gddd/db-migrate:kiem-thu]
# Tài nguyên tạo ra (container, mạng, ảnh nếu tự dựng, thư mục tạm) đều dọn khi thoát.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
NAME="${T_PREFIX:-t419}"
PG="${NAME}-pg"
NET="${NAME}-net"
IMAGE="${1:-}"
BUILT=""
WORK="$(mktemp -d)"
PG_IMAGE=postgis/postgis:16-3.4
FAILS=0

cleanup() {
  docker rm -f "$PG" >/dev/null 2>&1 || true
  docker network rm "$NET" >/dev/null 2>&1 || true
  [[ -n "$BUILT" ]] && docker rmi "$BUILT" >/dev/null 2>&1 || true
  rm -rf "$WORK"
}
trap cleanup EXIT

check() {
  if [[ "$2" == 0 ]]; then echo "[ĐẠT] $1"; else echo "[LỖI] $1${3:+ — $3}"; FAILS=$((FAILS + 1)); fi
}

if [[ -z "$IMAGE" ]]; then
  IMAGE=gddd/db-migrate:kiem-thu
  docker build -q -f "$ROOT/infra/db-migrate/Dockerfile" -t "$IMAGE" "$ROOT" >/dev/null
  BUILT="$IMAGE"
fi

docker network create "$NET" >/dev/null
docker run -d --name "$PG" --network "$NET" -e POSTGRES_PASSWORD=gia-lap-kiem-thu -e POSTGRES_DB=sandat "$PG_IMAGE" >/dev/null
for _ in $(seq 1 60); do
  docker exec "$PG" pg_isready -h 127.0.0.1 -U postgres -d sandat >/dev/null 2>&1 && break
  sleep 1
done
docker exec "$PG" pg_isready -h 127.0.0.1 -U postgres -d sandat >/dev/null

# Mật khẩu GIẢ LẬP, chỉ sống trong container kiểm thử.
ENV_ARGS=(-e PGHOST="$PG" -e PGUSER=postgres -e PGPASSWORD=gia-lap-kiem-thu -e PGDATABASE=sandat -e PGSSLMODE=disable
  -e GEO_TILE_PG_PASSWORD=gia-lap-geo-tile)
for svc in IDENTITY LAND_PARCEL TRANSACTION PRICING BLOCKCHAIN NOTIFICATION REPORTING DOCUMENT INTEGRATION_GATEWAY; do
  ENV_ARGS+=(-e "SVC_${svc}_PG_PASSWORD=gia-lap-${svc,,}")
done

# Chạy ảnh tách rời rồi hỏi trạng thái có hạn chờ, như infra/compose/scripts/chay-init.sh: dockerd của máy dev có lúc mất
# sự kiện thoát (container báo Up mà không còn tiến trình), "docker run" gắn đầu ra khi đó treo vô hạn. Trường hợp đó
# chỉ coi là thành công khi nhật ký kết thúc bằng dòng "gddd-migrate: xong." (công cụ chỉ in dòng này khi thoát 0).
RUN_TIMEOUT="${RUN_TIMEOUT:-300}"
run_migrate() {
  local id status code deadline=$((SECONDS + RUN_TIMEOUT)) stale=0 rc=124
  id=$(docker run -d --network "$NET" --read-only --tmpfs /tmp "${ENV_ARGS[@]}" "$@" "$IMAGE")
  while (( SECONDS < deadline )); do
    read -r status code < <(docker inspect -f '{{.State.Status}} {{.State.ExitCode}}' "$id") || true
    if [[ "$status" == exited || "$status" == dead ]]; then rc=$code; break; fi
    if [[ -z "$(docker top "$id" -o pid 2>/dev/null | tail -n +2)" ]] \
      && grep -qx 'gddd-migrate: xong\.' < <(docker logs "$id" 2>&1 | tail -1); then
      stale=$((stale + 1))
      if (( stale >= 3 )); then echo "(cảnh báo: dockerd mất sự kiện thoát, kết luận theo nhật ký)"; rc=0; break; fi
    fi
    sleep 1
  done
  docker logs "$id" 2>&1
  docker rm -f "$id" >/dev/null 2>&1 || true
  return "$rc"
}
sql() { docker exec -i "$PG" psql -X -At -U postgres -d sandat -c "$1"; }
expected_files=$(grep -cvE '^(#|$)' "$ROOT/db/thu-tu-nap.txt")

# 1. CSDL trống
run_migrate > "$WORK/lan1.txt" 2>&1 && rc=0 || rc=$?
check "lần 1 thoát 0" "$rc" "$(tail -3 "$WORK/lan1.txt")"
n=$(sql "SELECT count(*) FROM public.gddd_schema_migration WHERE kind = 'versioned'")
check "lần 1 nạp $expected_files tệp versioned (bằng số dòng không chú thích của db/thu-tu-nap.txt, như db/nap-thu.sh)" \
  "$([[ "$n" == "$expected_files" ]]; echo $?)" "có $n"
n=$(sql "SELECT count(*) FROM public.gddd_schema_migration WHERE kind = 'repeatable'")
check "lần 1 nạp 2 tệp geo-tile" "$([[ "$n" == 2 ]]; echo $?)" "có $n"
n=$(sql "SELECT count(*) FROM pg_authid WHERE (rolname LIKE 'svc\_%' OR rolname = 'geo_tile_reader') AND rolpassword LIKE 'SCRAM-SHA-256\$%'")
check "mười tài khoản (9 svc_*, geo_tile_reader) có mật khẩu SCRAM" "$([[ "$n" == 10 ]]; echo $?)" "có $n"
before=$(sql "SELECT md5(string_agg(kind || file || sha256 || applied_at::text, ',' ORDER BY kind, file)) FROM public.gddd_schema_migration")

docker exec -i "$PG" psql -X -U postgres -d sandat < "$ROOT/specs/kiem-thu-rang-buoc.sql" > "$WORK/rang-buoc.txt" 2>&1 || true
(cd "$ROOT" && python3 -I .github/scripts/dem-loi-rang-buoc.py "$WORK/rang-buoc.txt" > "$WORK/dem.txt") && rc=0 || rc=$?
check "specs/kiem-thu-rang-buoc.sql ra đúng số ERROR kỳ vọng" "$rc" "$(tail -2 "$WORK/dem.txt")"
tail -2 "$WORK/dem.txt"

# 2. Chạy lần hai: không làm gì với lược đồ. (Kiểm thử ràng buộc chạy trong giao dịch tự hoàn tác, không đổi bảng theo dõi.)
run_migrate > "$WORK/lan2.txt" 2>&1 && rc=0 || rc=$?
check "lần 2 thoát 0" "$rc" "$(tail -3 "$WORK/lan2.txt")"
check "lần 2 không nạp tệp nào" "$(! grep -q '^== nạp' "$WORK/lan2.txt"; echo $?)" "$(grep '^== nạp' "$WORK/lan2.txt" | head -3)"
check "lần 2 báo nạp mới 0" "$(grep -q 'nạp mới 0\.' "$WORK/lan2.txt"; echo $?)"
after=$(sql "SELECT md5(string_agg(kind || file || sha256 || applied_at::text, ',' ORDER BY kind, file)) FROM public.gddd_schema_migration")
check "lần 2 bảng theo dõi không đổi" "$([[ "$before" == "$after" ]]; echo $?)"

# 2b. DỮ LIỆU GIẢ LẬP (như chart ở dev): nạp một lần, lần sau bỏ qua.
SEED_ARGS=(-e GDDD_SEED_DEV_DATA=true -e GDDD_NATIONAL_ID_PEPPER=gia-lap-pepper-kiem-thu)
run_migrate "${SEED_ARGS[@]}" > "$WORK/seed1.txt" 2>&1 && rc=0 || rc=$?
check "dữ liệu giả lập: lần đầu thoát 0, nạp tệp seed" \
  "$([[ "$rc" == 0 ]] && grep -q '^== nạp seed gia-lap/du-lieu-gia-lap.sql' "$WORK/seed1.txt"; echo $?)" "$(tail -3 "$WORK/seed1.txt")"
run_migrate "${SEED_ARGS[@]}" > "$WORK/seed2.txt" 2>&1 && rc=0 || rc=$?
check "dữ liệu giả lập: lần hai thoát 0, không nạp gì" \
  "$([[ "$rc" == 0 ]] && ! grep -q '^== nạp' "$WORK/seed2.txt"; echo $?)" "$(grep '^== nạp' "$WORK/seed2.txt" | head -3)"

# 3. Thêm một tệp GIẢ LẬP mới vào bản sao db/
cp -R "$ROOT/db" "$WORK/db"
cat > "$WORK/db/common/migrations/V999__gia_lap_kiem_thu.sql" <<'SQL'
-- TỆP GIẢ LẬP của infra/db-migrate/kiem-thu.sh, không phải migration thật.
CREATE TABLE public.gddd_t419_probe (id int PRIMARY KEY);
SQL
echo "common/migrations/V999__gia_lap_kiem_thu.sql" >> "$WORK/db/thu-tu-nap.txt"
chmod -R a+rX "$WORK/db"
run_migrate -v "$WORK/db:/opt/gddd/db:ro" > "$WORK/lan3.txt" 2>&1 && rc=0 || rc=$?
check "lần 3 (thêm tệp) thoát 0" "$rc" "$(tail -3 "$WORK/lan3.txt")"
got=$(grep '^== nạp' "$WORK/lan3.txt" || true)
check "lần 3 chỉ nạp đúng tệp mới" "$([[ "$got" == "== nạp versioned common/migrations/V999__gia_lap_kiem_thu.sql" ]]; echo $?)" "$got"
n=$(sql "SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tablename = 'gddd_t419_probe'")
check "lần 3 bảng của tệp mới có mặt" "$([[ "$n" == 1 ]]; echo $?)"

# 4. Sửa nội dung một tệp đã nạp: từ chối
echo "-- sửa sau khi đã nạp (giả lập)" >> "$WORK/db/identity/migrations/V001__init.sql"
before=$(sql "SELECT md5(string_agg(kind || file || sha256 || applied_at::text, ',' ORDER BY kind, file)) FROM public.gddd_schema_migration")
run_migrate -v "$WORK/db:/opt/gddd/db:ro" > "$WORK/lan4.txt" 2>&1 && rc=0 || rc=$?
check "lần 4 (checksum đổi) thoát khác 0" "$([[ "$rc" != 0 ]]; echo $?)" "rc=$rc"
check "lần 4 báo TỪ CHỐI đúng tệp" "$(grep -q 'TỪ CHỐI: db/identity/migrations/V001__init.sql' "$WORK/lan4.txt"; echo $?)" \
  "$(tail -3 "$WORK/lan4.txt")"
after=$(sql "SELECT md5(string_agg(kind || file || sha256 || applied_at::text, ',' ORDER BY kind, file)) FROM public.gddd_schema_migration")
check "lần 4 bảng theo dõi không đổi" "$([[ "$before" == "$after" ]]; echo $?)"

echo "--- đầu ra lần 2"; cat "$WORK/lan2.txt"
echo "--- đầu ra lần 3"; grep -v '^Đặt mật khẩu' "$WORK/lan3.txt"
echo "--- đầu ra lần 4"; cat "$WORK/lan4.txt"
if [[ "$FAILS" == 0 ]]; then echo "db-migrate: mọi phép thử ĐẠT"; else echo "db-migrate: $FAILS phép thử LỖI"; exit 1; fi

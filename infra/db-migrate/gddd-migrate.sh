#!/usr/bin/env bash
# Công cụ di chuyển lược đồ của sàn (task T4.19, T4.8-MIGRATION-TOOL). Đề xuất của tài liệu, không phải bản chốt.
# CẦN CHỐT: T4.8-MIGRATION-TOOL — tự viết (tệp này) hay Flyway/sqitch. Lý do chọn tự viết: db/ đã có thứ tự nạp
# riêng (db/thu-tu-nap.txt, không theo số V<n> toàn cục mà xen kẽ theo schema), nạp bằng psql (db/nap-thu.sh) và
# băm SCRAM phía máy khách (pg-scram.pl); Flyway sắp theo số phiên bản nên phải đổi tên tệp hoặc tách mười lịch
# sử, sqitch cần tệp kế hoạch riêng. Công cụ này đọc đúng db/thu-tu-nap.txt, giữ hành vi của db/nap-thu.sh
# (mỗi tệp một giao dịch, dừng ở lỗi đầu tiên) và thêm bảng theo dõi.
#
# Ba loại mục trong bảng theo dõi public.gddd_schema_migration (tên tệp + SHA-256 nội dung):
#   versioned  — tệp trong db/thu-tu-nap.txt. Nạp một lần. Tệp đã nạp mà checksum đổi, hoặc đã nạp mà không còn
#                trong danh sách: TỪ CHỐI cả lần chạy, không nạp gì (sửa tệp đã phát hành phải là tệp V<n> mới).
#   repeatable — hàm MVT của geo-tile (infra/geo-tile/sql, viết dạng chạy lại an toàn). Nạp lại khi checksum đổi.
#   seed       — DỮ LIỆU GIẢ LẬP infra/compose/gia-lap, chỉ khi GDDD_SEED_DEV_DATA=true (chart chặn ngoài dev).
#                Nạp lại khi checksum đổi (tệp dùng ON CONFLICT DO NOTHING).
# Mỗi tệp nạp trong một giao dịch cùng dòng theo dõi của nó, dưới khoá tư vấn: hai lần chạy đồng thời không nạp
# trùng. Sau phần lược đồ, đặt mật khẩu (băm SCRAM phía máy khách, mật khẩu rõ không vào câu lệnh SQL, db/README.md
# "Mật khẩu và cách chạy migration khi triển khai") cho chín tài khoản svc_* và geo_tile_reader từ biến môi trường
# (Secret của Kubernetes, hoặc .env của máy dev). Đặt lại mỗi lần chạy để đổi Secret là quay vòng.
#
# Kết nối qua PGHOST, PGPORT, PGUSER, PGPASSWORD, PGDATABASE, PGSSLMODE. Tài khoản chạy phải là siêu người dùng ở lần
# nạp đầu (common V002__roles.sql tạo vai trò; V<n>__access.sql đổi chủ sở hữu).
set -euo pipefail

DB_DIR="${GDDD_DB_DIR:-/opt/gddd/db}"
GEO_TILE_SQL_DIR="${GDDD_GEO_TILE_SQL_DIR:-/opt/gddd/geo-tile/sql}"
SEED_FILE="${GDDD_SEED_FILE:-/opt/gddd/seed/du-lieu-gia-lap.sql}"
SCRAM="${GDDD_SCRAM:-/opt/gddd/bin/pg-scram.pl}"
SEED_DEV_DATA="${GDDD_SEED_DEV_DATA:-false}"
ORDER_FILE="$DB_DIR/thu-tu-nap.txt"
TRACK_TABLE="public.gddd_schema_migration"
# Khoá tư vấn của công cụ: hai số 32 bit cố định, chỉ để hai lần chạy không chen nhau.
LOCK_A=742019
LOCK_B=1
SVC_ACCOUNTS=(identity land_parcel transaction pricing blockchain notification reporting document integration_gateway)

log() { printf '%s\n' "$*"; }
die() { printf 'gddd-migrate: %s\n' "$*" >&2; exit 1; }
psqlq() { psql -X -q -v ON_ERROR_STOP=1 "$@"; }
sha256_of() { sha256sum "$1" | cut -d' ' -f1; }

ensure_track_table() {
  psqlq <<SQL
SET client_min_messages = warning;
CREATE TABLE IF NOT EXISTS ${TRACK_TABLE} (
  kind       text        NOT NULL CHECK (kind IN ('versioned', 'repeatable', 'seed')),
  file       text        NOT NULL,
  sha256     char(64)    NOT NULL CHECK (sha256 ~ '^[0-9a-f]{64}\$'),
  applied_at timestamptz NOT NULL DEFAULT now(),
  applied_by text        NOT NULL DEFAULT current_user,
  PRIMARY KEY (kind, file)
);
COMMENT ON TABLE ${TRACK_TABLE} IS 'Theo dõi migration đã nạp (infra/db-migrate/gddd-migrate.sh). Không sửa tay.';
REVOKE ALL ON ${TRACK_TABLE} FROM PUBLIC;
SQL
}

# Danh sách tệp versioned theo thứ tự nạp (đường dẫn tính từ db/) vào mảng có tên là đối số thứ nhất.
read_order() {
  local -n _dest=$1
  [[ -f "$ORDER_FILE" ]] || die "thiếu $ORDER_FILE"
  local line
  while IFS= read -r line || [[ -n "$line" ]]; do
    case "$line" in ''|'#'*) continue ;; esac
    [[ -f "$DB_DIR/$line" ]] || die "thiếu tệp migration: db/$line"
    _dest+=("$line")
  done < "$ORDER_FILE"
}

# Từ chối cả lần chạy nếu một tệp versioned đã nạp bị đổi checksum hoặc biến khỏi danh sách.
verify_applied() {
  local -n _listed=$1
  local bad=0 kind file sum cur
  while IFS='|' read -r kind file sum; do
    [[ -n "$file" ]] || continue
    if [[ -z "${_listed[$file]:-}" ]]; then
      printf 'TỪ CHỐI: db/%s đã nạp nhưng không còn trong db/thu-tu-nap.txt\n' "$file" >&2
      bad=1; continue
    fi
    cur="$(sha256_of "$DB_DIR/$file")"
    if [[ "$cur" != "$sum" ]]; then
      printf 'TỪ CHỐI: db/%s đã nạp với checksum %s, tệp hiện có checksum %s\n' "$file" "$sum" "$cur" >&2
      bad=1
    fi
  done < <(psql -X -At -v ON_ERROR_STOP=1 -c "SELECT kind, file, sha256 FROM ${TRACK_TABLE} WHERE kind = 'versioned' ORDER BY file")
  [[ "$bad" == 0 ]] || die "checksum hoặc danh sách tệp đã nạp không khớp; không nạp gì. Sửa lược đồ bằng tệp V<n> mới."
}

# Nạp một tệp và ghi dòng theo dõi trong cùng giao dịch. mode=once: bỏ qua nếu đã có dòng (tiến trình khác vừa nạp);
# mode=on-change: nạp khi chưa có dòng hoặc checksum khác.
apply_file() {
  local kind=$1 name=$2 path=$3 mode=$4; shift 4
  local sum
  sum="$(sha256_of "$path")"
  psqlq --single-transaction -v kind="$kind" -v name="$name" -v path="$path" -v sum="$sum" "$@" <<SQL
SELECT pg_advisory_xact_lock(${LOCK_A}, ${LOCK_B}) IS NULL AS gddd_lock \gset
SELECT NOT EXISTS (
  SELECT 1 FROM ${TRACK_TABLE} WHERE kind = :'kind' AND file = :'name'
    AND ('${mode}' = 'once' OR sha256 = :'sum')
) AS gddd_can_nap \gset
\if :gddd_can_nap
\i :path
RESET ROLE;
INSERT INTO ${TRACK_TABLE} (kind, file, sha256) VALUES (:'kind', :'name', :'sum')
  ON CONFLICT (kind, file) DO UPDATE SET sha256 = EXCLUDED.sha256, applied_at = now(), applied_by = current_user;
\echo '== nạp' :kind :name
\else
\echo '== bỏ qua (đã nạp)' :kind :name
\endif
SQL
}

pending_versioned() {
  local -n _order=$1 _applied=$2 _out=$3
  local f seen_pending=0
  for f in "${_order[@]}"; do
    if [[ -n "${_applied[$f]:-}" ]]; then
      if [[ "$seen_pending" == 1 ]]; then
        log "Cảnh báo: db/$f đã nạp nhưng nằm sau một tệp chưa nạp trong db/thu-tu-nap.txt (tệp mới chèn giữa danh sách)."
      fi
      continue
    fi
    seen_pending=1
    _out+=("$f")
  done
}

migrate_versioned() {
  local -a order=() pending=()
  local -A listed=() applied=()
  read_order order
  local f
  # shellcheck disable=SC2034 # listed dùng qua nameref trong verify_applied.
  for f in "${order[@]}"; do listed[$f]=1; done
  verify_applied listed
  while IFS= read -r f; do [[ -n "$f" ]] && applied[$f]=1; done \
    < <(psql -X -At -v ON_ERROR_STOP=1 -c "SELECT file FROM ${TRACK_TABLE} WHERE kind = 'versioned'")
  pending_versioned order applied pending
  if [[ "${#applied[@]}" == 0 ]]; then
    local present
    present=$(psql -X -At -v ON_ERROR_STOP=1 -c "SELECT count(*) FROM pg_namespace WHERE nspname = 'common'")
    [[ "$present" == 0 ]] || die "CSDL đã có schema common nhưng bảng theo dõi trống (nạp bằng db/nap-thu.sh?); không nạp chồng."
  fi
  local count=0
  for f in "${pending[@]}"; do
    apply_file versioned "$f" "$DB_DIR/$f" once
    count=$((count + 1))
  done
  log "Lược đồ: ${#order[@]} tệp trong danh sách, ${#applied[@]} đã nạp trước đó, nạp mới $count."
}

migrate_geo_tile() {
  local f
  for f in "$GEO_TILE_SQL_DIR"/*.sql; do
    [[ -f "$f" ]] || die "thiếu SQL geo-tile ở $GEO_TILE_SQL_DIR"
    apply_file repeatable "geo-tile/${f##*/}" "$f" on-change
  done
}

set_password() {
  local role=$1 var=$2 extra=$3
  local hash
  hash=$(perl "$SCRAM" "$var") || die "không băm được mật khẩu từ $var (biến trống?)"
  psqlq -v role="$role" -v hash="$hash" <<SQL
ALTER ROLE :"role" ${extra} PASSWORD :'hash';
SQL
  log "Đặt mật khẩu ${role} (từ ${var})."
}

set_passwords() {
  local svc
  for svc in "${SVC_ACCOUNTS[@]}"; do
    set_password "svc_${svc}" "SVC_${svc^^}_PG_PASSWORD" ""
  done
  set_password geo_tile_reader GEO_TILE_PG_PASSWORD LOGIN
}

seed_dev_data() {
  [[ "$SEED_DEV_DATA" == "true" ]] || return 0
  [[ -f "$SEED_FILE" ]] || die "GDDD_SEED_DEV_DATA=true nhưng thiếu $SEED_FILE"
  [[ -n "${GDDD_NATIONAL_ID_PEPPER:-}" ]] || die "GDDD_SEED_DEV_DATA=true cần GDDD_NATIONAL_ID_PEPPER"
  apply_file seed "gia-lap/${SEED_FILE##*/}" "$SEED_FILE" on-change -v national_id_pepper="$GDDD_NATIONAL_ID_PEPPER"
}

main() {
  case "${1:-}" in
    ''|apply) ;;
    *) die "dùng: gddd-migrate.sh [apply]" ;;
  esac
  ensure_track_table
  migrate_versioned
  migrate_geo_tile
  set_passwords
  seed_dev_data
  log "gddd-migrate: xong."
}

main "$@"

#!/usr/bin/env bash
# deploy_dev.sh — dựng trọn môi trường máy phát triển (Compose hồ sơ "v2": chín service nghiệp vụ, hai cổng web,
# giả lập hệ thống ngoài, hạ tầng dữ liệu; tuỳ chọn thêm lớp ETL Debezium+dbt) bằng một lệnh.
#
# Ảnh service lấy theo quy ước registry.fourier.group/geo/<servicename>:dev<tag> (infra/compose/docker-compose.yml).
# Script hỏi người triển khai khi chạy những gì cần biết: tên dự án Compose, thẻ ảnh, đăng nhập registry, có kéo
# ảnh từ registry không, có dựng lại sạch không, có bật ETL không, thời gian chờ, có chạy kiểm khói không.
# Biến môi trường thay cho câu hỏi (để chạy không tương tác):
#   DEPLOY_PROJECT, DEPLOY_TAG, DEPLOY_PULL=1|0, DEPLOY_ETL=1|0, DEPLOY_SMOKE=1|0, DEPLOY_WIPE=1|0,
#   DEPLOY_WAIT (giây), DEPLOY_YES=1 (nhận mặc định mọi câu hỏi).
# Bí mật không nằm trong script: dùng .env.dev (gitignore, mẫu ở .env.example, giá trị giả lập dev).
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

# Máy chủ có thể đặt LANG=C/POSIX: ép mọi tiến trình Python in tiếng Việt bằng UTF-8.
export PYTHONUTF8=1
export PYTHONIOENCODING=utf-8
cd "$ROOT"

die() { printf 'LỖI: %s\n' "$*" >&2; exit 1; }
info() { printf '\n== %s\n' "$*"; }

# --- hỏi người triển khai (mặc định khi không có tty hoặc DEPLOY_YES=1) --------------------------------
ask_text() { # $1 câu hỏi, $2 mặc định → REPLY
  local q="$1" def="$2" ans=""
  if [[ "${DEPLOY_YES:-0}" != 1 && -r /dev/tty ]]; then
    read -r -p "$q [$def]: " ans < /dev/tty || ans=""
  fi
  REPLY="${ans:-$def}"
}
ask_yn() { # $1 câu hỏi, $2 mặc định y|n → trả mã thoát 0 nếu đồng ý
  local q="$1" def="${2:-y}" ans=""
  if [[ "${DEPLOY_YES:-0}" != 1 && -r /dev/tty ]]; then
    read -r -p "$q [${def}]: " ans < /dev/tty || ans=""
  fi
  ans="${ans:-$def}"
  case "${ans,,}" in y|yes|c|co|có|1) return 0 ;; *) return 1 ;; esac
}

# --- kiểm công cụ bắt buộc ----------------------------------------------------------------------------
command -v docker >/dev/null 2>&1 || die "Cần Docker (không tìm thấy lệnh docker)."
docker info >/dev/null 2>&1 || die "Docker daemon chưa chạy — hãy khởi động Docker rồi chạy lại."
docker compose version >/dev/null 2>&1 || die "Cần Docker Compose v2 (lệnh 'docker compose')."
command -v python3 >/dev/null 2>&1 || die "Cần python3 (dùng cho chay-init.sh, sinh mẫu thông báo và smoke)."
[[ -f infra/compose/docker-compose.yml && -f .env.example ]] || die "Hãy chạy script từ kho mã nguồn (thiếu infra/compose/docker-compose.yml hoặc .env.example)."

# --- .env.dev: tệp môi trường chuẩn của máy phát triển ------------------------------------------------
if [[ ! -f .env.dev ]]; then
  if ask_yn "Chưa có .env.dev (tệp môi trường chuẩn của máy phát triển). Tạo từ .env.example?" y; then
    cp .env.example .env.dev
    echo "Đã tạo .env.dev từ .env.example (giá trị giả lập; không commit)."
  else
    echo "Tiếp tục không có .env.dev (dùng .env.example)."
  fi
fi

default_tag="dev1"
if [[ -f .env.dev ]]; then
  v="$(sed -n 's/^GEO_IMAGE_TAG=//p' .env.dev | tail -1)"
  [[ -n "$v" ]] && default_tag="$v"
fi

# --- hỏi các thông tin cần cho lần triển khai ---------------------------------------------------------
ask_text "Tên dự án Compose (container/volume mang tiền tố này)" "${DEPLOY_PROJECT:-landexchange-dev}"
PROJECT="$REPLY"
[[ "$PROJECT" =~ ^[a-z0-9][a-z0-9_-]*$ ]] || die "Tên dự án Compose chỉ gồm a-z, 0-9, '-', '_' (nhận: $PROJECT)."

while :; do
  ask_text "Thẻ ảnh registry.fourier.group/geo/<servicename>:dev<tag> — nhập <tag> (tiền tố 'dev' tự thêm nếu thiếu)" "${DEPLOY_TAG:-$default_tag}"
  TAG="$REPLY"
  [[ "$TAG" == dev* ]] || TAG="dev$TAG"
  [[ "$TAG" =~ ^dev[0-9A-Za-z._-]+$ ]] && break
  echo "Thẻ không hợp lệ: cần dạng dev<tag> (vd. dev1)."
done

# Ghi thẻ vào .env.dev để các lệnh make/compose sau dùng đúng, và xuất cho phần nội suy của compose.
if [[ -f .env.dev ]]; then
  if grep -q '^GEO_IMAGE_TAG=' .env.dev; then
    sed -i "s/^GEO_IMAGE_TAG=.*/GEO_IMAGE_TAG=${TAG}/" .env.dev
  else
    printf '\nGEO_IMAGE_TAG=%s\n' "$TAG" >> .env.dev
  fi
fi
export GEO_IMAGE_TAG="$TAG"

if [[ -n "${DEPLOY_WIPE:-}" ]]; then
  WIPE="$DEPLOY_WIPE"
elif [[ -n "$(docker ps -a --filter "label=com.docker.compose.project=$PROJECT" -q 2>/dev/null)" ]]; then
  if ask_yn "Dự án Compose '$PROJECT' đã có container/volume. Xoá sạch làm lại từ đầu (mất dữ liệu volume)?" n; then WIPE=1; else WIPE=0; fi
else
  WIPE=0
fi

if [[ -n "${DEPLOY_PULL:-}" ]]; then PULL="$DEPLOY_PULL"; elif ask_yn "Kéo ảnh mới nhất từ registry.fourier.group (thẻ $TAG)?" y; then PULL=1; else PULL=0; fi
if [[ -n "${DEPLOY_ETL:-}" ]]; then ETL="$DEPLOY_ETL"; elif ask_yn "Bật lớp ETL (Debezium + dbt cho báo cáo)?" y; then ETL=1; else ETL=0; fi
if [[ -n "${DEPLOY_SMOKE:-}" ]]; then SMOKE="$DEPLOY_SMOKE"; elif ask_yn "Chạy kiểm khói (smoke-v2) sau khi dựng?" y; then SMOKE=1; else SMOKE=0; fi
ask_text "Thời gian chờ tối đa mỗi bước (giây)" "${DEPLOY_WAIT:-1800}"
WAIT="$REPLY"
if [[ ! "$WAIT" =~ ^[0-9]+$ ]] || (( WAIT <= 0 )); then die "Thời gian chờ phải là số dương (nhận: $WAIT)."; fi

# --- lệnh compose (biến môi trường: .env.example → .env → .env.dev) ---------------------------------
ENV_ARGS=(--env-file .env.example)
[[ -f .env ]] && ENV_ARGS+=(--env-file .env)
[[ -f .env.dev ]] && ENV_ARGS+=(--env-file .env.dev)
COMPOSE_BASE=(docker compose -p "$PROJECT" -f infra/compose/docker-compose.yml "${ENV_ARGS[@]}")
COMPOSE_V2=("${COMPOSE_BASE[@]}" --profile v2)
COMPOSE_FULL=("${COMPOSE_V2[@]}")
if [[ "$ETL" == 1 ]]; then
  [[ -f infra/etl/docker-compose.etl.yml ]] || die "Thiếu infra/etl/docker-compose.etl.yml (không bật được ETL)."
  COMPOSE_FULL+=(-f infra/etl/docker-compose.etl.yml --profile etl)
fi
COMPOSE_BASE_STR="${COMPOSE_BASE[*]}"
COMPOSE_V2_STR="${COMPOSE_V2[*]}"
COMPOSE_FULL_STR="${COMPOSE_FULL[*]}"

# Mạng ngoài gddd-besu-net thuộc dự án Compose Besu riêng (infra/besu); hồ sơ v2 chỉ gắn blockchain-service vào.
# Bảo đảm mạng tồn tại trên máy mới (cùng dải/nhãn với infra/besu để make besu-up dùng lại), không dựng node Besu.
if ! docker network inspect gddd-besu-net >/dev/null 2>&1; then
  info "Tạo mạng ngoài gddd-besu-net (bridge ${BESU_SUBNET:-10.77.26.0/24}; chưa dựng node Besu)"
  docker network create --driver bridge --subnet "${BESU_SUBNET:-10.77.26.0/24}" \
    --label com.docker.compose.project=gddd-besu \
    --label com.docker.compose.network=besu gddd-besu-net >/dev/null
fi
mkdir -p infra/compose/secrets

info "Triển khai môi trường máy phát triển — dự án '$PROJECT', ảnh registry.fourier.group/geo/<servicename>:${TAG}"
echo "   ETL=$([[ $ETL == 1 ]] && echo bật || echo tắt)  kéo ảnh=$([[ $PULL == 1 ]] && echo có || echo không)  kiểm khói=$([[ $SMOKE == 1 ]] && echo có || echo không)  chờ tối đa=${WAIT}s"

# Dừng sạch nếu người dùng chọn làm lại từ đầu (kể cả lớp ETL nếu chọn bật).
if [[ "$WIPE" == 1 ]]; then
  info "Xoá dự án cũ '$PROJECT' (down -v --remove-orphans)"
  DOWN=("${COMPOSE_V2[@]}")
  [[ -f infra/etl/docker-compose.etl.yml ]] && DOWN+=(-f infra/etl/docker-compose.etl.yml --profile etl)
  "${DOWN[@]}" down -v --remove-orphans || true
fi

# --- đăng nhập registry và kéo ảnh --------------------------------------------------------------------
if [[ "$PULL" == 1 ]]; then
  if ! grep -qs '"registry\.fourier\.group"' "${HOME}/.docker/config.json"; then
    if ask_yn "Chưa thấy đăng nhập registry.fourier.group. Chạy 'docker login registry.fourier.group' ngay?" y; then
      docker login registry.fourier.group || echo "Cảnh báo: docker login thất bại; vẫn thử kéo ảnh."
    fi
  fi
  info "Kéo ảnh (docker compose pull)"
  if ! "${COMPOSE_FULL[@]}" pull; then
    echo "Cảnh báo: kéo ảnh thất bại (chưa đăng nhập registry hoặc ảnh chưa được push)."
    if ask_yn "Dựng ảnh cục bộ từ mã nguồn (docker compose build) để tiếp tục?" y; then
      "${COMPOSE_FULL[@]}" build || die "Không dựng được ảnh cục bộ."
    else
      die "Không có ảnh để chạy. Hãy đăng nhập/push ảnh rồi chạy lại."
    fi
  fi
fi

# --- dựng cụm theo thứ tự như make up-v2 (init chạy qua chay-init.sh có hạn chờ) ---------------------
info "1/8 Hạ tầng nền (postgres, redis, elasticsearch, kafka, rabbitmq, minio, clickhouse, keycloak, vneid-mock, ilis-mock)"
"${COMPOSE_BASE[@]}" up -d --wait --wait-timeout "$WAIT" postgres redis elasticsearch kafka rabbitmq minio clickhouse keycloak vneid-mock ilis-mock

info "2/8 Nạp CSDL, Kafka topic, RabbitMQ, MinIO, tile và dữ liệu giả lập (init đợt 1)"
COMPOSE="$COMPOSE_BASE_STR" INIT_TIMEOUT="$WAIT" bash infra/compose/scripts/chay-init.sh db-init,kafka-init,rabbitmq-init,minio-init geo-tile-init,dev-seed

info "3/8 Tile server và hai cổng API Gateway"
"${COMPOSE_BASE[@]}" up -d --no-deps --wait --wait-timeout "$WAIT" pg-tileserv gateway-public gateway-admin

info "4/8 Giả lập hệ thống ngoài (CA, TSA, Kho bạc, SMS, Zalo, mailpit, Cổng thanh toán, Thuế, công chứng)"
"${COMPOSE_V2[@]}" up -d --no-deps --wait --wait-timeout "$WAIT" ca-mock tsa-mock treasury-mock sms-mock zalo-mock mailpit payment-gateway-mock tax-mock notary-mock

info "5/8 Tin cậy CA/TSA và database ClickHouse báo cáo (init đợt 2)"
COMPOSE="$COMPOSE_V2_STR" INIT_TIMEOUT="$WAIT" bash infra/compose/scripts/chay-init.sh trust-init,reporting-init

info "6/8 Chín service nghiệp vụ"
"${COMPOSE_V2[@]}" up -d --no-deps --wait --wait-timeout "$WAIT" identity-service land-parcel-service transaction-service pricing-service document-service blockchain-service notification-service integration-gateway reporting-service

info "7/8 Hai cổng web (citizen-web, admin-web)"
"${COMPOSE_V2[@]}" up -d --no-deps --wait --wait-timeout "$WAIT" citizen-web admin-web

info "8/8 Mẫu thông báo khởi tạo (soạn GL 02, phát hành GL 04 qua API — luật hai người)"
COMPOSE="$COMPOSE_V2_STR" python3 -I infra/compose/scripts/nap-mau-thong-bao.py

if [[ "$ETL" == 1 ]]; then
  info "ETL: mở đăng nhập CDC, Debezium, đăng ký connector, dbt"
  COMPOSE="$COMPOSE_FULL_STR" INIT_TIMEOUT="$WAIT" bash infra/compose/scripts/chay-init.sh cdc-login
  "${COMPOSE_FULL[@]}" up -d --no-deps --wait --wait-timeout "$WAIT" debezium
  COMPOSE="$COMPOSE_FULL_STR" INIT_TIMEOUT="$WAIT" bash infra/compose/scripts/chay-init.sh debezium-init
  "${COMPOSE_FULL[@]}" up -d --no-deps --wait --wait-timeout "$WAIT" dbt
fi

smoke_rc=0
if [[ "$SMOKE" == 1 ]]; then
  info "Kiểm khói smoke-v2"
  COMPOSE="$COMPOSE_V2_STR" python3 -I infra/compose/scripts/smoke-v2.py || smoke_rc=$?
fi

# --- tóm tắt -----------------------------------------------------------------------------------------
read_env() {
  local k="$1" f v=""
  for f in .env.example .env .env.dev; do
    [[ -f "$f" ]] || continue
    v="$(sed -n "s/^${k}=//p" "$f" | tail -1)"
    [[ -n "$v" ]] || continue
    printf '%s' "$v"
  done | tail -1
}
gp="$(read_env GATEWAY_PUBLIC_HOST_PORT)"; ga="$(read_env GATEWAY_ADMIN_HOST_PORT)"
kc="$(read_env KEYCLOAK_HOST_PORT)"; mc="$(read_env MINIO_CONSOLE_HOST_PORT)"

printf '\n== Xong: môi trường máy phát triển dự án %s (thẻ %s)\n' "$PROJECT" "$TAG"
printf '   Gateway công khai : http://localhost:%s\n' "${gp:-15485}"
printf '   Gateway quản trị  : http://localhost:%s\n' "${ga:-15486}"
printf '   Keycloak          : http://localhost:%s\n' "${kc:-15480}"
printf '   MinIO console     : http://localhost:%s\n' "${mc:-15401}"
printf '   Xem trạng thái    : docker compose -p %s -f infra/compose/docker-compose.yml --profile v2 ps\n' "$PROJECT"
if [[ "$ETL" == 1 ]]; then
  printf '   Dừng & xoá dữ liệu: %s down -v\n' "$COMPOSE_FULL_STR"
else
  printf '   Dừng & xoá dữ liệu: %s down -v\n' "$COMPOSE_V2_STR"
fi
if [[ "$SMOKE" == 1 && "$smoke_rc" != 0 ]]; then
  die "smoke-v2 báo lỗi (mã $smoke_rc) — xem đầu ra ở trên."
fi

#!/usr/bin/env bash
# Chạy các dịch vụ init một lần (db-init, kafka-init, rabbitmq-init, geo-tile-init, dev-seed) và chờ
# chúng xong, có hạn chờ (task T2.1b). Gọi từ Makefile:
#   COMPOSE="docker compose -p ... -f ..." INIT_TIMEOUT=300 bash chay-init.sh <đợt 1> [<đợt 2> ...]
# Mỗi đợt là danh sách dịch vụ cách nhau bằng dấu phẩy; đợt sau chỉ chạy khi mọi dịch vụ đợt trước
# thoát 0. Thứ tự đợt thay cho depends_on service_completed_successfully (khởi động bằng --no-deps).
#
# Vì sao không dùng "docker compose up <init...>" gắn đầu ra như trước: lệnh đó chờ sự kiện "die"
# của từng container. Khi máy tải nặng, dockerd có lúc mất sự kiện thoát của containerd: tiến trình
# trong container đã thoát nhưng "docker ps" vẫn báo Up mãi, "docker exec" báo "cannot exec in a
# stopped state" (nhật ký dockerd của máy dev ghi nhận đúng hiện tượng này). Compose khi đó chờ vô
# hạn, make up treo. Không phải lỗi entrypoint: tiến trình chính là PID 1 (exec), không còn tiến
# trình con, depends_on không liên quan.
#
# Cách chờ ở đây: hỏi trạng thái bằng docker inspect theo chu kỳ, có hạn INIT_TIMEOUT giây.
# - Exited: mã thoát 0 là xong, khác 0 là lỗi.
# - Vẫn Up nhưng không còn tiến trình nào (docker top rỗng) qua nhiều lần hỏi liên tiếp, và nhật ký
#   có dòng đánh dấu gddd-init-ok (entrypoint chỉ in dòng này khi lệnh init thoát 0): coi là xong,
#   in cảnh báo dockerd mất sự kiện thoát. Không có dòng đánh dấu thì không đoán thành công.
# - Quá hạn: in nhật ký, thoát 1.
set -euo pipefail

: "${COMPOSE:?Thiếu biến COMPOSE (lệnh docker compose kèm -p, -f).}"
INIT_TIMEOUT="${INIT_TIMEOUT:-300}"
POLL_SECONDS=2
# Số lần hỏi liên tiếp thấy "Up, không tiến trình, đã có dòng đánh dấu" trước khi coi là xong.
STALE_POLLS=3
MARKER="gddd-init-ok"

# shellcheck disable=SC2086 # COMPOSE là lệnh nhiều từ, tách từ có chủ đích.
compose() { $COMPOSE "$@"; }

print_logs() {
  local svc="$1" id="$2"
  docker logs "$id" 2>&1 | grep -vx "$MARKER" | sed "s/^/${svc} | /" || true
}

has_process() {
  local out
  out=$(docker top "$1" -o pid 2>/dev/null | tail -n +2) || true
  [[ -n "$out" ]]
}

has_marker() {
  grep -qx "$MARKER" < <(docker logs "$1" 2>&1)
}

wait_one() {
  local svc="$1" id status code stale=0 deadline
  id=$(compose ps -a -q "$svc")
  if [[ -z "$id" ]]; then
    echo "LỖI: không tìm thấy container của dịch vụ $svc." >&2
    return 1
  fi
  deadline=$((SECONDS + INIT_TIMEOUT))
  while (( SECONDS < deadline )); do
    status="" code=""
    read -r status code < <(docker inspect -f '{{.State.Status}} {{.State.ExitCode}}' "$id" 2>/dev/null) || true
    case "$status" in
      exited|dead)
        print_logs "$svc" "$id"
        if [[ "$code" == 0 ]]; then
          echo "$svc: thoát 0."
          return 0
        fi
        echo "LỖI: $svc thoát mã $code." >&2
        return 1
        ;;
      running)
        if ! has_process "$id" && has_marker "$id"; then
          stale=$((stale + 1))
          if (( stale >= STALE_POLLS )); then
            print_logs "$svc" "$id"
            echo "$svc: đã in $MARKER và không còn tiến trình, nhưng dockerd vẫn báo Up" \
              "(mất sự kiện thoát); coi là xong. Container dọn ở make down." >&2
            return 0
          fi
        else
          stale=0
        fi
        ;;
    esac
    sleep "$POLL_SECONDS"
  done
  print_logs "$svc" "$id"
  echo "LỖI: $svc chưa xong sau ${INIT_TIMEOUT} giây (trạng thái $status)." >&2
  return 1
}

for phase in "$@"; do
  IFS=, read -r -a services <<<"$phase"
  echo "Chạy init: ${services[*]}"
  compose up -d --no-deps --no-color "${services[@]}"
  for svc in "${services[@]}"; do
    wait_one "$svc"
  done
done

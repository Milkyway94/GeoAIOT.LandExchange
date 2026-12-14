#!/usr/bin/env bash
# Diễn tập đồng thuận IBFT 2.0 trên mạng thử (docs/11 M-23, docs/10 mục 10.4):
#   tắt 1 validator (validator4)  -> mạng vẫn ghi khối (cần >= 3/4)
#   tắt thêm 1 (validator3)       -> mạng dừng ghi khối
#   bật lại cả hai                -> mạng ghi khối trở lại
# validator1 giữ nguyên vì là RPC ghi mốc. Thoát 0 khi cả ba bước đúng kỳ vọng.
source "$(dirname "$0")/chung.sh"

PERIOD="$BESU_BLOCK_PERIOD_SECONDS"
WAIT=$((PERIOD * 4))
# Sau khi mất đồng thuận, IBFT 2.0 đổi vòng với thời gian chờ nhân đôi mỗi vòng (requesttimeoutseconds x 2^vòng:
# 20, 40, 80, 160, 320 giây...). Node bật lại bắt đầu từ vòng đầu và phải "đuổi" tới cùng vòng với node đang chạy
# nên hồi phục mất vài phút; mất đồng thuận càng lâu, hồi phục càng lâu.
RECOVER_TIMEOUT=${RECOVER_TIMEOUT:-900}
failed=0

trap 'compose start gddd-besu-validator3 gddd-besu-validator4 >/dev/null 2>&1 || true' EXIT

# Chỉ bắt đầu khi mạng đang ghi khối.
CHO_KHOI_TIMEOUT=$RECOVER_TIMEOUT bash "$BESU_DIR/scripts/cho-khoi.sh"

log "bước 1: tắt validator4"
compose stop gddd-besu-validator4 >/dev/null 2>&1
b0="$(block_number)"; sleep "$WAIT"; b1="$(block_number)"
if (( b1 > b0 )); then log "ĐẠT  còn 3/4 validator, block vẫn tăng $b0 -> $b1 trong $WAIT giây"
else log "HỎNG còn 3/4 validator nhưng block đứng ở $b1"; failed=1; fi

log "bước 2: tắt thêm validator3"
compose stop gddd-besu-validator3 >/dev/null 2>&1
sleep "$PERIOD"   # bỏ qua khối có thể đang hoàn tất dở
b0="$(block_number)"; sleep "$WAIT"; b1="$(block_number)"
if (( b1 == b0 )); then log "ĐẠT  còn 2/4 validator, mạng dừng ghi khối (đứng ở $b1 trong $WAIT giây)"
else log "HỎNG còn 2/4 validator nhưng block vẫn tăng $b0 -> $b1"; failed=1; fi

log "bước 3: bật lại validator3, validator4"
compose start gddd-besu-validator3 gddd-besu-validator4 >/dev/null 2>&1
start=$SECONDS; b0="$(block_number)"; resumed=0
while (( SECONDS - start < RECOVER_TIMEOUT )); do
  sleep "$PERIOD"
  b1="$(block_number)"
  if (( b1 > b0 )); then resumed=1; break; fi
done
if (( resumed )); then log "ĐẠT  mạng ghi khối trở lại $b0 -> $b1 sau $((SECONDS - start)) giây"
else log "HỎNG mạng chưa ghi khối trở lại sau $RECOVER_TIMEOUT giây"; failed=1; fi

(( failed == 0 ))

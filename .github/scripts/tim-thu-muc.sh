#!/usr/bin/env bash
# Tìm các thư mục có mã để dựng ma trận CI, ghi ra GITHUB_OUTPUT (hoặc stdout).
#   tim-thu-muc.sh dotnet   -> libs/dotnet, services/*   (có .csproj)
#   tim-thu-muc.sh go       -> libs/go, services-go/*    (có go.mod ở gốc thư mục)
# Đầu ra: matrix={"include":[{"dir":"...","target":"..."}]} và co_ma=true|false.
# Thư mục chưa tồn tại thì bỏ qua, không lỗi.
set -euo pipefail

kind="${1:?cần đối số dotnet hoặc go}"
out="${GITHUB_OUTPUT:-/dev/stdout}"
entries=()
loi=0

add() { entries+=("{\"dir\":\"$1\",\"target\":\"$2\"}"); }

shopt -s nullglob
case "$kind" in
  dotnet)
    for d in libs/dotnet services/*/; do
      d="${d%/}"
      [[ -d "$d" ]] || continue
      # Không có dự án .NET nào trong thư mục thì bỏ qua.
      [[ -n "$(find "$d" -name '*.csproj' -print -quit)" ]] || continue
      sln=("$d"/*.slnx "$d"/*.sln)
      proj=("$d"/*.csproj)
      if (( ${#sln[@]} == 1 )); then
        add "$d" "$(basename "${sln[0]}")"
      elif (( ${#sln[@]} == 0 && ${#proj[@]} == 1 )); then
        add "$d" "$(basename "${proj[0]}")"
      else
        echo "::error::$d: cần đúng một .slnx/.sln (hoặc một .csproj) ở gốc thư mục; thấy ${#sln[@]} solution, ${#proj[@]} csproj ở gốc" >&2
        loi=1
      fi
    done
    ;;
  go)
    for d in libs/go services-go/*/; do
      d="${d%/}"
      [[ -f "$d/go.mod" ]] && add "$d" "./..."
    done
    ;;
  *)
    echo "Đối số không hợp lệ: $kind" >&2
    exit 2
    ;;
esac

(( loi == 0 )) || exit 1

if (( ${#entries[@]} == 0 )); then
  json='{"include":[]}'
  co_ma=false
else
  json="{\"include\":[$(IFS=,; echo "${entries[*]}")]}"
  co_ma=true
fi
echo "Thư mục $kind: $json" >&2
{
  echo "matrix=$json"
  echo "co_ma=$co_ma"
} >> "$out"

#!/usr/bin/env bash
# Nghiệm thu chart Helm và manifest ArgoCD (task T4.8), chạy hoàn toàn trong Docker:
#   1. helm dependency build + kiem-tra-chart.py (helm lint, helm template mọi bản triển khai x môi trường x bản phát hành,
#      kiểm bí mật, ca âm ràng buộc 6) trong ảnh alpine/helm có thêm python3, PyYAML;
#   2. sinh-applicationset.py --kiem (ApplicationSet khớp bản sinh);
#   3. kubeconform -strict trên manifest dựng ra và infra/argocd (CRD lấy từ datreeio/CRDs-catalog).
# Dùng: bash infra/helm/kiem-tra.sh [thư mục ghi manifest, mặc định thư mục tạm]
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
OUT="${1:-$(mktemp -d)}"
mkdir -p "$OUT"
HELM_IMAGE="${HELM_IMAGE:-alpine/helm:3.16.4}"
KUBECONFORM_IMAGE="${KUBECONFORM_IMAGE:-ghcr.io/yannh/kubeconform:v0.6.7}"
K8S_VERSION="${K8S_VERSION:-1.30.0}"

docker run --rm -e HOME=/tmp -v "$ROOT:/w" -v "$OUT:/out" -w /w --entrypoint sh "$HELM_IMAGE" -c '
  set -e
  apk add --no-cache python3 py3-yaml >/dev/null
  for c in infra/helm/charts/*/; do
    if grep -q "name: gddd-lib" "$c/Chart.yaml"; then helm dependency build "$c" >/dev/null 2>&1 || helm dependency build "$c"; fi
  done
  python3 infra/argocd/sinh-applicationset.py --kiem
  python3 infra/helm/kiem-tra-chart.py --out /out && rc=0 || rc=$?
  rm -rf infra/helm/charts/*/charts
  chown -R '"$(id -u):$(id -g)"' /out
  exit $rc
'

docker run --rm -v "$OUT:/m:ro" -v "$ROOT/infra/argocd:/a:ro" "$KUBECONFORM_IMAGE" \
  -strict -summary -kubernetes-version "$K8S_VERSION" \
  -schema-location default \
  -schema-location 'https://raw.githubusercontent.com/datreeio/CRDs-catalog/main/{{.Group}}/{{.ResourceKind}}_{{.ResourceAPIVersion}}.json' \
  /m /a/root.yaml /a/bootstrap

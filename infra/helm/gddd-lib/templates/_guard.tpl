{{/*
Kiểm ràng buộc lúc dựng manifest. Vi phạm thì helm template/ArgoCD dừng với thông báo, không sinh manifest.
- Ràng buộc 6 (CLAUDE.md): không có khoá nào tắt ghi mốc. Tên biến dưới đây là các khoá mà
  services-go/blockchain/internal/config từ chối; chart từ chối sớm hơn, ở mọi workload.
- Lớp 1 (local_hash_chain) luôn ghi: lớp primary không được là "none"; danh sách ghi mốc tức thời phải đủ năm loại
  như services-go/blockchain/internal/config (thêm privacy_request_decision từ T4.C2, docs/04 QT-PR12).
- Giả lập (infra/mocks) không bao giờ dựng ở prod.
*/}}
{{- define "gddd-lib.forbiddenEnv" -}}
- GDDD_ANCHOR_DISABLE
- GDDD_ANCHOR_ENABLED
- GDDD_DISABLE_ANCHORING
- GDDD_LEDGER_SKIP
- GDDD_LEDGER_WRITE
- GDDD_SKIP_ANCHOR
- GDDD_ANCHOR_SKIP
{{- end -}}

{{- define "gddd-lib.guard" -}}
{{- $g := include "gddd-lib.global" . | fromYaml -}}
{{- if not $g.deployment -}}
{{- fail "global.deployment (mã bản triển khai) bắt buộc" -}}
{{- end -}}
{{- if not (has $g.environment (list "dev" "staging" "prod")) -}}
{{- fail (printf "global.environment phải là dev, staging hoặc prod, nhận %q" $g.environment) -}}
{{- end -}}
{{- if and .Values.isMock (eq $g.environment "prod") -}}
{{- fail "giả lập (infra/mocks) không được dựng ở môi trường prod" -}}
{{- end -}}
{{- $names := list -}}
{{- range $k, $_ := (default (dict) .Values.env) }}{{ $names = append $names $k }}{{ end -}}
{{- range (default (list) .Values.secretEnv) }}{{ $names = append $names .name }}{{ end -}}
{{- $forbidden := include "gddd-lib.forbiddenEnv" . | fromYamlArray -}}
{{- range $names -}}
{{- $n := upper . -}}
{{- if has $n $forbidden -}}
{{- fail (printf "biến %s bị cấm: không có khoá nào tắt ghi mốc (ràng buộc 6)" .) -}}
{{- end -}}
{{- if and (contains "ANCHOR" $n) (or (contains "DISABLE" $n) (contains "SKIP" $n)) -}}
{{- fail (printf "biến %s bị cấm: không có khoá nào tắt ghi mốc (ràng buộc 6)" .) -}}
{{- end -}}
{{- end -}}
{{- $env := default (dict) .Values.env -}}
{{- if hasKey $env "GDDD_LEDGER_PRIMARY_NETWORK" -}}
{{- $p := toString (index $env "GDDD_LEDGER_PRIMARY_NETWORK") -}}
{{- if or (eq $p "") (eq $p "none") -}}
{{- fail "GDDD_LEDGER_PRIMARY_NETWORK không được rỗng hay none: lớp ghi mốc luôn chạy (ràng buộc 6)" -}}
{{- end -}}
{{- end -}}
{{- if hasKey $env "GDDD_ANCHOR_IMMEDIATE_TYPES" -}}
{{- $t := splitList "," (toString (index $env "GDDD_ANCHOR_IMMEDIATE_TYPES")) -}}
{{- range list "case_approval" "case_rejection" "legal_data_change" "restriction_add" "privacy_request_decision" -}}
{{- if not (has . $t) -}}
{{- fail (printf "GDDD_ANCHOR_IMMEDIATE_TYPES thiếu %s: duyệt, từ chối, sửa dữ liệu pháp lý luôn ghi mốc tức thời (ràng buộc 6)" .) -}}
{{- end -}}
{{- end -}}
{{- end -}}
{{- end -}}

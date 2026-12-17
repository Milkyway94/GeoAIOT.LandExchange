{{/*
Bí mật chỉ đi qua ExternalSecret (External Secrets Operator) tham chiếu kho bí mật của bản triển khai, hoặc qua
Secret do bên vận hành tạo sẵn (existingSecret). Chart không bao giờ chứa giá trị bí mật.
Khoá ở kho: <global.externalSecrets.keyPrefix>/<tên workload>, thuộc tính: tên khoá trong secretEnv/secretKeys.
Mỗi bản triển khai một kho bí mật, không dùng chung khoá (docs/02 mục 6.4 bước 3, docs/09 mục 9.12).
*/}}
{{- define "gddd-lib.secretKeys" -}}
{{- $keys := list -}}
{{- range (default (list) .Values.secretEnv) -}}
{{- if not .secret }}{{ $keys = append $keys .key }}{{ end -}}
{{- end -}}
{{- range (default (list) .Values.secretKeys) }}{{ $keys = append $keys . }}{{ end -}}
{{- toYaml (uniq $keys) -}}
{{- end -}}

{{- define "gddd-lib.externalsecret" -}}
{{- $g := include "gddd-lib.global" . | fromYaml -}}
{{- $keys := include "gddd-lib.secretKeys" . | fromYamlArray -}}
{{- if and $keys $g.externalSecrets.enabled (not .Values.existingSecret) }}
apiVersion: external-secrets.io/v1
kind: ExternalSecret
metadata:
  name: {{ include "gddd-lib.secretName" . }}
  labels:
    {{- include "gddd-lib.labels" . | nindent 4 }}
spec:
  refreshInterval: {{ $g.externalSecrets.refreshInterval }}
  secretStoreRef:
    kind: {{ $g.externalSecrets.storeKind }}
    name: {{ required "global.externalSecrets.storeName bắt buộc (kho bí mật của bản triển khai)" $g.externalSecrets.storeName }}
  target:
    name: {{ include "gddd-lib.secretName" . }}
    creationPolicy: Owner
    deletionPolicy: Retain
  data:
    {{- $remote := printf "%s/%s" (required "global.externalSecrets.keyPrefix bắt buộc" $g.externalSecrets.keyPrefix) (include "gddd-lib.fullname" .) }}
    {{- range $keys }}
    - secretKey: {{ . }}
      remoteRef:
        key: {{ $remote }}
        property: {{ . }}
    {{- end }}
{{- end }}
{{- end -}}

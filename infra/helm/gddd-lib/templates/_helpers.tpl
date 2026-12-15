{{/*
Thư viện dùng chung của chart sàn (task T4.8). Chart của từng service chỉ khai giá trị và gọi
{{ include "gddd-lib.app" . }}; không chart nào chứa giá trị riêng của một bản triển khai (ADR-013, M-22).
Giá trị riêng của bản triển khai nằm ở infra/helm/deployments/<bản triển khai>/.
*/}}

{{/* Giá trị global mặc định; tệp giá trị của bản triển khai đè lên. */}}
{{- define "gddd-lib.globalDefaults" -}}
deployment: ""
environment: ""
imageRegistry: ""
imageTag: ""
imagePullSecrets: []
domains:
  scheme: https
  public: ""
  admin: ""
externalSecrets:
  enabled: true
  storeKind: ClusterSecretStore
  storeName: ""
  keyPrefix: ""
  refreshInterval: 1h
podSecurity:
  runAsNonRoot: true
otlp:
  endpoint: ""
# Địa chỉ trong cụm là tên logic giống infra/compose (postgres, kafka, redis...). Ở môi trường có tầng dữ liệu
# trong namespace khác, chart gddd-namespace tạo Service ExternalName cùng tên trỏ tới địa chỉ thật.
postgres:
  host: postgres
  port: 5432
  database: landexchange
  sslModeNpgsql: Disable
  sslModeLibpq: disable
kafka:
  brokers: kafka:9092
keycloak:
  internalUrl: http://keycloak:8080
# Lược đồ URL của ứng dụng điện thoại theo bản triển khai (redirect_uri đăng nhập, return_url thanh toán).
# CẦN CHỐT: CC-228, CC-229. Rỗng thì không cho phép địa chỉ của ứng dụng.
mobileApp:
  scheme: ""
{{- end -}}

{{/* Origin trình duyệt thấy của cổng công dân (gateway công khai) và cổng quản trị (gateway quản trị). */}}
{{- define "gddd-lib.publicOrigin" -}}
{{- printf "%s://%s" .Values.global.domains.scheme (required "global.domains.public bắt buộc (CẦN CHỐT: T4.8-DOMAIN)" .Values.global.domains.public) -}}
{{- end -}}

{{- define "gddd-lib.adminOrigin" -}}
{{- printf "%s://%s" .Values.global.domains.scheme (required "global.domains.admin bắt buộc (CẦN CHỐT: T4.8-DOMAIN)" .Values.global.domains.admin) -}}
{{- end -}}

{{/* Trộn mặc định vào .Values.global một lần, để giá trị env (qua tpl) đọc được .Values.global.* đầy đủ. */}}
{{- define "gddd-lib.init" -}}
{{- $_ := set .Values "global" (include "gddd-lib.global" . | fromYaml) -}}
{{- end -}}

{{/* Global đã trộn mặc định. Dùng: $g := include "gddd-lib.global" . | fromYaml */}}
{{- define "gddd-lib.global" -}}
{{- $d := include "gddd-lib.globalDefaults" . | fromYaml -}}
{{- $g := mustMergeOverwrite $d (deepCopy (default (dict) .Values.global)) -}}
{{- toYaml $g -}}
{{- end -}}

{{/* Tên Service, trùng tên host trong infra/compose và infra/gateway (identity-service, gateway-public...). */}}
{{- define "gddd-lib.fullname" -}}
{{- default .Chart.Name .Values.serviceName | trunc 63 | trimSuffix "-" -}}
{{- end -}}

{{- define "gddd-lib.selectorLabels" -}}
app.kubernetes.io/name: {{ include "gddd-lib.fullname" . }}
app.kubernetes.io/instance: {{ .Release.Name }}
{{- end -}}

{{- define "gddd-lib.labels" -}}
{{- $g := include "gddd-lib.global" . | fromYaml -}}
{{ include "gddd-lib.selectorLabels" . }}
app.kubernetes.io/version: {{ include "gddd-lib.imageTag" . | quote }}
app.kubernetes.io/part-of: gddd
app.kubernetes.io/managed-by: {{ .Release.Service }}
helm.sh/chart: {{ printf "%s-%s" .Chart.Name .Chart.Version | replace "+" "_" }}
gddd.vn/zone: {{ required "zone (public|internal|data) bắt buộc" .Values.zone | quote }}
gddd.vn/deployment: {{ $g.deployment | quote }}
gddd.vn/environment: {{ $g.environment | quote }}
{{- end -}}

{{/* Thẻ ảnh: image.tag > global.imageTag > appVersion của chart. Mọi bản triển khai dùng cùng ảnh (docs/02 mục 6.4). */}}
{{- define "gddd-lib.imageTag" -}}
{{- $g := include "gddd-lib.global" . | fromYaml -}}
{{- default .Chart.AppVersion (default $g.imageTag .Values.image.tag) -}}
{{- end -}}

{{- define "gddd-lib.image" -}}
{{- $g := include "gddd-lib.global" . | fromYaml -}}
{{- $reg := default $g.imageRegistry .Values.image.registryOverride -}}
{{- $reg = required "global.imageRegistry bắt buộc (CẦN CHỐT: T4.8-REGISTRY)" $reg -}}
{{- if .Values.image.digest -}}
{{- printf "%s/%s@%s" $reg .Values.image.repository .Values.image.digest -}}
{{- else -}}
{{- printf "%s/%s:%s" $reg .Values.image.repository (include "gddd-lib.imageTag" .) -}}
{{- end -}}
{{- end -}}

{{/* Tên Secret chứa bí mật của workload: do ExternalSecret sinh, hoặc existingSecret do bên vận hành tạo. */}}
{{- define "gddd-lib.secretName" -}}
{{- default (printf "%s-secrets" (include "gddd-lib.fullname" .)) .Values.existingSecret -}}
{{- end -}}

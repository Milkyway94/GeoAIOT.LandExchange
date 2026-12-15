{{/*
Tập tin cậy (chứng thư gốc CA, TSA) gắn ở /trust, thay volume trust-bundle + trust-init của infra/compose.
- mode fetch (dev, staging có giả lập): initContainer chạy trustBundle.fetchScript, ghi vào emptyDir /trust.
- mode configMap (prod): ConfigMap trustBundle.configMapName do bên vận hành cấp từ chứng thư thật.
Gọi trước gddd-lib.app: {{ include "gddd-lib.trustBundle" . }}
*/}}
{{- define "gddd-lib.trustBundle" -}}
{{- $t := .Values.trustBundle -}}
{{- $mounts := append (default (list) .Values.volumeMounts) (dict "name" "trust" "mountPath" "/trust" "readOnly" true) -}}
{{- $_ := set .Values "volumeMounts" $mounts -}}
{{- if eq $t.mode "fetch" -}}
{{- $vols := append (default (list) .Values.volumes) (dict "name" "trust" "emptyDir" (dict)) -}}
{{- $_ := set .Values "volumes" $vols -}}
{{- $sc := dict "allowPrivilegeEscalation" false "readOnlyRootFilesystem" true "runAsNonRoot" true "runAsUser" 100 "capabilities" (dict "drop" (list "ALL")) -}}
{{- $ic := dict "name" "trust-fetch" "image" $t.fetchImage "command" (list "/bin/sh" "-c" (required "trustBundle.fetchScript bắt buộc khi mode=fetch" $t.fetchScript)) "volumeMounts" (list (dict "name" "trust" "mountPath" "/trust")) "securityContext" $sc -}}
{{- $_ := set .Values "initContainers" (append (default (list) .Values.initContainers) $ic) -}}
{{- else if eq $t.mode "configMap" -}}
{{- $vols := append (default (list) .Values.volumes) (dict "name" "trust" "configMap" (dict "name" (required "trustBundle.configMapName bắt buộc khi mode=configMap" $t.configMapName))) -}}
{{- $_ := set .Values "volumes" $vols -}}
{{- else -}}
{{- fail "trustBundle.mode phải là fetch hoặc configMap" -}}
{{- end -}}
{{- end -}}

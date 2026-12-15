{{/* Toàn bộ tài nguyên của một workload chuẩn. Chart service gọi: {{ include "gddd-lib.app" . }} */}}
{{- define "gddd-lib.app" -}}
{{- include "gddd-lib.init" . -}}
{{- include "gddd-lib.guard" . -}}
{{ include "gddd-lib.serviceaccount" . }}
---
{{ include "gddd-lib.deployment" . }}
{{- $svc := include "gddd-lib.service" . }}
{{- if trim $svc }}
---
{{ $svc }}
{{- end }}
{{- $es := include "gddd-lib.externalsecret" . }}
{{- if trim $es }}
---
{{ $es }}
{{- end }}
{{- $pdb := include "gddd-lib.pdb" . }}
{{- if trim $pdb }}
---
{{ $pdb }}
{{- end }}
{{- $hpa := include "gddd-lib.hpa" . }}
{{- if trim $hpa }}
---
{{ $hpa }}
{{- end }}
{{- end -}}

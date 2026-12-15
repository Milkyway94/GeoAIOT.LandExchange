{{/*
Deployment, Service, ServiceAccount, PDB, HPA của một workload.

Thứ tự biến môi trường: secretEnv trước, env sau, để giá trị env tham chiếu được bí mật bằng cú pháp $(TÊN)
của Kubernetes (chuỗi kết nối dựng từ mật khẩu, không đặt cả chuỗi kết nối vào kho bí mật).
Giá trị env đi qua tpl: viết được {{ .Values.global.domains.public }}. Giá trị rỗng sau tpl thì bỏ biến
(như biến không khai trong Compose), để service dùng mặc định của chính nó hoặc báo thiếu.
*/}}

{{- define "gddd-lib.env" -}}
{{- $root := . -}}
{{- range (default (list) .Values.secretEnv) }}
- name: {{ .name }}
  valueFrom:
    secretKeyRef:
      name: {{ default (include "gddd-lib.secretName" $root) .secret }}
      key: {{ .key }}
{{- end }}
{{- range $k, $v := (default (dict) .Values.env) }}
{{- $val := tpl (toString $v) $root }}
{{- if ne $val "" }}
- name: {{ $k }}
  value: {{ $val | quote }}
{{- end }}
{{- end }}
{{- with .Values.extraEnv }}
{{ toYaml . }}
{{- end }}
{{- end -}}

{{- define "gddd-lib.deployment" -}}
{{- $g := include "gddd-lib.global" . | fromYaml -}}
apiVersion: apps/v1
kind: Deployment
metadata:
  name: {{ include "gddd-lib.fullname" . }}
  labels:
    {{- include "gddd-lib.labels" . | nindent 4 }}
spec:
  {{- if not (and .Values.autoscaling .Values.autoscaling.enabled) }}
  replicas: {{ required "replicaCount bắt buộc (CẦN CHỐT: T4.8-REPLICAS)" .Values.replicaCount }}
  {{- end }}
  revisionHistoryLimit: 5
  strategy:
    {{- toYaml (default (dict "type" "RollingUpdate" "rollingUpdate" (dict "maxUnavailable" 0 "maxSurge" 1)) .Values.strategy) | nindent 4 }}
  selector:
    matchLabels:
      {{- include "gddd-lib.selectorLabels" . | nindent 6 }}
  template:
    metadata:
      labels:
        {{- include "gddd-lib.labels" . | nindent 8 }}
      {{- with .Values.podAnnotations }}
      annotations:
        {{- tpl (toYaml .) $ | nindent 8 }}
      {{- end }}
    spec:
      serviceAccountName: {{ include "gddd-lib.fullname" . }}
      automountServiceAccountToken: false
      enableServiceLinks: false
      {{- with $g.imagePullSecrets }}
      imagePullSecrets:
        {{- toYaml . | nindent 8 }}
      {{- end }}
      securityContext:
        {{- toYaml (default (dict "runAsNonRoot" $g.podSecurity.runAsNonRoot "seccompProfile" (dict "type" "RuntimeDefault")) .Values.podSecurityContext) | nindent 8 }}
      {{- with .Values.initContainers }}
      initContainers:
        {{- tpl (toYaml .) $ | nindent 8 }}
      {{- end }}
      containers:
        - name: {{ include "gddd-lib.fullname" . }}
          image: {{ include "gddd-lib.image" . }}
          imagePullPolicy: {{ default "IfNotPresent" .Values.image.pullPolicy }}
          {{- with .Values.command }}
          command:
            {{- tpl (toYaml .) $ | nindent 12 }}
          {{- end }}
          {{- with .Values.args }}
          args:
            {{- tpl (toYaml .) $ | nindent 12 }}
          {{- end }}
          securityContext:
            allowPrivilegeEscalation: false
            readOnlyRootFilesystem: {{ ne .Values.readOnlyRootFilesystem false }}
            capabilities:
              drop: ["ALL"]
          {{- with .Values.ports }}
          ports:
            {{- range . }}
            - name: {{ .name }}
              containerPort: {{ default .port .targetPort }}
              protocol: {{ default "TCP" .protocol }}
            {{- end }}
          {{- end }}
          {{- $env := include "gddd-lib.env" . }}
          {{- if trim $env }}
          env:
            {{- $env | indent 12 }}
          {{- end }}
          {{- with .Values.probes }}
          {{- with .startup }}
          startupProbe:
            {{- toYaml . | nindent 12 }}
          {{- end }}
          {{- with .liveness }}
          livenessProbe:
            {{- toYaml . | nindent 12 }}
          {{- end }}
          {{- with .readiness }}
          readinessProbe:
            {{- toYaml . | nindent 12 }}
          {{- end }}
          {{- end }}
          resources:
            {{- toYaml (default (dict) .Values.resources) | nindent 12 }}
          volumeMounts:
            - name: tmp
              mountPath: /tmp
            {{- with .Values.volumeMounts }}
            {{- toYaml . | nindent 12 }}
            {{- end }}
      volumes:
        - name: tmp
          emptyDir: {}
        {{- with .Values.volumes }}
        {{- tpl (toYaml .) $ | nindent 8 }}
        {{- end }}
      {{- with .Values.nodeSelector }}
      nodeSelector:
        {{- toYaml . | nindent 8 }}
      {{- end }}
      {{- with .Values.tolerations }}
      tolerations:
        {{- toYaml . | nindent 8 }}
      {{- end }}
      {{- with .Values.affinity }}
      affinity:
        {{- toYaml . | nindent 8 }}
      {{- end }}
      {{- with .Values.topologySpreadConstraints }}
      topologySpreadConstraints:
        {{- toYaml . | nindent 8 }}
      {{- end }}
{{- end -}}

{{- define "gddd-lib.service" -}}
{{- if .Values.ports }}
apiVersion: v1
kind: Service
metadata:
  name: {{ include "gddd-lib.fullname" . }}
  labels:
    {{- include "gddd-lib.labels" . | nindent 4 }}
spec:
  type: ClusterIP
  selector:
    {{- include "gddd-lib.selectorLabels" . | nindent 4 }}
  ports:
    {{- range .Values.ports }}
    - name: {{ .name }}
      port: {{ .port }}
      targetPort: {{ .name }}
      protocol: {{ default "TCP" .protocol }}
      {{- if eq .name "grpc" }}
      appProtocol: grpc
      {{- end }}
    {{- end }}
{{- end }}
{{- end -}}

{{- define "gddd-lib.serviceaccount" -}}
apiVersion: v1
kind: ServiceAccount
metadata:
  name: {{ include "gddd-lib.fullname" . }}
  labels:
    {{- include "gddd-lib.labels" . | nindent 4 }}
automountServiceAccountToken: false
{{- end -}}

{{- define "gddd-lib.pdb" -}}
{{- $replicas := int (default 1 .Values.replicaCount) -}}
{{- $hpa := and .Values.autoscaling .Values.autoscaling.enabled -}}
{{- if or (gt $replicas 1) $hpa }}
apiVersion: policy/v1
kind: PodDisruptionBudget
metadata:
  name: {{ include "gddd-lib.fullname" . }}
  labels:
    {{- include "gddd-lib.labels" . | nindent 4 }}
spec:
  maxUnavailable: 1
  selector:
    matchLabels:
      {{- include "gddd-lib.selectorLabels" . | nindent 6 }}
{{- end }}
{{- end -}}

{{- define "gddd-lib.hpa" -}}
{{- if and .Values.autoscaling .Values.autoscaling.enabled }}
apiVersion: autoscaling/v2
kind: HorizontalPodAutoscaler
metadata:
  name: {{ include "gddd-lib.fullname" . }}
  labels:
    {{- include "gddd-lib.labels" . | nindent 4 }}
spec:
  scaleTargetRef:
    apiVersion: apps/v1
    kind: Deployment
    name: {{ include "gddd-lib.fullname" . }}
  minReplicas: {{ required "autoscaling.minReplicas bắt buộc (CẦN CHỐT: T4.8-REPLICAS)" .Values.autoscaling.minReplicas }}
  maxReplicas: {{ required "autoscaling.maxReplicas bắt buộc (CẦN CHỐT: T4.8-REPLICAS)" .Values.autoscaling.maxReplicas }}
  metrics:
    - type: Resource
      resource:
        name: cpu
        target:
          type: Utilization
          averageUtilization: {{ required "autoscaling.targetCPUUtilizationPercentage bắt buộc" .Values.autoscaling.targetCPUUtilizationPercentage }}
{{- end }}
{{- end -}}

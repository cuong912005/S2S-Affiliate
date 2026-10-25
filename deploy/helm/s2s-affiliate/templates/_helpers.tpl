{{- define "s2s.namespace" -}}
{{- default .Release.Namespace .Values.namespace -}}
{{- end -}}

{{- define "s2s.migrationImage" -}}
{{ .Values.imageRegistry }}/{{ .Values.migration.imageRepository }}:{{ default .Values.imageTag .Values.migration.imageTag }}
{{- end -}}
